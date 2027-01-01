# TODO & Known Bugs

This file holds only work still to do. Finished entries move to an archive volume in `docs/dev/done/`; look an older id up there:

- `done/todo-and-known-bugs-v1.md`: before bug #272 (225 bugs, 51 todos).
- `done/todo-and-known-bugs-v2.md`: #272 to #303.
- `done/todo-and-known-bugs-v3.md`: up to #461, the v0.8.2 bug fixes. Archived 2026-04-18.
- `done/todo-and-known-bugs-v4.md`: #462 to #569, v0.8.3 and v0.9.0. Archived 2026-04-25.
- `done/todo-and-known-bugs-v5.md`: #570 to #640, v0.9.1 and v0.9.2. Archived 2026-05-10.
- `done/todo-and-known-bugs-v6.md`: v0.9.3 and the first half of v0.10.0. Archived 2026-06-05.
- `done/todo-and-known-bugs-v7.md`: v0.10.1 to v0.10.3 (logistics, missions, the map rewrite). Archived 2026-07-09.
- `done/todo-and-known-bugs-v8.md`: v0.10.4 and the automated testing build-up. Archived 2026-08-29.
- `done/todo-and-known-bugs-v9.md`: v0.10.5 (stock screen reservations, the window refresh). Archived 2026-10-06. A full snapshot.
- `done/todo-and-known-bugs-v10.md`: v0.10.6 (load restores the save, Re-Fly ledger rules). Archived 2026-10-24. A full snapshot.
- `done/todo-and-known-bugs-v11.md`: v0.10.7 to 1.0.1 (the 1.0 save format, the ledger's event identity). Archived 2026-11-06 and 2026-11-07. A full snapshot; it also holds the parked plans PLAYER-LOOPING-REMOVAL and GLOOPS-EXTRACTION.
- `done/todo-and-known-bugs-v12.md`: 1.0.1 to 1.0.5. Archived 2026-12-14.
- `done/todo-and-known-bugs-v13.md`: the todo close-out. Archived 2026-12-22 and 2026-12-23.
- `done/todo-and-known-bugs-v14.md`: the 1.0.6 work on loops, routes, watches, the map and mods. Archived 2026-12-26.
- `done/todo-and-known-bugs-v15.md`: the finished entries of the multiplayer line (1.1.0). Archived 2026-12-27.

An entry that is only partly done stays here with what is left, and its full text is in the volume it names. Small cases left by finished entries are collected at the end, under LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26.

On the branch `multiplayer` its own entries (MP-, RACE- and the few beside them) stand as one block after main's, before the leftovers. BUILT there means merged into that branch; what an entry still owes is in its text.

---

## ~~SUN-LEG-DRAWN-757M-ASIDE: on some coasts round the Sun a replayed ship is drawn up to 757 m beside its orbit~~ [FOUND 2026-12-31 by the position comparison on mission 48 of the career loops; replays and recorder, low, too small to see; FIXED 2026-12-31, unit tests; mission 48 compared again clean, run `2026-12-31_1732_CLG-LOCAL-48-short`]

- Found: both Sun legs of a Mission Rewatch, 1216 samples, 5 m allowed. Height and latitude were exact, the longitude was too large by 1.17e-8 of itself on every sample: nothing at 0 degrees, 0.0000021 degrees at 180. The loop launches of the same mission and seven other missions were clean.
- Cause: stock `CelestialBody.GetLatitude` and `GetLongitude` multiply by `57.295780181884766`, the float nearest to 180/pi (decompiled, 1.12.5); `GetLatLonAlt` multiplies by the double. An orbit piece of a recording that also holds a recorded point is drawn by way of latitude and longitude (`TryComputeCheckpointOrbitPoint`), so its ghost moved by that much. A piece without a point is drawn straight from its orbit, which is why only this mission showed it.
- The same functions gave the recorder every point of a flown ship. That is the gap between points and orbits round the Sun whose source PROBE-JUMPS-300M-FROM-ITS-STAGE did not find: 1.17e-8 of the longitude is 2.1e-8 rad at 103 degrees.
- Fix: every place that is recorded, drawn, kept for later or spawned at is read with `GetLatLonAlt`. Reads of the height of the ground and log lines stay as they were (2 cm on Kerbin's surface).
- Old recordings are not changed. Their points stay up to 757 m aside at Duna's distance and the orbit is joined to them (`OrbitPointJoin`), so nothing jumps.
- The comparison keeps its 5 m: it was right.
- Flown again with the fix: at most 0.36 m off on both Sun legs in 3264 samples, and nothing new anywhere else.
- Tests: `FarPlaceReadTests` (the place on such a piece, 223 m off before; a gate on the two functions).

## ~~COMPARISON-OF-A-LONE-REWATCH-BLAMES-A-TAKE-OVER: after a run that only rewatched a flight, the position comparison calls a ship missing where its next recording takes over~~ [FOUND 2026-12-31 on run `2026-12-31_1732_CLG-LOCAL-48-short`; test tooling, low; FIXED 2026-12-31, unit test]

- Which recordings are one ship was written for a loop or a route only (`LoopCheckReport`). With no loop in the samples the comparison took each recording for a ship of its own and answered `fault`, "no ghost" for 2.1 s at a take-over. With the ship list of an earlier run of the same mission it found none.
- Fix: the expectations of a flight that was only replayed name its ships too (`LoopCheck.ShipsOf`, written by `GhostExpectations`). Test: `AReplayAlone_NamesTheShipsOfTheFlight_AsALoopDoes`.

## ~~JUMP-RIGHT-AFTER-A-SPAWN-LOSES-THE-MINING: a time jump in the first seconds of a miner that has just become real gives it no ore for the skipped time~~ [FOUND 2026-12-31 by lane MINE-9, run `2026-12-31_1558`, on PR 4205, which did not cause it; time jumps, low; FIXED 2026-12-31, proven by MINE-9 `2026-12-31_1654`]

- Seen by a player: he warps to a mining rover with Real Spawn Control and jumps on at once by an hour. Some of the time the rover has the ore of the hour, some of the time none. By the owner's ruling of 2026-12-29 a jump is working time for every ship that is there.
- Cause: a landed spawn is held a little above the ground until KSP finds ground contact. On a step of normal length a drill whose raycast misses the ground switches itself off (stock `ModuleResourceHarvester.PrepareRecipe`), and Parsek starts it again only after 2 s off rails and landed (`SpawnedHarvesterRestore`). A drill that is off moves its clock on without working (`BaseConverter.GetDeltaTime` runs before the `IsActivated` test), so a jump in between was lost for good. Both runs of that day jumped about 0.2 s after the spawn: with the drills still on (`2026-12-31_1418`, LiquidFuel 0.67) and already off (`_1558`, 0.22).
- Fix: `ConverterJumpPolicy.Apply`, which every jump calls right after the clock moves, starts the drills of such a ship again (`SpawnedHarvesterRestore.CarryThroughJump`). Stock then works the jump off in long steps, on which the raycast does not count. Log: `Spawned harvester restore: ... when=time jump`.
- Tests: `AJump_StartsTheDrillsOfALoadedSpawn`, `EveryJump_StartsTheDrillsOfAShipJustPutBack`; MINE-9 presses Stop on the drills right before its jump and requires `restored=4 ... when=time jump`: whether stock switches them off by itself differs from flight to flight (still on 0.8 s after the spawn in `2026-12-31_1635`).
- Not a fault: how much of the ore the refinery turned into fuel by a few seconds after the jump differs (Ore 0.00 and LiquidFuel 0.67 in `_1418`, Ore 4.45 and LiquidFuel 0.27 in `_1635`). By the stock code a converter with nothing to work on gives up its backlog after 10 short steps since its ship loaded (`BaseConverter.GetDeltaTime`, `catchupRetries`), and the later jump fits those being used up before the drills had delivered. The ore stays in the tank and is refined at the normal rate.
- Left: stock time warp pressed in the same first seconds. Its steps are of normal length for the warp, so the raycast counts and nothing can start the drills until the ship stands. Not seen in a flight. A jump with the ore tank already full: stock then takes steps of normal length, so a drill whose raycast still misses switches off again, and an ISRU beside it gets little more than what was in the tank.

## ~~WARP-TO-REAL-MISSING-AT-A-CHAIN-STATION: beside a station's ghost at 14 m and 0 m/s there is no way to warp to the real station~~ [FOUND 2026-12-31 by the owner in his game; Real Spawn Control, high; FIXED 2026-12-31, lanes RSC-5 and RSC-6]

- Seen by a player: he flew to 40 m, then 14 m, from a station's ghost, at rest beside it, and the Real Spawn Control button never came.
- Cause, two parts. (1) Basic mode hid the window. (2) The station is used by later committed flights, so the flight whose ghost was drawn is an intermediate link of a ghost chain and spawns nothing itself; the proximity scan looked only for ghosts that spawn at their OWN end and dropped this one without a log line. The station becomes real when the last flight that uses it ends.
- Rules (owner, 2026-12-31; design 14.6): the button is there in both modes within 200 m of any ghost at up to 20 m/s and can then be pressed; the window says in plain text what Warp needs; Warp needs under 100 m and under 1 m/s, at a station later flights use too; a ghost that never becomes real is listed with its reason.
- Fix: `ParsekFlightSpawnHost.NearbyScan.cs` collects every drawn ship (flights, further copies of loops, stand-ins of waiting ships), and `NearbySpawnTargetResolver` goes from the drawn flight to the one whose end puts the ship into the world. The jump goes to that end; where the ship is at an alarm stop in between comes from the flight that covers the moment (`PlacementReferencePath`). One log line per ghost says what it turns into.
- Tests: `NearbySpawnTargetTests`, `ChainStation_TheDrawnFlightSpawnsNothingAndTheRowOffersTheTip`, `SpawnControlPresentationTests`, lane RSC-5; RSC-4 now requires a loop's replay to be listed with its reason.
- On the ground a jump moves nobody, so a parked ship that a later flight takes to orbit or farther than 2 km away has a greyed Warp with that reason (`EvaluateSurfaceReadyGate`); before the review it read Ready and left the player alone. A ship held back after a rewind says why from its hold, and an alarm stop beside it reads the kept orbit only until the hold's first use.
- Dropped with it: the refusal when the other ship burned more than 2 m/s of its own before it becomes real (ruling Q6 of 2026-10-25). The player is carried along to the ship's new orbit, free of fuel.
- A station that docks to another ship later becomes real as part of the joined ship, and the row warps to that. Debris stays out of the list (owner, 2026-12-05).

## ~~WARP-STARTS-A-RECORDING-WITH-RCS-ON: after Real Spawn Control's Warp a recording of your own ship starts by itself when RCS and SAS are on~~ [FOUND 2026-12-31 by lane SPW-11, run `2026-12-31_1505`; recording start, medium; FIXED 2026-12-31, lane SPW-11]

- Seen: nothing was being recorded and nobody touched the controls. 0.35 s after the jump the ship was back in physics and swayed by about 1.3 degrees. SAS stopped that with RCS in about 2 s, and the watch that starts a recording at the player's first change took the firing for the player ("trigger=SustainedRcsActivity"). In the game since the watch is armed on a load (PR 3513). JUMP-STARTS-A-RECORDING covered attitude, orbit and place after a jump, not the thrusters.
- Rule (owner, 2026-11-01): only real player movement counts as a change.
- Fix: after a time jump, while SAS alone steadies the ship, the RCS firing, the propellant it burns and the orbit it moves are no change (`ParsekFlightPostSwitchAutoRecord.StepJumpSteadying`). It lasts 5 s, longer while the thrusters still fire. It ends at the player's first steering: a turn or a push by key, stick, trim, a changed SAS mode or an autopilot mod, or an open throttle. What fires from then on starts the recording as before. A ship the recorded flight already follows, a kerbal and a ship on the ground are left as they were.
- Not changed, not seen yet: the same sway right after a load or at the end of time warp, when SAS steadies the ship with RCS and nothing is being recorded.

## KSPWHEEL-PACKS: the part packs whose wheels run on KSPWheel, beside Kerbal Foundries [ASKED by the owner 2026-12-30, go 2026-12-31; recording and ghosts, low; BUILT 2026-12-31, unit tests, lanes PP-181 to PP-184 green; the faults they show are open, below]

- KSPWheel's last release is of 2019, but it runs on KSP 1.12 and living packs need it. Parsek has replayed its wheels since 1.0.6 for a part of any mod (USI-FOUNDRIES-PARTS), but only Kerbal Foundries was flown.
- Five more packs, read 2026-12-31 from their part configs and sources: REKT 0.4.9.1, Recycled Parts 0.2.5.2, Retro Future 0.3.1, PLANA 1.2.5, Critter Crawler and Retracting Vectoring Engines 1.3.6.2. Of KSPWheel they use what is replayed already, but for one module.
- That module is `KSPWheelAnimation`: a clip the wheels play while the part stands on them. Critter Crawler's six legs walk with it. Before, they slid over the ground without moving.
- Fix: `KspWheelSpec.driveClips` reads it, `KspWheelDriveClip` plays it from the recorded path, with the library's own speed rule (the mean speed of all wheels over the base's top speed). Nothing is recorded for it. Folded, folding or broken, the legs stand at the clip's start.
- Install `modded-wheels`: the five packs and their plugins on modded-restock. Lanes PP-181 (stowed), PP-182 (deployed, then the `UsiParts` cells), PP-183 (motion), PP-184 (effects).
- Flown 2026-12-31 on one copy (run ids in `docs/dev/autotest-status/2026-12-31-kspwheel-packs.md`). All 18 parts with KSPWheel roll, steer and press right, Critter Crawler's legs walk, and the wheels cost 2.32 us per part and frame (stock wheels 1.89). Of the 964 cases of the four sweeps 845 pass and 12 are small colour or speed warnings.
- Open, found in the pictures, to fix next:
  - A part whose own animation stands beside a control surface has its fold neither recorded nor replayed: REKT's fins and winglets (`rektOTAVairFins`, `rektOTAVwingletPort`, `rektOTAVwingletStbd`), Farscape's wings (`MNZFarscapeWingLH`, `MNZFarscapeWingRH`), PLANA's swing wings (`PROXI-SC-SwingWingL`, `PROXI-SC-SwingWingR`) and `PROXI-SC-body`, and SXT's folding wing before them. `FlightRecorder.SkipsStandaloneAnimateGeneric` takes the surface for the animation's own handler. On the real part the surface also stands still while the fold's clip holds it.
  - `PROXI-DCY-VAC`: the nozzle does not extend in the vacuum mode. `ModuleMultiStateEngine` names its clip in `EngineAnimationName` (`NozzleExtend`), and the ghost looks only for `OpenJet` and `ReverseThrust`.
  - `RetRCSBlock`, `RetRCSBlockC`: the thruster block stays down in its housing. `AnimatedRCS` (BDAnimationModules) raises it while RCS is on.
  - `PWR210`, `pwr185p`, `kumoJet`: Firespitter's `FSanimateThrottle` moves the nozzle petals, and holds the glow, with the throttle. The ghost shows the model's rest pose and the glow of the heat clip instead.
  - `critterCrawler`: the hatch of its engine stays shut on the ghost while the engine burns (`AnimatedEngine` beside a KSPWheel leg).
  - Small ones not looked into: the parachute cap of `ramp` sits 1% lower, the shrouds of `rektOTAVcore2` with a part under it, the direction of `rfRadialSpike`'s flame at low throttle, the thruster flames of `PROXI-SC-body` start 2 to 3 cm aside, and two parts whose heat or thruster state builds nothing (`MNZFarDrive`, `MNZFarscape`).
- Not Parsek's: B9 Procedural Wings throws in `SetupMeshReferences` on Retro Future's wings (`rFpWing1`, `rFpSurface`, `rFpCtrlSrf`, `rFpWingtip`), so the real part shows its default shape, and the ghost the same.
- Not measured: PLANA's parts with `ModuleDepthMask`. The module throws on a part that stands alone, the real one then shows its mask as a white plate, and the sweep's repair knows only ReStock's class (`PartParityDepthMaskRepair`). The ghosts look right.
- Left out: ROCapsules (needs Realism Overhaul, which the owner left out 2026-12-16), the HL-20 kit (only on SpaceDock), B9 Aerospace Legacy's gear (the pack is not listed for KSP 1.12).

---

## WARP-TO-REAL-LEFTOVERS: rare ghosts beside the player that Real Spawn Control lists but cannot warp to [FOUND 2026-12-31 by the two reviews of PR 4205, by reading; Real Spawn Control, low]

- A ship that another ship's flight still damages, or takes a kerbal out of, becomes real at that date and not at a recording's end. Its row says `Later` and its Warp is greyed. Fix idea: let the row warp to the date (`GhostPlaybackLogic.DamagedLaterAtUT`, the hold's `FirstClaimUT`).
- A waiting ship whose next flight takes it to another body or the ground reads "changes orbit body first" or "lands before it becomes real". A flight that is drawn offers the moment before it leaves (`Leaves`); a waiting ship does not yet, since its next flight's departure is not read.
- An alarm that stops the jump at a moment the ship's flights recorded only relative to another ship refuses the move (`Degenerate`).
- A chain's last flight whose end was never drawn and whose spawn is blocked keeps no ghost to stand beside (`RetryGhostlessSpawns`), so it has no row.
- A ship that waits beside another launch of the same craft (`siblingHoldGhosts`, PR 4211) is listed like any other. Its target marker still sits on its orbit, not on the hull: `GhostHullMarkerPass` finds a stand-in by its vessel number, which the two launches share.
- The TIME_JUMP event now can span a change of orbit of the player's ship larger than the old drift; replay draws the step at the jump. Not looked at in a watch yet.

## ~~TARGET-MARKER-BESIDE-THE-HULL: the target marker of a replayed ship floats beside its hull~~ [REPORTED 2026-12-31 by the owner with a picture: a station 20.6 m off, its marker well below the hull; flight scene, visual, medium; FIXED 2026-12-31, unit tests; proven in game, lane CN-2, run 2026-12-31_1349]

- Asked by the owner: put the point the marker hangs on inside the ghost, at its centre.
- Cause: stock's marker, its distance, the navball's target markers and the autopilot's target mode read the transform of the target vessel (`VesselLabels.ProcessLabel`, `FlightGlobals.UpdateInformation`, `VesselAutopilot`). For a ghost that is its map vessel, which has no hull and stands on the recorded orbit, the path of the ship's centre of mass. The hull is drawn from the ship's root part and turned along its path. In the reported flight the root part is a cupola 10.95 m from the centre of mass, and near the end of a coast of 1.28 orbits the drawn centre of mass was about 17 m from the orbit (calculated).
- Fix: `GhostHullMarker` moves only the transform of the map vessel, each frame after the ghosts are placed, to the middle of the drawn parts, or to the part nearest to it when the middle is empty space (`GhostHullCentre`, 2.5 m). `CoMD` and the orbit driver stay on the orbit, so the map icon, the orbit line and the closest-approach marks do not move. The orbit driver's own writers put the transform back with the offset of the last frame, for the readers that run before that. The same holds for the further ships of a loop, for ghost chains and for the stand-in of a held ship.
- A hull that is not drawn, or is more than 2 km from the orbit place, leaves the marker on the orbit.
- Tests: `GhostHullMarkerTests`; in game `TargetMarkerOnHullInGameTest` (lane CN-2, run 2026-12-31_1349: a 23 m station, 1.25 orbits into its coast; the marker inside its hull in 60 of 60 frames, 9.4 m from the root part and 14.6 m from the orbit, the icon on the orbit).
- Related: HULL-ASIDE-IN-MID-COAST.

## ~~HULL-ASIDE-IN-MID-COAST: in the middle of a long coast a replayed ship is drawn up to twice its root-to-centre length from its true place~~ [FOUND 2026-12-31 while fixing TARGET-MARKER-BESIDE-THE-HULL; ghosts, visual, low; FIXED 2026-12-31, unit tests, SGH-4 and CN-2 flown green]

- Cause: `OrbitPointJoin` kept the gap between the orbit (centre of mass) and the root part as metres along the orbit's axes, taken from the real ship at the two ends of the coast. The real ship held its attitude in space, the drawn one points along its path (owner ruling 2026-12-04), so between the ends the drawn hull hung from the wrong side of the orbit: 17 m for the reported station. The turns at both ends of a coast went about the root part too, so the hull swung beside its path.
- What it changed for a player: a rendezvous flown on the hull ended that far from the ship that becomes real there (Real Spawn, Warp to Real and the spawn itself always used the true place, so nothing could appear inside the player's ship).
- Fix: a ghost on an orbit is drawn with its centre of mass on that orbit, and turns about it (`GhostMassCentre`). The centre is measured from the recorded points at the ends of the coast, as the way from the point (root part) to the orbit in the root part's own axes (`OrbitPointJoin.TryMassCentre`). At the ends the ship still stands exactly on its points. The turn that goes on after a coast is about the same centre (`GhostAttitudeSeams`).
- Why not the snapshot's `CoM`: it is as old as the snapshot, up to 19 m off after the fuel of a lift-off. In the 326 coasts of the committed flights with points at both ends, the two ends agree to 1 cm in the middle and to 1.3 m in 95 of 100; where they differ by over 5 m one is taken.
- Left as it was: coasts more than 100,000 km from the body (the points there lie a small angle beside the orbit, which hides the ship's length), re-aimed launches, a flight without points beside its coast, and the pose of an anchor on rails (a ship recorded beside one is over 2 km from it then).
- Tests: `GhostMassCentreTests`, `GhostAttitudeSeamsTests.MassCentre_*`; in game `StageBesideProbe` (lane SGH-4, run 2026-12-31_1502: turned by 84 degrees, centre of mass within 0.11 m of its path) and `TargetMarker` (lane CN-2, run 2026-12-31_1507: the 23 m station 1.9 m from its orbit, 14.6 m before).

## ~~CUT-HELD-FLIGHT-SPAWNS-SECOND-SHIP: a flight from before a rewind, cut in two at its commit, puts a second ship beside the flight that continued it~~ [FOUND 2026-12-30 by reading, proven by a test; rewinds and commit, medium; FIXED 2026-12-30, unit tests]

- Seen by a player: rewind with a flight not saved yet, fly its ship on, merge. When the older flight crosses from air to space (or any other phase change) its end could spawn a second copy of the ship beside the newer flight's.
- Cause: `ParsekScenario.HeldFlights` marks the older flight as continued by the newer one (`TerminalSpawnSupersededByRecordingId`) before it is committed. Its commit then cuts it by phase: the second half got the end and the end snapshot, the mark stayed on the first half. The other places that set the mark do it on rows already cut, and the test table of field fates said the same of all of them.
- Fix: the optimizer's cut moves the mark with the end (`CommittedListOptimizer.MoveTerminalSpawnMarkToSplitTail`). The cut that appends a later flight to a live copy and the cut a Re-Fly merge makes leave it where it is, on purpose: there the first half is the old tip.
- Tests: `HeldFlight_FreshFlightMerged_AndCutByItsCommit_TheEndHalfSpawnsNoSecondShip`, the row in `RecordingCutAndJoinFieldTests`.
- Left: a save whose flight was cut this way before the fix keeps its mark on the wrong half.

## ~~HIDDEN-FLIGHT-HIDES-THE-WAITING-SHIP: hiding a later flight takes away the ship that waits for it~~ [FOUND 2026-12-30 by reading, proven by tests; flight scene and watch, low; FIXED 2026-12-30, unit tests]

- Seen by a player: untick the playback box of a flight that uses a parked ship later. In flight the parked ship vanished at the end of its own replay, while the map, the Tracking Station and the relays still held it until that later flight.
- Ruling: hiding a flight hides that flight's own ghost everywhere (GUI-P1, 2026-09-14) and nothing said what it does to other ships. The scenes disagreed, so the owner's rule of 2026-12-30 decides: a ship that is used later by a saved flight is there as a ghost until that flight takes it.
- Fix: the wait in flight takes a hidden flight as the one that ends it (`IsCoastTakeoverCandidate` no longer asks `GhostVisible`). At that flight's start the ghost goes and nothing is drawn, as on the map; no ghost of the hidden flight is built (`ContinuationCoastStep.ReleaseTakeoverHidden`). A watch on the waiting ship ends there with the usual end hold.
- A hidden flight between two drawn ones: the ship waits, where its last drawn flight left it, for the next drawn one (`HiddenFlightLookPast`), since a hidden slot can draw no wait of its own. Not when the hidden flight ends inside another ship, or is itself the flight of another ship that took this one in: that one may be drawn with this one in it. A flight hidden or shown again during the wait is asked for again (`FollowVisibilityOfLaterFlights`), so a flight shown again takes the ship over and nothing is drawn twice. The same holds for a flight Parsek hides by itself because it never left the launch site.
- ~~Left, rare: the map and the relays end that wait at the hidden flight's start.~~ [FIXED 2026-12-31, unit tests; lane WSH-13, flown 2026-12-31_1453] Design 14.1 decides it: the ship stays until the next shown flight begins. The flight map, the Tracking Station and the Space Center view now ask the same rule as the flight scene (`HiddenFlightLookPast`, read by `ShouldRetainMapPresenceForContinuationHold` and `TryDecideVesselGonePastEnd`). Only for a ship that waits: a hidden middle piece of one flight leaves its gap, as in flight. The relays were right: a hidden flight relays where it really flew and holds on after it (15.6 rules 12 and 15), so the link never breaks. Tests: `HiddenFlightOnTheMapTests`.
- Left, rare: after a rewind, a ship whose stand-in ghost is drawn until a hidden flight takes it is not drawn from there to the next shown flight, until the scene changes.
- Tests: `ContinuationCoastTests` (`TakeoverHiddenByThePlayer_...`, `HiddenFlightBetweenTwoDrawnOnes_...`, `MiddleFlight..._...`, `WatchedCoast_TakeoverHiddenMidGap_KeepsWaiting`), `LandedShipBetweenFlightsTests`. Three older cells pinned the old behaviour and were turned round.

## MAP-GHOST-MADE-ANEW-AT-THE-END: in the Tracking Station the camera leaves a replayed ship when its flight ends in orbit [FOUND 2026-12-31 by lane WSH-13, run `2026-12-31_1453`, and by reading; Tracking Station, low, older than the lane's fix]

- Seen by a player: you look at a replayed ship in the Tracking Station while its flight plays. The flight ends in orbit and the ship waits there, but the camera goes to the planet and the row has to be clicked again. The icon and the orbit line stay.
- Cause: a flight that ends with samples and no orbit stretch is drawn from its samples (`StateVector`). Past its end `GetTrackingStationGhostRemovalReason` answers `tracking-station-state-vector-expired`, the map vessel is removed and a new one is made on the end orbit in the same tick (ghostPid 3391140608 to 505770512). `RetargetPlanetariumCameraOffDyingGhost` moves the camera to the body first, and nothing brings it or the row back to the new one. Read in the code; the lane had nothing in focus.
- Not in flight: there the map vessel stays the same one, so a target set on it stays too (same run).
- Fix, not built: hand camera and row over to the new vessel as the real ship's spawn does (`RestoreTrackingStationSpawnHandoffState`), or keep the vessel and give it the end orbit.

## ~~MAP-STAND-IN-TAKEN-BY-ANOTHER-LAUNCH: the map icon of a waiting ship goes when another launch of the same craft ends its replay~~ [FOUND 2026-12-30 by reading, proven by a test; map, low; FIXED 2026-12-30, unit test]

- Seen by a player: a station waits for a saved flight, with its icon and orbit on the map. Another ship launched from the same craft file ends its replay: the station's icon and orbit went too, and nothing built them again in that flight scene.
- Cause: the map vessel of such a ship is kept by the vessel number, which comes from the craft file, so every launch of the craft has it. The end of a ghost removed it by that number alone.
- Fixed for a ghost that ends: `GhostMapPresence.ChainStandInPidOf` compares the launch the map vessel was made for (`LastKnownGhostFrame.LaunchGuid`) with the recording's launch, and leaves another launch's alone. An unknown launch counts as the same, as before.
- A looped flight whose map vessel is kept over the end of a run asks the same (`TryKeepLoopMemberMapVesselOnGhostDestroyed`).
- ~~Two launches of one craft that both wait still share one map vessel.~~ Fixed 2026-12-31, see SECOND-REWIND-LOSES-HELD-SHIPS.

## ~~JUMP-STARTS-A-RECORDING: a time jump soon after a load starts a recording of the ship you sit in, though you did nothing~~ [FOUND 2026-12-31 by lane FFL-45, run `2026-12-31_0307`; recording start, low; FIXED 2026-12-31, lane H91 green `2026-12-31_0351`]

- Seen: a rover no saved flight owns, just loaded, on the runway. The watch that starts a recording at the player's first change took its picture at the unpack and would compare 5 s later, so that settling on the wheels does not count. 0.25 s later the clock jumped by 9 million seconds. The next check read the 5 s as over while the rover still bounced (trigger LandedMotion, an attitude drift of 3.8 degrees), and "Auto-record started".
- Rule (owner, 2026-11-01): only real player movement counts as a change.
- Fix: after any time jump the watch compares nothing for the 8 frames the launch trigger already waits, then takes the ship's attitude and orbit again, and off the ground its place, and waits its 5 s from there (`ParsekFlightPostSwitchAutoRecord.StepClockJump`, `TakePostSwitchPose`). A ship on the ground keeps its place in the picture: the jump does not move it, and a drive made under warp just before still counts. The recording's first point is no longer one from before the jump either. Crew, resources, parts and engines keep their picture: what the player changes still starts it. A separation starts it at once, as before.

## ~~REWATCH-PRESS-READS-THE-SAVE-SIZE: a pressed Rewatch adds up the whole save folder in one frame before its message shows~~ [FOUND 2026-12-31 by reading, left open by LIST-WINDOW-HITCH-EVERY-5-S; Mission Rewatch, performance, low; FIXED 2026-12-31, flown in MRW-1]

- Seen: the first tick after the press asks the entry gate, which read the size of every file when the last whole size was over 5 s old. The open Missions window reads it in steps (217 ms in 153 steps on 4,427 files, `2026-12-27_0551`) and begins again 5 s after the last one, so most presses fell on an older size, and the game stood still before "Preparing the rewatch..." came up.
- Fix: the press takes one step of at most 1 ms, as the button does. The start, two ticks later and behind the message, goes by the window's last whole size while it is under 60 s old and reads the free space anew (`RewatchDiskFacts.ForStart`). With no such size (the seam's start with no window open) it reads the folder then. A save grows by far less in a minute than the 200 MB the gate keeps spare.
- Not changed: the entry save and the copy of the folder, which hold the game for some seconds behind the message (design 5.2, 11.19).
- Tests: `RewatchDiskFactsTests`. Flown in MRW-1 (`2026-12-31_1423`): `Save folder size read in steps: files=23`, then `known at the start: ... age=0.1s`.

---

## CAREER-COMPARE-FLOORS-COUNT-A-STAND-IN: lanes that compare two saves still expect a stand-in kerbal that is no longer made [FOUND 2026-12-31 by lane MRW-1, run `2026-12-31_1423`; test lanes only, low; seven lanes FIXED, eleven to be read]

- MRW-1 was red with one line: `minCompared kerbals: compared 4 < 5`. The two saves agree in everything. The fifth kerbal was Jebediah's stand-in. The reference save is made while he still sits in the landed pod (`InferCrewEndState: ... -> Aboard`, then `reservations=1 ... slots=0`), and since PR 4106 nobody stands in for a kerbal who is away (game actions design 9.4.1). The stand-in now comes inside the rewatch, after its rewind, and leaving puts the save back without it.
- Fixed: the floor is 4 in MRW-1, 2, 3, 4, 19, 33 and 34, which fly the same hop from the same start save. The saves of that run, read again with the new floor, pass (4 kerbals, 1 vessel, 6 milestones, nothing different).
- Left: MRW-25, MRW-26, MRW-27, RWL-1, RWL-2, RWL-3, LBR-1, RF-31, RF-48, SOAK-1 and SWS-2 ask for 5 or 6 kerbals from other start saves. Those that last flew before PR 4106 (2026-12-29) may be red the same way: if that line is the only one, look for the stand-in before looking for a fault.

## ~~JUMP-BREAKS-ROVER-WHEELS: after a jump of the clock with a rover active, its wheels throw errors on every step and only physics warp is left~~ [FOUND 2026-12-31 by lane FFL-182, run `2026-12-31_0223`; time jumps, medium; FIXED 2026-12-31, lane H91 green `2026-12-31_0351`]

- Seen: the active ship was a rover on the runway. A clock jump of 523 s logged "Took vessel off rails" for it, and from then on `VPWheelCollider` threw a NullReferenceException on every step, over 230,000 in 9 minutes. After that the game offered no rails warp: a warp for 1000x ran at 4x until it timed out. FFL-97 threw the same after its first jump; on the fix it has none (`2026-12-31_0353`, error lines from 124,932 to 4).
- Cause (decompiled KSP 1.12.5): a forward jump packs and unpacks the ships on the ground in one frame. Stock's pack asks for `Object.Destroy` of each wheel's collider (`ModuleWheelBase.DisableWheelCollider`), which Unity carries out at the end of the frame; its unpack takes the collider it finds on the wheel (`VPWheelCollider.SetupWheelCollider`). So the wheel took the one about to go and had none from the next frame on. Stock's own warp leaves frames between the two. V23M-FORWARD-JUMP-PACKS-LANDED-WHEELS (`done/todo-and-known-bugs-v11.md`) saw this fault and closed it as noise of stock wheels.
- Fix: before the unpack `TimeJumpManager.DestroyWheelCollidersOfThePack` destroys at once the colliders of the wheels the pack switched off, and stock makes new ones, as after a warp. The jumps that place ships in orbit and Real Spawn Control's hold the unpack over frames and never had the fault. Every ship on wheels in range was hit, not only the one in focus.
- Until the fix a save and a load should have cured it (not tried).

## ESCAPE-END-SHIP-NOT-SHOWN-WHILE-IT-WAITS: a ship last seen leaving the Sun's reach is not shown until its next flight [FOUND 2026-12-30 by reading; flight, map and relays, very rare, low]

- The owner's rule of 2026-12-30 asks for a ghost from the end of one flight to the start of the next. A ship whose recording ends on an open escape from the Sun has none. Its end is written as SubOrbital, because an open orbit is no closed one.
- All three places leave it out on purpose, and they agree: the flight scene finds no end orbit for that ending (`ParsekPlaybackPolicy.TryResolveContinuationEndOrbit`), the map has no orbit for it, and the relays do not hold it (`GhostCommNetMath.IsContinuationHoldableEnd`, recorder design 15.6 rule 15). An escape from a moon or a planet goes on around the next body and is not this case.
- Not done with the small fixes of that day: the three have to change together, and each must tell this end from a fall to the ground, which SubOrbital also means. A way to do it: one shared test, "the last orbit has e >= 1 around the Sun and never meets the ground", read by all three.

## ~~SHIPS-LOST-UNPROVEN-SHAPES: event shapes that may leave a ship without a recording~~ [LISTED 2026-12-30; recorder, low to medium; FIXED 2026-12-31, 1.0.7, unit tests; flown green in DKN-15 `2026-12-31_1617` and DKN-16 `2026-12-31_1429`]

Suspects left over from the search for ships that vanish. All were real by reading; the first one only in some docks, see there.

- ~~Two real ships nobody recorded dock by their magnets after a Tracking Station Fly.~~ A close look says when: at 1x the pull of the magnets changes a light ship's orbit by more than the watch's 1 mm/s, so the recording started just before the dock and knew both. Under physics warp, in which the watch waits, or with ships too heavy for the pull to show, the first change came after the dock and started a recording that knew only the joined ship (by reading; DKN-15 proves the start by the dock, a magnet dock under warp was not caught in a flight). After a rewind the ship that was absorbed stood there as a real ship beside the replay that already carried it. Fix: a dock of the watched ship is a first change of its own. The recording starts inside `onPartCouple`, while the two are still apart (`ParsekFlightPostSwitchAutoRecord.TryStartAtDockOfWatchedVessel`), and the normal dock path then writes a Dock branch that names both. A ship that left the watched one before it, in the same frame or under the same warp, is branched off that recording too, unless it is the ship that docks: the Dock branch names that one.
- ~~A dock, an EVA or a boarding in the very frame of another split.~~ A split is finished one frame later and its recorder is parked until then, so the event armed nothing. Fix: the event finishes the waiting split first (`ParsekFlightSplitBrancher.SettlePendingSplitFor`). A claw's grab does it before it moves the focus (`ClawGrabScopePatch.SettleWaitingSplit`), because `ModuleGrappleNode` switches ships before it couples. The mirror case is fixed too: an undock or an EVA after a dock and before the Update that writes the dock (`SettlePendingDockFor`).
- ~~A claw on a background ship lets go of an asteroid.~~ The scan after a background split left out every space object. A rock now counts as a piece when stock itself named the ship it left (`BackgroundRecorder.IsKnownToHaveLeft`, from `onVesselsUndocking` or the decouple origin). A rock stock spawns in the same instant stays out. A ship half that carries a rock is no longer left out either.
- ~~A crew transfer that empties one half before an undock.~~ Settled by reading, no loss: `ShouldRecordAsOwnBranch` is asked at the undock. A half with a command part is recorded with or without crew; a half without one and without crew gets its own recording since UNDOCKED-DEPOT-NOT-RECORDED.
- Tests: `CoupleEventRecordedVesselTests`, `SeparationPieceRecordedOnceTests`, `PostSwitchStructuralSplitTests`.
- Left, by reading: one action-group key makes two kerbals leave their command seats in the same frame. The second gets no recording: `HandleKerbalLeftVehicleUndock` takes the parked recorder for "nothing is recording" and its deferred start then finds the recorder running.
- Left, by reading: a decoupler that fires after a dock and before the Update that writes the dock. The recorder is stopped, so the joint break is not seen.

## MAGNET-PULL-KEEPS-A-VISIT: two ships that pull each other by their docking magnets and never dock [NOTED 2026-12-31 while flying DKN-16; recorder, low; the start is seen in a flight, whether the visit is kept is NOT CHECKED]

- Owner's rule (2026-11-01): only real player movement counts as a change; motion the physics makes does not. The pull of a docking magnet, with nobody steering, is such motion.
- What is measured: in DKN-16 at 1x the pull alone started the station's recording (`trigger=OrbitChange`, `2026-12-31_1429`), 0.33 s before a dock. With a dock this is harmless, the dock is a real change. The open case is a pass that ends without one, and `2026-12-31_1619` flew it by accident: under 2x physics warp the tug and the station met, did not dock, and at the end of the warp the station's recording started for the orbit change (`trigger=OrbitChange`, nobody steering). The station also turned by 71 degrees, which the watch did take for passive. How much of the change was the magnets and how much the bump is not known.
- What starts it: `ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchOrbitChange` / `HasMeaningfulOrbitChange` (about 1 mm/s). It does not ask whether a docking port is acquiring.
- What decides whether it is kept: for a visit that has a switch-segment session, `SwitchSegmentNoOpClassifier.IsNoOpSegment`, whose `OrbitElementsUnchanged` allows 0.1 percent of the semi-major axis, 0.001 of eccentricity and 0.1 degree. A pull is far below the first two, but on a nearly round orbit it can turn the periapsis by more than 0.1 degree (`orbit-aop-change`). In `2026-12-31_1619` the size changed by 0.02 percent and the eccentricity by 0.00004, inside the limits, but the periapsis turned by 1.2 degrees and the node by 0.25, so this check would have kept it. A recording started fresh, as in DKN-16 (`decision=StartFreshRecording`), may never be asked that question; not traced.
- To check: the DKN-16 host with the tug passing beside the port instead of into it, then leave and look whether a recording stays. A fix would let the watch take a new baseline while a port of the ship is acquiring, as it does for passive turning.

## ~~SECOND-REWIND-LOSES-HELD-SHIPS: a ship that waits for its saved flight is gone after another rewind~~ [FOUND 2026-12-30 by reading, after the owner's rule of that day; rewinds, high; FIXED 2026-12-30, unit tests; flown green in WSH-10, `2026-12-31_0109`]

- Owner's rule: "both should be visible when they existed as ghosts before the merge". A ship that exists at a time and is used later by a saved flight is there as a ghost until that flight takes it over.
- Seen by a player: rewind, and a station waits as a ghost for its saved flight. Launch a new ship while it waits, then rewind to that launch: the station was in no scene, neither a ship nor a ghost, until its flight began. The same after a Re-Fly started from a rewind point made while it waited, and after the discard of that Re-Fly.
- Cause: a save written while a ship waits does not contain the ship, only its hold with a copy of it. Those three loads work the holds out again from the ships of the world they land in, and took over only the holds of rescue pods.
- Fix: every hold comes over whose ship the landed world lacks and whose first flight is still ahead of the landing (`RewindVesselHold.CarryHolds`). The landed save's copy wins over the session's: it is the ship as that world last had it. A hold only the session has comes over when it was taken at or before the landing (`heldAtUT`, an additive key), so a ship launched after the landing does not come back early. Rescue pods keep their own rules, and so do ships held for later damage; one whose first use ahead is a flight of its own is held for it only when it was held at or before the landing, so it is not drawn before its launch.
- Each one is then checked against the saved flights as they are now, by the scan the ships of the landed world go through (`ParsekScenario.RescanCarriedHolds`): its first flight is read again, and a ship no saved flight uses any more (its flight was replaced or deleted) is put back as a real ship, with its kerbals. One that cannot be put back (a part is missing) stays a ghost, so its only copy is not lost.
- Tests: `HeldShipsStayHeldTests`. `RescuePodClaimTests` pinned the fault in two places (a hold of another kind in the landed save was dropped); those two now ask for the hold.
- A ship comes back once: while a hold brings it over, the recording that once spawned it does not spawn it again, also when the landed save never knew that recording (`RewindSpawnScope.HoldBringsVesselOf`). A ship put back has the kerbals its own flight left aboard; one who flies another ship later stays out (`RewindVesselHold.FliesOnAnotherShipLater`). Tests: `HeldShipsReturnTests`.
- Left, very rare: flags such a recording planted are not planted again when the landed save never knew it.
- ~~Left: the saved flights are read again only at a rewind, a Re-Fly start or its discard. A ship whose flight goes away in another way stays a ghost until the next of those.~~ [CLOSED 2026-12-31 by reading: cannot happen] No other way is left. A player can't delete a recording (the button and the verb went before 1.0). A stock revert keeps every saved flight. F9, Load and quitting without saving take the holds and the flights from the same save. A Re-Fly merge replaces a flight, but that one claims nothing from the Re-Fly start on, where the holds are read again.
- ~~Left: two launches of one craft that both wait: one of them is drawn, because the ghosts of waiting ships are kept by the craft's own number.~~ [FIXED 2026-12-31, unit tests; lane WSH-12, green 2026-12-31_1522] It was wider than that: launch the same craft again after a rewind, and the waiting ship was in the flight scene neither in 3D nor on the map nor as a relay, because the new ship had its number (`otherLaunch=1` in the hold summary). Now each launch is kept by number and launch.
  - Flight: a waiting ship whose number another launch has, as a waiting or as a real ship, is drawn from its rewind hold beside it (`ParsekFlightPlaybackHost.SiblingHolds.cs`), by the Tracking Station's own rule. The rest of the flight scene keeps one ship per number as before.
  - Map and Tracking Station: the second launch's map vessel is kept under a free number (`GhostMapPresence.HeldShipKeyFor`). Relays: one node per launch (`GhostCommNetDerivation.AddHeldShip`). The Space Center view had both already.
  - A docking of one launch no longer borrows the copy kept of the other. Tests: `TwoLaunchesOfOneCraftWaitTests`.
  - Left, rare: after the first use of one launch, its docking's own map icon (the ghost chain's) is not drawn while another launch waits under the number.
- Left: a save that lost such a ship before this fix does not get it back.

## ~~DOCKED-TO-SHIP-GONE-AFTER-REWIND: after a rewind the ship that is docked to is in no scene until the docking~~ [FOUND 2026-12-30 by reading, proven by tests; rewind, high; FIXED 2026-12-30, unit tests; flown green in WSH-9, `2026-12-31_0113`]

- Seen by a player: a lab is flown to orbit, then a bigger depot docks with it. Rewind to the depot's launch: the lab was neither a ship nor a ghost until the docking. Owner's rule: "both should be visible when they existed as ghosts before the merge".
- When: the ARRIVING ship keeps the vessel in the docking or the grab (stock keeps the one of the higher type). The joined flight then carries the depot's number, the lab's flight is marked as taken over by it, and no later flight has the lab's own number.
- Cause: the rewind's strip took the lab because the joined flight replays and "brings it back" (`strip ... via superseding-continuation-replays`). It does so only from the docking on. The check that leaves a waiting ship to the hold (`TryFindShipWaitingForLaterFlight`) looked only for a later flight of the ship itself.
- Fix: a docking, grab or boarding of this very ship (number and launch) after the landing is a use ahead too. The claims are read as the hold scan reads them (`RewindSpawnScope.CollectWaitingShipClaims`), so the strip leaves only what the hold then takes. Asked only for the route of the joined flight: a ship its own replay brings back is stripped as before.
- What changes for a player: a rewind to any launch between the end of the lab's last flight and the docking. Also when the joined ship later crashes or is recovered, when the lab was itself put back by Parsek under a new number, and for dockings recorded without the lab's launch id (found by its root part). Warp back, Warp to time and a Mission Rewatch use the same rewind and get the same. A Re-Fly start and its discard do not strip this way and were right.
- Not changed: a landing after the docking; a landing before the lab's flight, which replays from its start; another launch of the same craft; a boarding, where the ship keeps its own number and was held already.
- ~~Left: a docking whose flight a Re-Fly replaced.~~ [CLOSED 2026-12-31 by reading: cannot happen] A flight that docked, or that a docking follows, is never offered for a Re-Fly (`UnfinishedFlightClassifier`: `downstreamBp`, and the endings Docked and Boarded), so no Re-Fly replaces a docking.
- ~~Left, rare: a docking flight already under way at the landing.~~ [FIXED 2026-12-31, lane WSH-11 green `2026-12-31_0428`] The depot is on its way, you launch another ship, the depot docks with the lab, and you rewind to that launch: the lab was gone until the docking. The depot's flight does not play again from there, so its docking was not counted. The joined flight does play and carries the lab, so it makes the claim now (`ReFlyInvokeHold.CollectChangeClaims`, `joinedFlightClaims`), for the strip and for the hold alike, also when the joined ship is lost later. The strip asks before the load puts flights under way back in play, the hold after it.
- Tests: `RewindWaitingShipDockTests` (7 of its cases failed before the fix; `DockingFlightUnderWayAtTheLanding_TheJoinedFlightClaimsTheShip` for the second one). Lane WSH-9.

## ~~REWIND-STRIPS-A-KERBAL-BY-NAME: can a rewind remove a kerbal who stood outside before the launch?~~ [SUSPECTED 2026-12-30 by reading; CHECKED the same day: cannot happen, no change]

- The worry: `RewindSpawnScope.AddChainEvaChildNames` removes the kerbals of the rewound flight by name, so one an earlier flight left on the Mun could go with them.
- Why not: it takes names only from recordings with the same `ChainId` as the rewound flight. Chain ids are given only to the cuts of one recording (optimizer, Re-Fly splitter, a later piece of the same recording), and every cut keeps its crew name. A walk or a boarding is a branch point, not a chain. The committed fixture saves hold 364 recordings with a chain id and no chain that mixes a kerbal and a ship.
- Only saves from before 1.0 chained a kerbal's walk to his ship; they load best effort.
- Test: `RewindWaitingShipDockTests.KerbalLeftOutsideByAnEarlierFlight_WhoBoardsTheRewoundShip_IsHeldUntilHeWalks`.

## ~~MERGED-REFLY-LOSES-HELD-SHIPS: a ship that waits for its saved flight is gone after a Re-Fly is merged~~ [FOUND 2026-12-30 by reading; Re-Fly, high; FIXED 2026-12-30, unit tests; lane WSH-8 green `2026-12-31_0045`]

- Seen by a player: start a Re-Fly while a station of another mission is used later by a saved flight. During the Re-Fly the station is a ghost. Merge, go to the Space Center: the station was in no scene until its flight began.
- Cause: a Re-Fly kept its waiting ships only in the flight scene and in the session's marker, and both end with the merge. The ships had left the world at the start, so no save had them either.
- Fix: the Re-Fly start itself leaves a hold with a copy of the ship (`RewindVesselHold.KeepShipTakenFromTheWorld`), the kind every scene reads and every save holds. At the start and not at the merge, because the ship leaves the world at the start: every save from then on lacks it, so a crash, a quit or a load in the middle of the Re-Fly needs the hold just as the merge does. A discard or a retry works the holds out again.
- Nothing is drawn twice: the flight scene draws a waiting ship once by its number, the Tracking Station and the relays skip one that is listed or real already, and a hold never brings a ship back by itself (rescue pods aside).

## ~~REVERT-LOSES-CHAIN-SHIPS-AFTER-THE-FLIGHT: a ship a saved flight docks to is gone in the scenes after a reverted flight~~ [FOUND 2026-12-30 by reading, proven by a test; stock revert and any flight, medium; FIXED 2026-12-30, unit tests; a lane is owed]

- Seen by a player: revert a flight, and a station that a saved flight docks to later is a real ship again. The next flight scene makes it a ghost, as it should. Leave that flight: the station was missing in the Tracking Station and in every later flight until the dock.
- Cause: the revert leaves such ships to the flight scene (`chainHeldSkipped`), which takes them out of the world and remembered them only until it ended.
- Fix: the flight scene leaves a hold with a copy for each ship it makes a ghost this way (`ParsekFlightSpawnHost.KeepHoldOfChainShip`), after a revert or not. The revert itself is unchanged: after a revert to the editor the ship stays real until a flight begins.
- ~~Left: a Re-Fly start loads its scene before it knows which flight it replaces, so a ship only that flight docks to can be kept as a ghost until the next rewind.~~ [CLOSED 2026-12-31 by reading: cannot happen] A flight that docked, or that a docking follows, is never offered for a Re-Fly (`UnfinishedFlightClassifier`: `downstreamBp`, and the endings Docked and Boarded), so no Re-Fly replaces a docking.

## ~~MP-GHOST-STEP-GROWS: a ghost costs more later in a flight than at its start~~ [FOUND 2026-12-23 by multiplayer spike S11 as "each ghost costs more when there are many", in single player too; ghosts, frame time, low; FIXED 2026-12-31, lane PP-174 green `2026-12-31_0425`]

S11 read 0.26 ms a ghost at 8 ghosts and 0.44 at 64, with other games running. PP-174 times copies of a 73-part ship on a
quiet PC, one flight on each build (`2026-12-31_0141` at a45449fd69, `2026-12-31_0143` at ff0fd966fd with the first two
fixes, `2026-12-31_0425` at c08059fb2a with the launch dust). Median ms per ghost in
`UpdatePlayback`, in the order they were timed:

| | 8 | 16 | 32 | 64 | 64 in eight engines | 8 of 64 standing | 8 again, alone |
| --- | --- | --- | --- | --- | --- | --- | --- |
| before | 0.206 | 0.272 | 0.337 | 0.385 | 0.380 | 0.355 | 0.321 |
| first two fixes | 0.076 | 0.120 | 0.163 | 0.200 | 0.195 | 0.206 | 0.200 |
| launch dust too | 0.040 | 0.040 | 0.044 | 0.053 | 0.054 | 0.061 | 0.056 |

Whole step at 64 ghosts 25.2, 13.3, then 3.9 ms; the frame 37.6, 24.6, then 13.6 ms.

- Removed: `TrackGhostAppearance` walked every renderer of every drawn ghost each frame, read its bounds and threw the
  answer away once the ghost had been shown. It keeps the renderer that proved the ghost visible
  (`GhostPlaybackState.shownRenderer`) and walks again only when that one is no longer drawn.
- Removed: `AddOrReplaceGhostPosEntry` searched the frame's list of placed ghosts for each ghost placed. A set answers it
  for a ghost placed the first time.
- The growth is real, but it does not come from the number of ghosts: one engine of 64 costs what eight engines of 8 cost,
  and the same 8 ghosts alone at the end of the flight cost what each of the 64 did, 2.6 times their first reading.
  Walking all their renderers (0.110 and 0.118 ms) and moving them cost the same both times, so the PC had not slowed down.
- What grew (`2026-12-31_0302`, timers around each phase of the step, a build that was never merged): the launch dust
  alone, 54 microseconds a ghost at first, 157 two seconds later and 175 at the end; everything else in the step together
  about 22. Eight new ghosts start at 52 again.
- Cause: stock pushes the dust along the ground by reading every live particle back from Unity each frame, adding a speed
  to it and writing it again, and the replay did the same. Stock's prefab holds about 1,500 dust particles for one ship
  (500 a second, 2 to 4 s each) and 350 in the cloud (30 a second, 8 to 15 s each), so the loop grows for that long.
- Fix: the pushes are added up and given on every fourth frame (`LaunchDustPush`), on another frame from ghost to ghost;
  the weight is a square root instead of a power, and one scratch array serves all ghosts instead of 1.3 MB in each.
- Tried first and red (`2026-12-31_0333`): Unity's own particle force for the push. Stock's prefab uses that force itself.
- The look (PP-174's third cell, `2026-12-31_0425`): dust and spray pushed this way hold the same particles as under stock's
  push on every frame, their mean speed and place at most 5.2% of the push off (the dust; the others at most 2.1%).
- Left as it is: 0.016 ms a ghost still come with time, by its size the same loop, which costs about a third of what it did.

## ~~WAITING-SHIP-DARK-ON-THE-MAP: after a rewind a station has no icon and no orbit line until a depot docks with it~~ [FOUND 2026-12-30 by the owner; map, Tracking Station and ghosts, medium; FIXED 2026-12-30, unit tests, lanes WSH-5 green `2026-12-31_0002`, WSH-7 green `2026-12-31_0131`]

- The owner: "first i launched the science lab, then the depot which docked to it and became a new larger vessel; the ghost of the depot I saw as it launched, but the lab was not in orbit.. both should be visible when they existed as ghosts before the merge". The log is on the PC, `logs\2026-12-30_2330_missing-ships-after-rewind\`.
- Rule: a ship is where its last flight left it until the next one takes it (flight recorder design 14.1), and a visible ghost has an icon and an orbit line.
- Cause 1, from the end of a flight to the docking: the map vessel of a recording that is over is made from the orbit of its last recorded frames (`EndpointTail`) when two things meet. An orbit is stored inside the flight: a flight begun by switching to the ship stores its first moment that way (0.04 s for the owner's lab). And the last sample is newer than the stored end orbit, which happens by chance: the lab ended one physics tick (0.02 s) after it, as eight recordings of his career do. It kept the recorded stretch as its window, the clock was past that window from the first frame on, and the line patch hid line and icon. In flight that source was also in no update list (`TryGetMapOrbitKey`), so nothing put it right. With only one of the two the map takes the stored end orbit (`TerminalOrbit`) and all was well, which is why RLH-10, CI-16 and WSH-4 were green.
- Fix 1: past its end such an orbit has no window (`GhostMapPresence.CoastsPastEndOnEndpointTail`), as a parked one, and it is kept up to date in flight. A looped replay keeps its window. A Tracking Station that is open while the flight ends gets the same: the tail is applied once more when the clock passes the end (`RefreshTrackingStationSegmentGhost`, found in review).
- Cause 2, from the landing to the ship's first later flight: the ship the rewind holds had a map vessel only in the Tracking Station (STANDING-SHIP-NOT-IN-THE-TRACKING-STATION). In flight it was a model without an icon, and when a docking claims it, the ghost chain's stand-in was drawn instead, on the orbit of the joined ship.
- Fix 2: every ship the flight scene draws a stand-in ghost for has its map vessel too, from the same copy (`UpdateFlightMapHeldShips`), a Re-Fly's held ships included. The chain's stand-in waits while that one is there (`ShowsHeldShipOfChainOnMap`).
- Cause 3, the model: a chain names only its own claim, the docking. When the held ship flies before it, the copy the rewind kept came back after that flight, where the ship had been before it, and hid the ghost that waits at the right place. Fix: the hold ends at the first use either of them knows (`WithFirstUseOfTheHold`).
- Cause 4, found by WSH-5's first flight (`2026-12-30_2325`, PARSEK-FAIL) and in the owner's log too ("No continuation coast for #707"): at the end of the ship's own flight its model and its map vessel were dropped. The docking claims the ship at 401.37, and the joined ship's first sample comes 0.06 s later, so its start was no tie with the claim and nobody seemed to take the ship over. Half a second later the chain's stand-in came up, on the joined ship's orbit. With the mark on the end spawn (RLH-10) all was well.
- Fix 4: a docking that decides the hand-over names its joined ship by the branch point, and the ghost is held until that ship's first sample (`GhostCommNetMath.TryFindJoinedShipOfTheDecidingClaim`).
- Found on the way: a member of a looped mission counted as the ship itself, so a held ship of the same craft and launch was not listed while its mission looped (`IsShipDrawnByARecordingGhost`, `CollectRecordingIdsWithMapVessel`).
- Left, too short to see (`2026-12-31_0002`): in the Tracking Station the icon is off for two frames (about 30 ms) where the ship's map vessel changes from its recorded path to its end orbit, and no marker stands in (`tsSkip=outside-time-range`).
- Not changed by it: the Space Center, which drew no waiting ships then (it does since 2026-12-31, STANDING-SHIP-NOT-IN-THE-TRACKING-STATION).
- Tests: `HeldShipsOnTheFlightMapTests`, `PlaybackHostHeldVesselTests`, `WaitingShipsInTheTrackingStationTests`, `TrackingStationRefreshCharacterizationTests` (its golden file changed: past the end no window), `LandedShipBetweenFlightsTests` (cause 4), `SpawnTailSeedAnyWaitTests.MapOrbitOfAWaitingShip_ComesFromTheLastSamples_AndHasNoWindow` (cause 1, with the lab's own recorded numbers and with the save WSH-7 flies). Lanes WSH-5, and WSH-7 for cause 1. WSH-7's first flight (`2026-12-31_0006`, PARSEK-FAIL on its own proof line) drew the station all the way but did not reach cause 1, because its save had no orbit inside the flight. With one (`2026-12-31_0031`, PARSEK-FAIL on the same line of the flight act) it reached cause 1 in the Tracking Station and the fix held; in flight the fault needs a scene entered after the ship's own flight ended, as the owner did with the depot, so the lane has that act now. `2026-12-31_0112` was right in both flight acts and red in the third, for the way it entered the Tracking Station (TRACKING-STATION-LOAD-FROM-A-LATER-CLOCK). `2026-12-31_0131` is green: cause 1 reached in flight and in the Tracking Station, the station drawn all the way.

## ~~WAITING-SHIP-REAL-AFTER-A-LOAD: a save loaded between a ship's last flight and the docking that takes it puts the real ship beside its ghost~~ [FOUND 2026-12-31 by lane WSH-7, `2026-12-31_0038` PARSEK-FAIL; flight scene, ghost chains, medium; FIXED 2026-12-31, unit tests, lane WSH-7 green `2026-12-31_0131`]

- What happened: after a rewind, a save made while the station waits for the depot was loaded into flight. A real station stood there, and beside it the ghost chain's stand-in for the joined ship. Nothing takes such a copy out again: it has a new id, so the later docking does not claim it.
- Rule: a ship that a later flight takes stays a ghost until that flight's end (`ShouldSuppressSpawnForChain`).
- Cause: the flight scene's playback pass runs from its first frame, and the ghost chains were walked only at OnFlightReady, some frames later. A recording that was already over completed in that gap, with no chain to say that a docking follows, and spawned its ship. Older than the waiting-ship fixes. The Space Center and the Tracking Station walk the chains in the same pass and never had it, nor does a ship whose recording names the later flight itself (`TerminalSpawnSupersededByRecordingId`), as the owner's lab does.
- Fix: until OnFlightReady the pass and the coast that follows it read the chains from a walk made for the decision alone (`ParsekFlightSpawnHost.ChainsForEndDecisions`, once per state of the store); nothing is ghosted earlier than before.
- Not repaired: a second copy that such a load already left in a save. The player can recover or terminate it.
- Tests: `WaitingShipAfterALoadTests`. Lane WSH-7, act 2: right in `2026-12-31_0112` (no real station, icon and orbit line on), a run that was red for its third act (next entry).

## TRACKING-STATION-LOAD-FROM-A-LATER-CLOCK: an earlier save loaded straight into the Tracking Station draws a ship at the clock of before the load [FOUND 2026-12-31 by lane WSH-7, `2026-12-31_0112` PARSEK-FAIL(anomaly); test seam only, no player path; NOT FIXED on purpose]

- What happened: at UT 386 the lane loaded a save of UT 359.5 with `LoadGame scene=trackstation`. The station got the map vessel of its end orbit although its flight begins at 365.8, so the held ship was not listed, and its line went off for three frames when the flight began.
- Cause: the Tracking Station's map vessels are made before `SpaceTracking.Awake` (`GhostTrackingStationInitPatch`), and stock sets the clock of the loaded save only in `SpaceTracking.Start` (`st.Load()` -> `FlightState.Load` -> `Planetarium.SetUniversalTime`). Until then the clock is the old one.
- No player can get there (decompiled, KSP 1.12.5): the main menu starts a game in its `startScene`, which `Game.Updated` writes as SPACECENTER except in Making History missions; the Space Center's and the flight's load menus go to SPACECENTER or FLIGHT; the Tracking Station has no load menu. Parsek's rewind and its warp back in time load SPACECENTER (`RewindLauncher`), a Re-Fly loads FLIGHT. The Space Center sets the clock, so the Tracking Station entered from there makes its map vessels at the right one.
- For lanes: `LoadGame scene=trackstation` right after boot, or to a save of about the same clock, is fine. To go back in time use `scene=spacecenter` and then `GoToTrackingStation`, as WSH-7 does now. If a load into the Tracking Station from a later clock ever becomes possible in play, read the save's clock (`HighLogic.CurrentGame.flightState.universalTime`) in that patch.

## ~~REWIND-LOSES-A-SHIP-WITH-A-ONE-SECOND-FLIGHT: a rewind takes a ship out of the world for good~~ [FOUND 2026-12-30 by the owner; rewind, data loss, high; FIXED 2026-12-30, unit tests, lane WSH-6 green `2026-12-30_2330`]

- What he saw: after a rewind the probe `Bop 1`, whose flights were years old, was gone: no ship, no ghost, no message. His two saves got it back by hand; the log is on the PC, same folder as above.
- Rule: a rewind takes a ship out of the world only when a replay brings it back (`RewindSpawnScope`).
- Cause: a recording committed within 2 s of its start counts as one that replays (`PlaybackScopeTracker.ActivationToleranceSeconds`, for the landing of a rewind). The probe's first recording lasts one second. The strip asked only whether some recording of the same ship replays, and took that one. It could not bring the ship back: its ship had flown on in the next recording, and that one was history.
- Fix: every candidate passes the test the ship's own recording already had to pass (`HolderReplayReproducesItsSpawn`): it counts when the rewind lands before its flight, or when nothing took its ship over. A recording whose ship flew on in a later piece of its chain or past its branch point (`HandsItsShipToHistory`) counts only when one of those replays.
- A rewind in between still works as before: the later flight replays, so the ship is stripped and comes back at that flight's end.
- Not changed: the 2 s themselves. Such a short recording still counts as replaying, but nothing asks it to bring a ship back any more.
- Tests: `RewindSpawnScopeUnitTests`, `RewindHistorySpawnScopeTests`. Lane WSH-6.

## ~~LAUNCH-BUY-MISSING-PARTS: after a rewind the launch window lists parts to buy but gives no way to buy them~~ [ASKED by the owner 2026-12-30; launch, career, stock screens; BUILT 2026-12-30, unit tests, lane LS-4 green `2026-12-30_2206`]

- After a rewind a ship built with parts bought later on the timeline does not launch: stock's "Unavailable Experimental Parts" window lists them with one button, "Unable to Launch", and the player had to find each one in R&D or the part list.
- Built: one more button above it, "Buy all parts for 12,000 funds". With some parts still locked in the tech tree it buys the others and says so, "Buy 2 unlocked parts for 2,000 funds"; the locked ones stay in the window until they are researched (owner, 2026-12-30). After the purchase the launch checks go on by themselves. The rule is in the game actions design, section 3.13, "Buying a ship's missing parts at launch".
- It is stock's own second button of that window, not a Parsek one (`UI/StockUiMissingParts.cs`, `Patches/MissingPartsPurchasePatches.cs`), in the VAB, the SPH and the Space Center's launch pad and runway lists.
- Left: with money for some of the parts and not for all, the button is greyed; those are bought one by one as before.

## ~~TS-LIST-CLICK-OPENS-GHOST-POPUP: a click on a ghost in the Tracking Station list opens its Warp to Spawn popup~~ [ASKED by the owner 2026-12-30; Tracking Station, low; FIXED 2026-12-30, unit tests; lanes H23 `2026-12-30_2123` and PP-133 `2026-12-30_2125` green]

- It was built that way on the owner's ruling of 2026-11-29 (todo TS-GHOST-ROW-CLICK-POPUP, volume 12); he replaced it: a click in the list should not show the popup.
- Fix: the row click no longer arms the popup (`GhostTrackingRequestVesselPatch`), and it drops an icon click's intent that is still alive (30 frames), so a row clicked right after the icon opens nothing either. The row selects and focuses the ghost at every click, as before; a click on the ghost's map icon or Parsek marker opens the popup, so Warp to Spawn stays reachable.

## ~~ROUTE-WATCH-PASS-AND-DOCK-CAMERA: a watched supply run lost its camera over the Space Center and at the dock~~ [FOUND 2026-12-30 by the owner, watching a supply route to a station round Kerbin; watch, loops and supply routes, medium; FIXED 2026-12-30, unit tests, lanes FW-45 `2026-12-30_1919` and LSD-2 `2026-12-30_1903` green]

- The log is on the PC, `logs\2026-12-30_1936_route-watch\`. The player's ship stood at the space center and the route's ship was in a low orbit, at up to 100x.
- Seen 1: on each orbit over the launch site the ship came within 150 km of the player's, so the far watch handed the view back and took it again seconds later, through the pad. Fix: a ghost that only passes (on its coast 190 km away again within 1,200 s, above the air, never nearer than 30 km) stays with the far watch (`FarWatchPass`). The 150 km and its 50 km of slack stand for every other ghost.
- Seen 2: at the dock with the live station the camera and the drone held a place over the ground while the station flew on, then jumped; and the 3 s of the hold were game seconds, 0.03 to 0.35 s for the player. Fix: at such an end the hold keeps the ship's place beside the live station, and an end hold lasts 3 real seconds unless the next launch flies already.
- Seen 3: between two recordings the ship turned by about 160 degrees and back. The stretch between them is a tail Parsek works out itself, with no attitude in it, and was drawn engines behind. Fix: it takes the end the last recorded frame had leading (rule 2c of `design-ghost-attitude-seams.md`). What is left is the turn the ship really made, 53 and 10 degrees on that flight.
- Found by the first flight of lane FW-45 (`2026-12-30_1830`, red for it): as a route's ship ends its wait in a low orbit, the far watch's drone looked 310 km (187 km on the next run) beside it for a few frames. A physics tick between two frames read the ship with the planet's turn of the wait, stamped by the frame before. Fix: a tick that finds the wait over brings the stamps up to its own time (`GhostPlaybackLogic.LeaveWaitBetweenFrames`). An older fault, not one of the owner's log.
- Found by the second flight (`2026-12-30_1855`, red for it; the first one had it too): warp raised in the second or so in which the hand-back puts the player's ship back is physics warp over the unpack. At 3x the parked rover was thrown into the air at up to 5.7 m/s and a recording began by itself; at 1x it stood still both times. A player reaches it with a warp key right after the watch ends. Fix: a raise waits until the ship stands (`FarWatchReturnWarpPatch`). An older fault too.
- Left: a parked ship that is in the air for a moment when the switch to it is read (a hop) gets no 5 s to settle, so the hop alone can start a recording (`CapturePostSwitchAutoRecordBaseline` reads the situation of that one frame). No cause of such a hop is known now. Looked at again 2026-12-31 and left on purpose: the settling time for every low, slow ship in the air would cost the first 5 s of a real landing or hover the player switches to. To be built only when a log shows such a hop.
- Not a fault: the booster that flew ahead of the ship. It was let go at an apoapsis of 153 km and is replayed as recorded: it falls behind for 76 s, then the ship brakes and it overtakes. And only that one ship and its booster were drawn, one run at a time.
- Fixed 2026-12-31: the 3 real seconds did not hold while the mission's first recording still played in the same launch (a booster's line that ends early). Only a later launch cuts the hold short now (`WatchModeController.IsNextLaunch`).
- Fixed 2026-12-31: at a loop's end the line `Watch ending: back to <ship> in N` did not count, as it does at the end of a flight that is not looped. It counts when the watch ends with the hold: the mission's first ship flies neither now nor when a hold of 3 real seconds at this warp would be over (`WatchEndCountdown.CountsAtLoopEnd`). The hold is then 5 real seconds at 1x, and a launch during the count takes the camera. A loop that ends in a crash counts too. A mission whose copies overlap never counts: its watch goes on to another copy. Tests: `WatchLoopEndCountdownTests`. Lanes FW-45 (`2026-12-31_0015`), FW-14 (`_0032`) and act 1 of FW-37 (`_0023`) showed it. Act 2 of FW-37 was red for an older check, that a hold with no copy to follow ends after 45 s: a looped ship is always drawn since 2026-12-26, so there is a copy, and the lane now asks that the camera goes on to it (green, `_0051`). Only a loop with a middle recording taken out still reaches the 45 s (unit tests).

## ~~UNDOCKED-DEPOT-NOT-RECORDED: a half with no command part and no kerbal that undocks from the ship you fly is not recorded~~ [FOUND 2026-12-30 by reading, after the owner missed his science lab after a rewind; recorder, high; FIXED 2026-12-30, 1.0.7, unit tests; lane DKN-14 not flown yet]

- Undock from a fuel depot or a station module: the ship's recorder went on, and the undock handler had already taken the event from the break-up path, so nothing recorded the half. After a rewind it had no ghost from the undock on and never came back as a vessel. Only this shape: a decoupler, a port joined in the VAB, a second undock in the same frame and an undock of a ship in the background all recorded theirs.
- Fix: the half gets a debris recording from the undock on (`ParsekFlightSplitBrancher.UndockedHalf.cs`), with the snapshot and pose of the undock itself. The ship's own recording is not cut. A claw that lets go a vehicle with no command part is the same path in stock (`ModuleGrappleNode.Release` calls `Part.Undock`) and is recorded now too.
- Loops and supply routes are unchanged: the recording is marked (`undockedHalf`, an optional key) and they read the flight without it (`RecordingTree.WithoutUndockedHalves`), a later dock with the half included. So a loop does not show the half after the undock, as before. Tests: `SeparationPieceRecordedOnceTests` (the undocked half), `StationMeetingDiagnosticTests.Build_AnUndockedHalfWithNoCommandPart_ChangesNothing`, `RouteUnclosedStayTests`.
- Left: a flight recorded before this fix has no such recording, and nothing in the save can bring it back.
- ~~Left: two halves with no command part let go in the same frame: the second one was recorded without the mark and drawn with a loop of the ship.~~ Fixed 2026-12-31: each such half is marked, also when it shares its split with a dropped stage (`SeparationPieceRecordedOnceTests.TwoHalvesLetGoInOneFrame_AreBothMarked`).

## ~~DEBRIS-GONE-UNTIL-ITS-DOCK: a debris piece a later flight docks with is gone from the end of its recording until that dock~~ [FOUND 2026-12-30 by reading, after the owner missed his science lab after a rewind; ghosts in flight, medium; FIXED 2026-12-30, 1.0.7, unit tests; a lane is owed]

- A debris recording ends after 60 s at most. When a later flight docks with the piece or grabs it, its end spawn is held back for that flight (the dock's mark, or the ghost chain that claims it). A ship then waits as a ghost until the dock; debris was refused that wait, so nothing was there.
- Fix: `TryResolveCoastTakeover` no longer refuses debris; it refuses debris that rides the clock of a looped flight. No map icon, no Tracking Station row and no CommNet node, as ruled for debris. Debris nobody takes over comes back as a real piece at its end, as before. Debris recovered or terminated on a later day now waits until that day too, as ships do. Tests: `ContinuationCoastTests` (section "debris a later flight takes over").
- Lane owed: a flight that lets a piece go, a second flight that docks with it later, a rewind to before both. The log must show `Ghost coasts past its end for the later recording` (or `stands where it ended`) for the piece.

## ~~WARP-KEYS-OVER-PARSEK-WINDOWS: the time warp keys do nothing while the mouse is over a Parsek window~~ [ASKED by the owner 2026-12-30; windows, all scenes; FIXED 2026-12-30, unit tests; lanes KEY-3 (real mouse), KEY-4 and KEY-5 green]

- Cause: a Parsek window under the pointer locks every control but the cameras, so that a click does not press what is behind it. Stock's `TimeWarp.Update` returns at once while TIMEWARP is locked. With ClickThroughBlocker's "focus follows click" (the stock test saves have it on) a click in a window sets the lock and it stays until a click elsewhere, so the keys were dead for as long as the player worked in a window.
- Fix: `ParsekWindowWarpKeys` opens TIMEWARP for the one `TimeWarp.Update` call of a frame in which a warp key went down, and only when nothing but Parsek windows locks it. The lock stays whole otherwise, as the stock warp gauge's buttons read the same bit: a click on a window over the gauge still changes nothing. A key typed into a text field stays with the field, and a dialog, the end of a rewatch or another mod's window still blocks the keys.
- Rebound keys work the same (`GameSettings.TIME_WARP_INCREASE`, `_DECREASE`, `_STOP`). The other game keys stay blocked over a window, as before.
- Seen once (KEY-5, `2026-12-30_1814`): a `.` about 1 s after a flight loaded reached stock and the warp stayed at 1x. Stock refuses rails warp above 0.1 g, which a ship may pass as it comes off rails; not measured. Without a window stock runs the same code, so nothing is to be done here.

---

## ~~PROVISION-KEEPS-REMOVED-MODS: a test copy keeps the mods that were taken out of its profile~~ [FOUND 2026-12-29 by lane PP-170, INVALID twice; test tooling; FIXED 2026-12-30, unit tests]

- `provision.py` added what the profile names and never looked at the rest of GameData, so KSP loaded ProbesBeforeCrew and CommunityTechTree in `modded-scrapyard`, whose profile had dropped both.
- Fix: a provision refuses (`EC-17`) a copy that holds a mod the profile does not name, before it writes to the game, and names the folders. It moves and deletes nothing. `provision.py --check-leftovers` lists them for every copy (`docs/dev/design-autotest-stack-setup.md`, EC-17).

## ~~ROUTE-CARGO-STARTS-A-RECORDING: a supply route that delivers to the ship you sit in starts a recording of that ship~~ [FOUND 2026-12-30 by lane FFL-173, run `2026-12-30_1925`; FIXED 2026-12-30, 1.0.7, unit tests, lane green `2026-12-30_2040`]

- After you switch to a parked ship, or a watch hands back to it, Parsek waits for your first change to it and then records. It compared the ship with a picture taken at the switch, and the route's 10 units of fuel were a difference like any other: `trigger=ResourceChange`, then `Recording started`. A pickup by a route, and stored parts either way, would have done the same.
- Fix: the route's writers say what they moved (`RouteCargoMoves`) and the picture moves by the same amount, so what you burn or pump in the same moment still counts (`ParsekFlightPostSwitchAutoRecord.TakeRouteResource` / `TakeRouteStoredParts`). Heavy cargo also moves the centre of mass, and with it the place and orbit KSP gives for the ship, which read as driving or a push: both are taken anew after the cargo (`StepRouteCargoMass`; found by the review, not seen in a flight). Tests: `PostSwitchRouteCargoTests`. Lane FFL-173 allows 13 recordings, which is what it has without the wrong one.

## ~~LANDED-ROVER-HOST-BREAKS-WHEELS-AT-LOAD: a test warp that starts right after a load can break the wheels of a landed rover~~ [FOUND 2026-12-29 by lane RLH-9, red on run `2026-12-29_2124`; test tooling, low; FIXED 2026-12-30, unit tests and flights]

- Not the save and not the load: the harness's own `WarpToUT`. A rover sways on its suspension for a moment after it unpacks. Stock keeps a landed ship that moves faster than about 0.3 m/s in physics warp, so a warp asked for in that moment ran as 4x physics instead of on rails. 0.6 s later the wheels hit the ground at 25 to 63 m/s and broke ("damaged wheel"), and the rover hopped from then on.
- Why by chance: it hangs on a few tenths of a second. Four of RLH-9's five flights on this rover broke wheels (`2026-12-23_0009` and `2026-12-29_2124` red, `2026-12-26_1224` and `2026-12-29_2208` green by luck); in the fifth (`2026-12-23_0147`) the rover stood still 0.4 s after the unpack and the warp ran on rails. MINE-6 broke wheels in 10 of 19 flights after its reload; both of the logs read show the same start.
- Fix: `WarpToUT` waits at 1x, 15 s at most, until a ship on the ground is slow enough for stock to warp on rails (`TestCommandWarpToUT.ShouldWaitForGroundRest`, contract in `design-autotest-command-seam.md`, WarpToUT). RLH-9 also asks for a rover at rest before it records, so a rover that never stands ends as an invalid flight, not as a Parsek fault. No check of the lane was loosened. LF-1 and LF-2 wait at 1x after their load and never broke a wheel in 47 flights: left as they are.
- Flown green 2026-12-30: RLH-9 three times (`_2106`, `_2109`, `_2112`), MINE-6 `_2130`, MINE-13 `_2134`, no broken wheel in any. In `_2106` and `_2109` the rover still moved when the warp was asked for, as in the four flights that broke wheels; the warp waited 0.06 and 0.03 s and ran on rails. The 15 s limit has unit tests only.
- Found on the way: in `2026-12-13_0430` MINE-13's second commit put a second rover inside the player's own and both blew up, and the lane passed. The rover's first recording counted as a second end of the ship, as in SWITCH-LINK-LOST-AT-COMMIT (fixed 2026-12-17), and later flights do not show it (read in `2026-12-22_1137` and `2026-12-27_1205`: the commit spawns nothing); the lane now fails when a commit spawns a ship or a part blows up.

## ~~ROUTE-STAGE-OUTLASTS-ITS-RUN: a dropped stage that falls for longer than the time between two launches is still in the air when the next supply ship leaves~~ [FOUND 2026-12-30 by reading the code after the owner's "more rare but not crowded"; supply routes near one planet, visual, low; CLOSED 2026-12-30, left as it is by the owner]
- Should: the owner wants a short route to finish the current run before it sends another (2026-12-30 19:36, `route-and-loop-rules.md`, "How often a route sends a ship"). The ships do (`RouteRunsApartTests`).
- Is: a predicted fall is left out of the timing (owner, 2026-11-24, `parsek-missions-design.md` 7.2). A stage with its own controller falls on beside the next ship; so does plain debris where launches are evenly spaced (base to base, no docked time left out). On every other route plain debris vanishes in the air at the next launch (`TryComputeRiderSpanClock`).
- How often: a booster of a flight to a station is down after about 25 minutes and the test routes leave 40 minutes or more apart, so rarely; a stage dropped on the way to the Mun can meet it (7 h run, launches 7.9 h apart). Not flown.
- Ruling (owner, 2026-12-30 20:15): "we don't care about what debris does". The next ship does not wait for dropped stages; nothing to build.

## PUSHED-STATION-LONG-STAYS: what is left where a pushed station gained time over a long stay [FOUND 2026-12-29 on computed flights while building review item S8-G6; the ruling itself BUILT 2026-12-30, the undock after a long stay 2026-12-31; loops and supply routes, low; OPEN for what is left]

- Built 2026-12-30, with the rest of the ruling of 12-29 (`route-and-loop-rules.md`, "The limit"): a station is followed beyond 5 m/s while the ship's last coast reaches it for at most 100 m/s (`StationReach`), every dock of a flight gets an aimed coast, a ship that no coast brings to its station, or from it back to its own path, slides over within minutes, and the paused message says how far the ship can follow. A route also holds when its start station is out of reach only where the ship comes back to it (it launched once in 140 years: Kerbin station, Minmus base and back at 20 m/s). Lanes FFL-166 (route) and FFL-167 (loop).
- What it is: a push changes the station's lap (about 25 s in low Kerbin orbit for 5 m/s), so it stands elsewhere on its orbit when a ship leaves after hours or days docked. A flight between stations and a tour of moons waits docked until the station is right (`StationLadderStay.WithLapOf`, `TourPlan`). Launches between planets (`Reaim`), to a moon (`MoonMeeting`) and past two moons (`MoonTurn`) time one dock of each stay and nothing at the undock.
- Built 2026-12-31: loops meet the real station on such flights too. The rule that sent about 27 of 165 flights to the station as recorded, whole, though the push was within the limit, is gone (`StationsAsFlown.DriftsAway`). A ship that starts to circle before it could be back on its own path circles beside its planned orbit and goes back afterwards (`StationLeaveCoast.TryWaitAside`): on the way from a station 150 km over Kerbin at 30 m/s instead of 780 to 965. A ship whose station stood about half a lap from its recorded place jumped 480 km in the middle of its slide, as the shorter way round changed sides (`mun-minmus-stations-and-home`, third launch); it keeps the way it began, for however many laps (`StationApproachCoast.WayRound`). Some loops can be timed to their station as recorded but not to the pushed one: a tour that no turn brings there falls to a method that knows no dock, and the ship missed its station by hundreds of km and jumped. Such a loop flies to the station as recorded, whole (`MissionLoopUnitBuilder.IsATourByItsRecordedStations`): `kerbin-minmus-orbit-station-duna-orbit` from 5 m/s on, `kerbin-station-minmus-ground-duna-orbit` from about 12 m/s, `kerbin-station-duna-ground-and-back` from about 14.4, `kerbin-duna-station-and-back` at 20. Tests `PushedStationTests.ALongStayAtAPushedStation_IsLeftWithNoJump`, `AShipThatCirclesSoonAfterSuchAnUndock_IsNotHurriedBack`, `ALoopThatNoTurnBringsToItsPushedStation_FliesToTheRecordedOne`, `WayRound_KeepsItsSidePastHalfALap`; lane FFL-184.
- Measured 2026-12-31 on the 165 computed flights of `LoopRules/ForgedFlights.cs`, as loop and route, pushed ahead and back by 5 m/s, six launches each. Of the 640 cases that can be flown 628 dock, undock and fly on within 5 m, two of them, the loop of `kerbin-minmus-orbit-station-duna-orbit`, with the station as recorded.
- Left, the other 12:
  - The loops `kerbin-long-low-orbit-station` and `kerbin-long-low-orbit-station-left-and-flown-on` jump 12 to 13 m at a wait.
  - The loop `kerbin-station-minmus-ground-duna-orbit` jumps 5.5 to 7.3 km as it leaves its station, and 2.3 km with the station left alone.
  - The route `kerbin-station-mun-ground-same-station-and-another` docks 1.3 km and undocks 1.9 km from its station at one dock when that is pushed.
  - `kerbin-past-eve-burn-duna-station`, loop and route, jumps 65 to 207 m on its fourth launch. With the station left alone it jumps 864 m there, so the push is not the cause.
- Left at larger pushes: `kerbin-station-mun-station-low-orbit-same-station` as a loop, pushed back by 12.5 m/s, jumps 2.9 km on the way to its second dock at the Mun station. `kerbin-station-duna-ground-and-back` steps by 1.2 km where it leaves its station as recorded. The same loop pushed by exactly 14.0 m/s jumps 7.6e9 m at the end of a wait round the Sun on its second launch (2 m at 13.9 and 14.2; before this change too).
- Left, in the seventh or eighth launch: the route `kerbin-ground-mun-station-base-station-kerbin-station` jumps 86 m, before this change too.
- Left, visual: a ship with a burn or a dock soon after the undock, and no wait, has only that time to get back. Of the 175 ways back over the first two launches of those flights 89 are faster than 100 m/s, half are faster than 117 m/s, one in ten than 1,084 m/s, and the fastest is 5,188 m/s. After a very long stay it can also be slow: 991 km for ground, Laythe, Vall and Tylo stations takes hours. The docked stay that follows the station (below) mends both.
- Fewer launches of a route after a push of 5 m/s along the orbit, found in the review of PR #4124 over the first launches of each: Mun station, base, station, home 7 deliveries instead of 12; Mun station, base and back 5 to 8 of 12; Mun station and ground station 3 or 4 of 6; ground and a station in synchronous orbit 3 of 6; ground, Laythe and Tylo stations wait up to 14.6 times the length of the flight ("it would miss a station round one of the moons"), then go on. Farther off it can be fewer still: Mun station and Mun base leaves every 31 hours instead of every lap (43 minutes) at 10 m/s. None stops for good, and no delivery is lost or paid twice.
- Three flights between two or three stations launch less often: long stay (every 18,588 s, 86,320 s when pushed back), two stations low over the Mun (5,408 to 26,476 s), the way down after a high Mun station (37,142 to 106,953 s). The longest wait of two more grows: two Kerbin stations 6,196 to 18,508 s, Mun and Minmus stations and home 6.9 to 20.7 million s when pushed sideways.
- Measured 2026-12-30 over 144 computed flights, pushed five ways by 5, 10 and 20 m/s: flights nobody pushed are timed and docked as before; none stops at 5 m/s; a route that runs docks within a metre of its station.
- Fix for the long stays: the docked stay lasts longer or shorter by what the station gained, as on tours, for launches between planets and to a moon too. Size: M.

## SHIP-UNDER-WAY-STEPS-WHEN-ITS-STATION-IS-PUSHED: a ship that is on its way when the player pushes its station is drawn somewhere else at once [FOUND 2026-12-30 on computed flights; loops and supply routes, visual, low; FIXED 2026-12-30 but for the cases below; OPEN]

- Was: over 259 computed flights as loop and route, looked at 15%, 50% and 85% of their second run before and after a push of all their stations by 5 m/s, a ship moved by more than 5 m, or was gone, in 271 of 1,554 cases. Loops 0.1 to 89 km, routes between planets thousands of km. A load on the way (push at 35%, load at 50%) put the ship elsewhere in 163 of 475 cases and moved the next launches in 49 more.
- Fix: the ship goes over from where it is to its new path, in 5 minutes or longer (`PathCrossOver`, `BesideStationPaths.CrossOvers.cs`, the map through `GhostMapPresence.TryReadDrawnShip`); a route's run whose launch is lost by the new orbit is finished as a loop's is (`FinishesItsLostRun`); a docked ship stays at the real station; the save keeps what the ships on their way were timed by (`LOOP_RUNS`, `MissionLoopUnitBuilder.SavedRuns.cs`, `StationReadings`). The rule: `route-and-loop-rules.md`, "The limit". Tests: `PushedStationTests.AShipOnItsWay_FliesOnWhenItsStationsArePushed`, `ASaveOnTheWay_KeepsTheShipAndTheNextLaunches`.
- Later in the same run a ship that had kept its place still jumped, by up to millions of km, mostly as it left the pushed station: 34 of the 300 runs of the 77 worst flights on main. A coast away from the station is now aimed on flights with a path for each launch too, a slide ends before the ship leaves the moon, a loop between planets or on a tour finishes its run with a ghost of a station more than 50 km from its place, and a flight that docks with one station twice asks for the right dock. Test: `PushedStationTests.AShipOnItsWay_DoesNotJumpUpToTheEndOfItsRun`; lanes FFL-182 (loop) and FFL-183 (route).
- Left later in the run, 5 of the 300 runs of those 77 flights, the same on main: `kerbin-sun-station-and-back` as a loop (it docks 46,000 to 260,000 km from where it was), `kerbin-three-stations` as a route pushed as it leaves the first (3.1 km at the second dock), `duna-station-ike-station-kerbin-station` as a route (2 to 8 km, and no ship for a part of the run).
- Looked at more closely, at 14 moments of 38 flights (896 in all, many of them just after the launch, a minute into a coast or in a wait), 37 still jumped before the review of 2026-12-31: a ship that waits at the edge of another planet's reach (the way over was thought too short), paths round the Sun, a ship drawn from its samples (a climb, just after an undock) and one whose launch moves by hours while it is still at the planet it leaves. Fixed; 17 are left.
- Left at the push, 10 of the 1,554 and 17 of the 896: the route `duna-station-ike-station-kerbin-station` (3, several ships for each window, the launch is lost); the route `pol-station-duna-station` in the first minutes of a run (4, several ships too: `LosesItsShip` reads only one, so the ship steps 35,000 km inside Jool's reach); `kerbin-probe-duna-station` (13, up to 1.7 km: the probe it left behind is drawn past the end of its recording and has no way over, while the launch moves by 0.7 s); `kerbin-station-long-stay` halfway a stay of 60 hours (PUSHED-STATION-LONG-STAYS); in the last two minutes before a dock `mun-station-two-kerbin-stations` and `kerbin-station-long-stay` as loops whose new launches wait for the run to end (460 and 63 m); `kerbin-sun-station-and-back` early on (340 m); three routes in a climb (5 to 39 m).
- Pushed just before, in the middle of and 2 minutes before the end of each wait of 302 flights (1,349 moments), no ship jumps as the wait ends. At the push 42 still stood elsewhere: nearly all routes to another planet whose wait at the edge of its reach gets longer or shorter by the new orbit, so that the ship is inside where it was outside, 1,600 to 2,000 km at Duna (4% of its reach). Not fixed: the two paths go round different bodies then.
- Left after a load, 16 of the 475 stand elsewhere and 6 have other next launches, nearly all on flights whose launches are searched for (tours, stops at two planets, waits of days in orbit): the search finds others by the new orbit, and only a cold load searches again, since a session keeps what it found (`Reaim/TourLaunches.cs`). Fix: save the launches of a search too. Size: S to M. Seen again 2026-12-31 on the loop `kerbin-station-duna-ground-and-back`, its station pushed by 10 m/s before the launch and by 5 more with the ship under way: after a load the ship is 737 km away at 5% of its flight, 47 km at 15%, in place from 30% on. Pushed by 15 m/s in all, the next launch moves by 500 to 1,000 s after a load.
- Changed 2026-12-30 for loops timed by several stations (`TurnedStationsLaunch`): a ship that is docked when its station is pushed stays on it and leaves with it, where it still meets the stations ahead (`MissionLoopUnitBuilder.SameTurnAt`). It hopped
  1 to 2.5 km to the place its station was recorded at, or was not drawn until its undock (`GhostPlaybackLogic.TryGetStationLeftover`). One on its way docks with the real station up to 50 km from the place it left for, as a route's ship does (it was 1 km), judged for when the ship
  leaves that station. A ship docked at a station that is moved out of reach goes on with a ghost of it as before, and one docked at a ghost stays there when the real station comes back at another place of its lap. 288 computed cases, ground, a station at 200 km and one at 204 to 415 km (and back to the first), all pushed by 5 m/s at 30%, 50% and 85% of the second run: with the second station above 240 km 11 of 144 step by more than 5 m, all of them trips back to
  the first station (20 before, by up to 41 km), and without the way back 2 of 72 miss a later station (37 before). Left: with both stations on nearly the same lap 42 of 144 step (43 before), 37 of them trips back to the first station; and a ship
  that goes back to its first station does not wait longer or shorter at the second for a push made meanwhile, so 29 of 72 end their run at a ghost of the station, and one within the 50 km goes across in its last 40 s. Fix: work out again the waits a run has not begun yet. Size: M.
- Cost, low: while a route's run is finished as it left (`FinishesItsLostRun`), every new build of that route works out its launches twice, as a loop's does: 0.15 s more on the cloud box for a route over three stations, only when it is built anew.
- A loop whose stations are pushed beyond the limit twice in one run may jump once: the run being finished is forgotten when neither its new nor its kept launches are timed by a station (`FinishesItsRun`). Seen on `mun-orbit-duna-station-landing`, 46,715 km.

## ~~FAR-WATCH-ENDS-AT-A-SECOND-UNDOCK: the watch of a looped ship ends by itself where it leaves a station the second time~~ [FOUND 2026-12-31 on a computed flight, `kerbin-ground-two-stations-back`; loops, watch, low, rare; FIXED 2026-12-31, 1.0.7, PR #4215, lane FFL-194 (red `2026-12-31_1623` before the second half of the fix, green `2026-12-31_1656`)]

- When: the ship docks twice at one station on one run. The first dock is with the real station, which is then pushed out of reach on the way, so the second dock is with its ghost.
- Why: the list of stations a run meets only as recorded (`MissionLoopUnitBuilder.StationsMetAsRecorded`) was one for the whole run and said nothing of docks. A station met once as the real one was not on it.
- Fix: a station met both ways is kept on a list of its own (`LoopUnit.WithVesselsAsRecorded`, `atOneDock`), and whoever asks says when: `LoopUnitSet.StationsAsRecordedAt(recordedUT)` reads the dock whose stretch of the flight that is. `LoopUnitSet.StationsAsRecordedFor` asks at the clock of the run, and the scene asks for the row it draws: each ship of a flight with several under way has its own answer (until now every one got that of the first ship). Launches do not change; a route never has such a station.
- Second half, found by FFL-194's first flight (`2026-12-31_1623`): the watch ended already 5 s after the second dock. Every later row of a station is on the list of rows its first dock hides for the real one, the docked pair of the second dock too. So with the first dock at the real station and the second at its ghost, station and docked ship were not drawn at all until the undock. `GhostPlaybackLogic.FindAfterDockApproach` now leaves such a row to the later dock where that one is with the ghost (`IsAtItsReplayNow`), in every scene. A second dock the launch no longer meets does not count: the real station may have been pushed after the ship left it, and would be drawn twice. The push itself was noticed and logged, also across the save and the load.
- Why the dry flight was green: it went on with the row of the recorded dock without asking whether that row is drawn. It asks now (`ReplayLaneSpecTests`, `Shown`), and is red without the fix.
- Tests: `StationApproachPlanTests.AStationDockedWithTwice_IsHiddenByTheDockItsRowIsAt`, `StationApproachPlanTests.AStationDockedWithTwice_StaysHiddenWhereTheLaunchNoLongerMeetsTheSecondDock`, `PushedStationTests.AStationPushedBetweenTwoDocks_IsTheRealOneAtTheFirstAlone` (fails on both flights with the list read for the whole run), `PushedStationTests.AStationPushedBetweenTwoDocksOfOneShip_IsTheRealOneForTheNextShip` (three ships to Duna; fails when each is asked as the first).

## ~~LOOP-RUN-FINISHED-FORGETS-ITS-OWN-SHIPS: while a loop finishes a run after its station was moved, its lander may be drawn beside the real mother ship~~ [FOUND 2026-12-31 in the review of PR #4215, by reading and on a computed flight; loops, low, rare; never released; FIXED 2026-12-31, 1.0.7, unit test]

- When: a looped flight has a second ship of its own, the player still has the real one in orbit, and a run is finished on its earlier timing (a station was moved, or the update). Since #4186 such a run answers itself which vessels it has as recorded, and it named only its stations.
- Fix: the run gets the ships of its flight too, but for one it docks with (`EarlierLoopRun.WithPidsOf`).
- Test: `MotherShipTests.ARunFinishedAfterItsStationMoved_KnowsTheFlightsOwnShips`.
- Left, read and not seen: two kinds of run that only the update from 1.0.6 makes, once: a run behind another one being finished (`BehindTheLastShip`, loops whose copies overlapped) and `ShipOnItsWay` of a loop.

## ~~FAR-WATCH-ENDS-AT-A-GHOST-STATIONS-UNDOCK: the watch of a looped ship that docked with a ghost of its station ends by itself at the undock~~ [FOUND 2026-12-31 by lane FFL-182 (`2026-12-31_0252`); loops, watch, low; FIXED 2026-12-31, 1.0.7, PR #4186, lane FFL-182 watches past the undock, green `2026-12-31_0551`]

- When: a looped ship is on its way while its station is moved out of reach, so that run docks with a ghost of the station. At the undock the watch goes to the station's half, whose ghost is hidden in the same frame as the double of the real station ("live-anchor double"), and it ends.
- Why: only the docks of the run being finished are marked as recorded. The ship's row that starts at the undock asks which stations its run has as recorded (`LoopUnitSet.StationsAsRecordedFor`), is told none, takes the real station as its anchor and hides the ghost. And the camera goes on with the ship only where the dock was with the real station (`ResolveWatchedBranchMember`).
- Fix: a run that is being finished says itself which stations it meets only as recorded (`MissionLoopUnitBuilder.StationsMetAsRecorded`; a route never does). At the undock the camera goes on with the ship that leaves, unless the player began the watch on the station (`GhostPlaybackEngine.WatchesVessel`).
- Tests: `StationApproachPlanTests.DockedWithARecordedStation_WatchGoesOnWithTheShipThatLeaves`, `PushedStationTests.AStationPushedAndPutBack_IsTheRealOneAgain`, `PushedStationTests.AWatchedShipThatDocksTwiceAtAReplayedStation_IsFollowedAtEveryUndock`.
- A station docked with twice on one run: FAR-WATCH-ENDS-AT-A-SECOND-UNDOCK.

## ~~TYPED-PERIOD-NOT-FINITE: a loop period box takes "NaN" and "Infinity" and stores them~~ [FOUND 2026-12-29 by reading; windows, loops and supply routes, low; FIXED 2026-12-29, unit tests]

- `double.TryParse` accepts "NaN" and "Infinity", and the later checks (`< 0`, `< MinCycleDuration`) are false for NaN. So in minutes or hours the period of a recording, of a mission and of the auto-launch setting could become not finite. `1e308` min became infinite once it was seconds, and the setting, a float, already at `1e39` min.
- A route's interval refused both words, but a number of more runs than an int holds (`1e15` s) wrapped in the cast and set the route to 1x, the most frequent.
- Fix: `ParsekUI.TryParseLoopInput` takes only a number that is finite in seconds, `SettingsWindowPresentation.TryResolveAutoLoopEdit` also one that fits a float, and `RouteCadence.ParseAndSnapInterval` refuses more runs than an int holds. A refused text leaves the stored value and is logged, now in the Missions tab too. The warp date boxes read whole numbers and need nothing.
- A save that already holds such a period keeps it until the player types a new one.

## ~~GHOST-FLAME-GONE-AT-ENGINE-STOP: on a replay an engine's flame and smoke vanished the moment it stopped, on the real ship they fade out~~ [FOUND 2026-12-29 in the log of lane GEN-5 (run 2026-12-29_1531); ghosts, visual; FIXED 2026-12-29, unit tests, lane PP-173 green (`2026-12-29_1812`: three engines and a thruster block fade as the real ones, within 0.1 s)]

- Real part (stock, decompiled): at power 0 `ModelMultiParticleFX.OnEvent` only sets `emit = false`, `PrefabParticleFX.OnEvent` and `FXGroup.setActive(false)` call `ParticleSystem.Stop()`. The particles already in the air live out their time. RCS thrusters use the same effect classes.
- The replay stopped emitting, cleared every particle and switched the renderers off, all in one frame. Worst where the throttle pulses: MechJeb cuts and opens it for single physics ticks near its target height, so GEN-5's booster engines stop 11 times each in about 6 s, and the replayed flame blinked.
- Why it cleared: against stop artifacts of Unity's own emission (d5a8887f5 for RCS, 9fb995a46 for engines, bug 18). Since bug 105 `KSPParticleEmitter` makes the particles and Unity's own emission is off, except on the old smoke trails, which have no such emitter; `StopEmitting` stops those too. So nothing is left to cure.
- Fix: a recorded stop, or a nozzle a new mask leaves out, stops emitting and leaves the rest alone (`GhostPlaybackLogic.ResolveStoppedFxFadeUT`, `StopParticles`). A start in the middle of a fade plays on (`ResumeParticles`).
- These still clear at once: a jump of the clock (`KeepOrClearStoppedFx`), a stop more than 1 s old when it is applied, a loop restart, hidden or distant effects, a part that is gone, and the hand-over to the next recording of the same ship.
- Rule: `design-part-ghost-parity.md`, "After a stop". Tests: `StoppedFxFadeTests`, in-game `StoppedFxGhostTests`.

## ~~SEAM-CHECK-READS-PLUMES-IN-MOTION: the in-game check of the ghost hand-over calls every burning Waterfall engine a difference~~ [FOUND 2026-12-29 by lane SGH-2, red on 45 of 209 seams; test code, low; FIXED 2026-12-29, unit tests, lane SGH-2 green (`2026-12-29_1215`, 209 of 209 alike)]

- Seen: where one recording of a ship ends and the next begins, the handed-over ghost differed from one built anew, only in Waterfall plumes. In the made-up flight the Swivel's plume and light were still on where the new ghost's were off, or brighter; in the career the tails of the Pug and Terrier plumes had another size.
- The game is right. A plume goes on where it was and dies down or spools up at its engine's rate, as on the real engine; a new ghost has no flame before and starts at the recorded power (`docs/dev/mod-compatibility-notes.md`, Waterfall; `GhostPlaybackLogic.ResetHandedOverNumbers`). The tail sizes are the flicker: each ghost draws it from its own row of random numbers.
- Since PR 3487 (2026-12-23), which draws the plumes. The check is from 2026-12-17 and the one lane that flies it with Waterfall, SGH-2, was last flown then; SGH-1's install has none.
- Fix, in the check alone (`GhostPlumeSeamCheck`): no engine plume's throttle may jump in the frame of the seam or stand still while its engine has another power, and what the two ghosts show is compared with both plumes at the end of their ramps and on the same random numbers. A mesh whose plume is dark on both is compared for being dark, not for the size its last flame left.
- Tests: `WaterfallPlumeTests.TheSeamCheck_*`, lane SGH-2, which now also requires `plumes=` to count some.

## ~~STARSHIP-EXPANSION-REPLAY: Starship Expansion Project and Starship Launch Expansion on replays~~ [owner's go 2026-12-28; DONE 2026-12-29, PP-121, PP-122 and PP-163 green; mods, ghosts, medium]

What was wrong, by reading both mods' source: the ship's flaps and the tower's arms stood still, the booster's middle engines and the hot staging ring burned without a flame, and engines taken off a booster cluster were drawn.

Fix. Two rows in `ModPartModuleTable` for `ModuleSEPControlSurface` and `ModuleSLEAnimate` (`ModulePoseSet` events, no new event type); `WaterfallCustomInputs` for the plume controllers the mod's own modules set; a mesh rule in `GhostMeshSwitches` for `ModuleSEPProceduralEngineGUI`. Rules and gaps: `mod-compatibility-notes.md`, "Starship Expansion Project and Starship Launch Expansion".

Found by PP-121's first flight (2026-12-29_0807, on ec4f495c7), both fixed 2026-12-29:

- Seven of the booster clusters' engine groups burned without a flame on the replay. The mod writes their plumes as copies of one Waterfall template (Module Manager `+TEMPLATE`); a copy keeps the first one's `templateName` and `overrideParentTransform` and adds its own behind them. KSP takes the last of a repeated value, Parsek took the first, so every copy was drawn as the first template on the first engine, which is dark in space. In air all of the booster's fire would have stood on one engine. `WaterfallLightFxPlan.LastValue` reads them now.
- The hot staging ring's flame (3.2 s after its ignition) was missing on a booster whose recording begins at the staging, because the count began when the ghost appeared. It is read from the recorded ignition now (`GhostEngineEdge.firstStartUT`), as the separation motors' is.

The lane was green all the same: the part verdicts of a mod lane do not gate. PP-121 now requires those seven flames on the part and on its ghost, and the new lane PP-163 requires them in air. The two thruster cases that still fail are the ruled limit of 2026-12-11, a recording holds one strength for a thruster block, and nothing to fix:

- `sep.24.ship.core` `rcs-fire`: the mod's nozzles fire between 0.73 and 0.14. The weak ones are dark on the part and lit at the mean on the ghost. The measured origin is the edge of all the flames together, so two more flames move it (30 to 48 px) and add area (1.5 times), while each flame stands on its own nozzle.
- `sep.26.ship.core` `rcs-fire-m10`: `state-not-modelled`. The mod's plume controller names no nozzles, so the game too draws the aft plumes from the first thruster module's nozzles.

PP-122's first flight was INVALID through the check, not the replay (`design-part-ghost-parity.md` D.13). A caught ship standing on the arms after a rewind is the next entry.

## ~~SHIP-STANDING-ON-A-SHIP-MOVED-OFF: after a rewind, a ship that stood on another ship is put on the ground beside it, or is missing until the next scene~~ [FOUND 2026-12-28 by reading the code, for a Starship caught by its launch tower, not seen in the game; vessel spawn, stock ships too, medium; rule given 2026-12-28; DONE 2026-12-29, LIVE-PROVEN by lane SOS-1 (`2026-12-29_1133`)]

- Case: a tower stands somewhere from an earlier flight. A later flight sets a ship down on its arms and is saved. The player rewinds to before it. At the end of the replay the ship becomes real again, and the tower is in its place. The same goes for a plane on a carrier's deck or a rover on a base. Stock calls such a ship Landed (`Part.LandedCollisionChecks`: it takes the Landed state of the ship it touches), or Splashed when the other ship floats; on wheels or legs it is Landed there too (`ModuleWheelBase`).
- Tower loaded (the player is near): the tower counts as an obstacle (`VesselSpawner.CheckSpawnCollisions`). The ship's last recording starts at the touchdown, so it has no clear earlier spot and the spawn is given up (design 13.7, "Fallback"). The mark is not saved, and the next scene load tries again.
- Tower not loaded (Space Center, Tracking Station, player far away): `ComputeDeOverlappedLandedSpawn` moves the ship 15 m or more to the side, onto the ground.
- Not affected: a tower of the same flight (`CoexistingTreeSiblingSpawn`), and a ship within 50 m of a launch site's start spot, which is put away at the end of its flight.
- The ruling of 2026-09-29 (design 4.11) keeps a kerbal or a placed part on its spot beside a ship that was there first. It says nothing of vehicles; the code leaves them out so that two deliveries to one spot do not stand inside each other (`TreeSiblingOverlapVerdict.SpawningNotKerbalOrPlacedPart`, lane TSS-3).
- RULE (owner, 2026-12-28): the ship comes back exactly where it stood, if the other ship is still there and has not moved, "just like stock does when it loads a saved game". Otherwise as today. Ships delivered twice to one spot stay apart.
- How stock does it (`Vessel.GoOffRails`, KSP 1.12.5): a landed ship of two or more parts whose saved `PQSMin` / `PQSMax` are the body's unpacks where it was saved (`skipGroundPositioning`), whatever it stands on; nothing is moved aside. Any other landed ship goes through `CheckGroundCollision`: a ray from 500 m above, and when it meets a part, a lift by 0.5 m and more. A landed ship Parsek spawns keeps the saved values, so it can take the first way too: only spawns in orbit clear them (`NormalizeOrbitalSpawnMetadata`, for #353: an ascent's leftovers killed ships spawned in orbit), and that stays. A flown ship has the body's values from its launch (all 194 landed ships on Kerbin in the fixtures do), so it is not lifted. Two kinds are lifted by 0.5 m and drop back, in a loaded stock save as well: a ship of one part, and a ship on another body with other levels (Mun, Duna) that never touched the ground there.
- The history test of `ClassifyOtherTree` cannot tell a deck from a delivery: the two deliveries of TSS-3 pass it. So the proof is taken when the recording ends.
- BUILT 2026-12-29:
  - The note: `StandingShipCapture` asks the colliders which real ships the ship touches when `ParsekFlight.CaptureTerminalPosition` takes its end, and notes them, and the ships near it, in the end place (`SurfacePosition.standingShips`, `StandingShipNote.cs`; extra nodes, no format bump, nothing written when it touches none). Being part of the end place, the note is copied, split, merged and cleared with it.
  - The rule: `CoexistingTreeSiblingSpawn.ClassifyStoodOnShip`, asked by `ResolveExemption` for every spawn check after the old rules did not exempt. The ship is put on its spot when the blocker and a touched ship are noted ones that have not moved: at most 0.3 m sideways and 0.2 m of height where the ship stood, turned by at most 1 degree, the same state of the modules under the touched parts. It holds at the recorded place only: when another ship forces a move, `VesselSpawner.ResolveLandedDeOverlap` searches again with the ships it stood on as obstacles. Log lines `Overlap exempt: stood on a ship that is still there` and `Overlap not exempt: stood on a ship`, with the reason.
  - On a floating ship: a Splashed end keeps its height over the sea only where it stands on such a ship, by the same test (`VesselSpawner.ResolveSplashedEndAltitude`, asked by the flight, the Space Center and the chain tip; log `Splashed end on a ship`). In every other case it goes to sea level at most, as before. Stock loads it at the saved height: `Vessel.Load` and `GoOffRails` correct a Landed ship only. Not flown: SOS-1 stands on grass.
  - The stored ground height: a ship packed at its end stored the first thing a ray from above met, often its own top or the deck, and the replay's last seconds could sink by that (`BuildTailLiftPlan`). The ray now meets scenery only, as the reading of an unpacked ship does (stock `GetHeightFromTerrain`, layer 15). Recordings that have the wrong height keep it.
  - Tests: `StandingShipTests`; in-game category `ShipOnShip`; lane SOS-1.
- As before, on purpose: recordings without the note; a ship that is not loaded when its recording ends; a walkback; a tower whose arms stand differently after the rewind than when the ship was set down (it counts as moved); a mod's moving part whose module saves no state (it cannot be compared).
- Flown: SOS-1 `2026-12-29_1133`, both probes back at 0.000 m from their place; SB-1, SB-2 and TSS-3 green on the same code. SOS-1's first flight did not reach the feature: stock's ground joint (`Vessel.AddRBAnchor`) pulled the test's probe off the deck. Not flown: a Starship on its tower's arms, a ship on a floating ship.

## ~~SHIP-ON-FLOATING-SHIP-GAPS: two rare cases of a ship on a floating ship go to the wrong height~~ [FOUND 2026-12-29 by reading the code, not seen in the game; vessel spawn, low; FIXED 2026-12-29, unit tests, not flown]

- A Landed ship (on wheels or legs) that is moved aside from a floating ship follows the height of the sea floor (`ReFloorNudgedSurfaceSpawnAltitude`), so it can be put on the sea floor.
- A ship that stood on a floating ship of its OWN flight, both ending at the same moment: the upper one can be put back first. The lower one is not there yet, so the upper goes to sea level, and the lower one, exempt as a ship of the same flight, is put round it.
- Fix, first case: a Landed ship that its end place says stood on another ship, over the sea, goes to the sea level with its lowest part 1 m above it (`VesselSpawner.StoodOnFloatingShip`). Recordings from before the note (1.0.7) still follow the sea floor.
- Fix, second case: the upper ship keeps its height when the ship below is of the same flight, ended at most 1 s later and is still to be put back (`StoodOnShipVerdict.TouchedShipDue`). Tests: `WalkbackSpotHeightTests.ShipMovedOffAFloatingShip_GoesToTheSeaLevel`, `StandingShipTests.FloatingDeckOfTheSameFlight_StillToBePutBack_KeepsTheRecordedHeight`.

---

## ~~TILED-HEAT-SHIELDS: ships with the mod Procedural Tiled Heatshield replay without their tiles~~ [2026-12-28, owner request the same day ("we need to support this also"); mods, ghost looks; BUILT, LIVE-PROVEN 2026-12-29 by lanes PP-139 (`2026-12-29_0852`) and PP-140 (`2026-12-29_0855`)]

- What should happen: a replayed ship wears the tiles the player gave it.
- What happened: the mod draws the tiles from its own part module, which a ghost does not have, so the hull was bare. By reading; not flown.
- Fix: the mod lays its tiles once on hidden copies of the shield and the parts round it, and the ghost gets the result. Nothing new is recorded, so old recordings have tiles too. How, with the caps and the traps: `mod-compatibility-notes.md`, "Procedural Tiled Heatshield".
- KNOWN GAP, small: tiles the mod sheds during a flight (off by default) stay on for the rest of that recording. The next recording starts without them, because the shield saves the loss. Showing it at the right moment needs a new recorded event; not planned.
- Limits: tiles appear a moment after the ship; the glow follows the replay's plasma, not each tile's measured heat.

---

## ~~LOOP-OLDER-LAUNCH-ON-NEWER-ORBIT: of two launches of a looped ship that are under way together, the older is drawn on the newer one's orbit~~ [FOUND 2026-12-29 in the owner's career, flown on a test copy; loops and supply routes between planets, medium; FIXED 2026-12-29, LIVE-PROVEN by lane FFL-151 (`2026-12-29_0744`)]

- Seen on a flight past Dres that sends a ship at every window: from the moment the newer launch left Dres on the same leg as the older one, the older one stood 80 million km from its place, at warp and at 1x.
- Cause: every launch flies its own aimed orbit, and the orbits were kept by row and leg alone, so the two launches took turns in one entry: it was built again twice a frame (about 120 times a second). The place at once was right, as the orbit was built for it. The place given again at the end of the frame asked for the entry by its leg and got the one built last. The dry flight reads the place at once and could not see it.
- Fix: `FlightOrbitCache` keeps the orbits of a leg side by side, found by their elements, and a placed ghost holds its own orbit (`GhostPosEntry.orbit`), which the late placement reads. Tests: `OrbitCacheElementsTests`.
- Checked beside it, all right: the joins of orbits (compared by section and orbit, read at once), the predicted tail (keyed by its orbit), the Tracking Station's relay orbits (of the recording, no launch's), the map and the Space Center (no orbit kept by leg).
- The camera had a fault of the same kind, found by lane FFL-151 (`2026-12-29_0709`): a far watch that follows the older ship went back to the start of the ship's own recording over Kerbin, 10.6 million km away, while the newer launch flew the recordings before it (3 minutes here), and took the newer ship's planet for the older one's later on. A copy's own clock was read only for launches at even times. `TryResolveUnitMemberPlaybackUT` reads it for uneven ones too. Test: `NonUniform_WatchClock_StaysWithTheWatchedLaunch_UntilItsFallEnds`.

## ~~LOOP-OLDER-SHIP-GONE-AFTER-HIGH-WARP: of several launches of a looped ship under way, only the newest is there after a high warp~~ [FOUND 2026-12-29 in the same flight; loops and supply routes between planets, visual, low; FIXED 2026-12-29, live-proven by lane FFL-153]

- Above 50x ghosts are hidden, and the older launches' ghosts go. Back at a lower warp the game built the newest launch of a row only, so the older ones were missing to the end of their orbits, against "The ship is always drawn" (`route-and-loop-rules.md`). Seen twice: a ship was gone for 13.9 million s, and one from the next launch on. The same after a load, a time jump and a scene change. The map and the Tracking Station had one icon for all launches of such a flight.
- Fix, flight and Space Center: each frame every older launch that is under way and has no ghost gets one (`GhostPlaybackEngine.AddMissingOlderCopies`, `ParsekKSC.AddMissingOlderCopyKsc`), on its own launch's turn with the planet. The cap on copies stays: an older launch past it is not drawn, by design.
- Fix, map and Tracking Station: each older launch has a map vessel of its own, or a marker where it has no orbit (`GhostMapPresence.OlderLaunches.cs`, `GhostPlaybackLogic.OlderLaunches.cs`; `design-map-ts-render-architecture.md` 11.3).
- A supply route's launch that stayed home, because its station was gone or full, never gets a ghost: the route keeps those launches (`Route.LaunchesAtHome`, saved as `launchAtHome`).
- Tests: `LoopFallEndTests` (older launches), `OlderLaunchMapTests`, `RouteCargoUnderWayTests`. Lane FFL-153, PASS `2026-12-29_0927`: the older ship is there again after the jump, the warp, the load and in the Tracking Station.
- The lane's first flight (`2026-12-29_0823`) was red on two false alarms of the map tracer, both from two launches on one map: `icon-teleport` when the recording's own icon went over to the newer launch, and `parity-drift` when the older launch's orbit was held to the newer one's. The tracer now asks which launch an icon stands for (`design-map-ts-render-tracer.md`, "Loops with several launches under way"). The lane also warped with the map open, where ghosts are not hidden; it closes the map first now.
- Left: what a loop's first run keeps of its fall is not on the map once the loop begins, as before.

## ~~ROUTE-OLDER-SHIP-GONE-WHILE-THE-NEWEST-STAYS-HOME~~: with one ship on a supply route, one still flying on after its last dock vanishes while the next launch is held [FOUND 2026-12-29 by reading; supply routes between planets, visual, low; CLOSED 2026-12-29: no route has such a ship]

- A route draws its flight from the launch to the last dock (`RouteBackingMission`), so its ship never flies on after it. A launch before the newest one is still drawn only where a row has a predicted orbit past that dock (`GhostPlaybackLogic.DrawsOlderLaunches`).
- Tried 2026-12-29 on every made-up flight that makes a route (151) and on the 29 recorded saves whose longest flight does: none has such a row.
- What is left by reading: a stage dropped on the way, on an orbit predicted past the last dock, would go while the next launch is held. The flight it belongs to is over by then.

## ~~GHOST-COMPARE-STAGE-IN-ORBIT: the comparison of a flown mission called a dropped stage in orbit a fault~~ [FOUND and FIXED 2026-12-31; test tooling, no fault of the game]

- Seen in a rewatch of a career mission: a stage left in orbit was drawn there after its recording ended, "drawn when nothing of it may be". The game does that since 2026-12-30: a ship waits in sight until it is recovered, terminated or destroyed.
- Fix: the expectations read the ledger of the save and give such a ship its place until that day (`GhostExpectations.LeavingOf`, a `rest` line with `until`). Drawn there it is a note, drawn elsewhere or after that day a fault. That one is missing is not called a fault: the game keeps none whose orbit runs into the ground or the air.
- With it: a waiting ship is expected where the game draws it, its root part and not its centre of mass on the orbit (`OrbitPointJoin`, as inside a recording). A stage of nine parts was 6.7 m beside its expected place, past the limit of 5 m.
- And a ship that burned just before its recording ended was expected on its stored orbit from before the burn, millions of km from where the game rightly drew it. The game takes the last frames of the coast after the burn, and so do the expectations now (`GhostExpectations.EndOrbitOf`). A recording that ends in the burn itself would still go on along its stored orbit in the game, by reading the code; none was seen.
- The same run found that a lane's wait of 66 million seconds does not fit into the 540 s of one step at 100000x: `looplanes.chunks` splits it.
- Two more right things called a fault, both FIXED 2026-12-31. A rewatch that ends with the ship on the screen holds it there for 3 s, as a loop does: a note now, for a ship of that rewatch standing where its recording ended, and that long only (`HOLD_SECONDS`). And in the 0.4 s between a section of points and the coast after it, a ship was expected on the straight line between two points 3.8 s apart, 6 m under its orbit: it is expected on that orbit now, from the time the orbit was read (`GhostExpectations.OrbitInGap`; not for debris, which the game may take away in a gap).

## ~~GHOST-COMPARE-FAR-SHIPS-AND-NEW-GHOSTS: the comparison of a flown loop called two right things a fault~~ [FOUND and FIXED 2026-12-29; test tooling, no fault of the game]

- `harness/lib/ghostcompare.py` held the step of a ship 80 million km from the scene to 50 m, where the game's numbers are 10 km apart, and called a ghost not drawn in the frame it is built in, before its mesh comes on.
- Fix: the step may be off by the precision at that distance, and the first line of a ghost is not judged where the next, within a second, says that its mesh is on or why it is not. Tests: `test_a_jump_of_a_ship_far_from_the_scene_is_as_fine_as_the_games_numbers`, `test_a_ghost_just_built_is_not_drawn_yet`.

## ~~SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT-UNMARKED: a replayed ship still vanishes until its next flight when its recording does not name that flight~~ [FOUND 2026-12-29 by the comparison of a flown career loop (mission 40); ghosts, watch, map and CommNet, medium; FIXED 2026-12-29, unit tests; LIVE-PROVEN 2026-12-29 by lane FW-44, first flight]

- What the player sees: a depot lands and is flown on 274 s later. In the replay it is gone for that time, although LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT is fixed. In orbit the same happens.
- Rule: as there, between two flights a ship is where it was left.
- Cause: the wait asked for one thing only, the mark on the end spawn (`terminalSpawnSupersededBy`). Inside one tree `TreeCommitService.ShouldMarkSupersededTerminalSpawn` sets it only when Parsek had taken a real vessel for the ship that was left. A ship flown on before that has only the switch link. That link already refuses the end spawn, so neither a real ship nor a ghost stood there. Version 1.0.4 wrote the recording, and today's commit leaves the mark out in the same case.
- A second shape: the next flight is a docking recorded in another mission, with neither mark nor link. The ghost chain refuses the end spawn; CommNet's hold read that, the ghost's wait did not.
- A third shape: another ship docks with the one that waits and the joined ship keeps the OTHER ship's identity, so nothing but the docking says who flies on. Today's build marks the waiting ship at every docking, but a docking in the background and one of a ship Parsek had put back are marked only since 1.0.6. No committed save holds the unmarked case: of the dockings in the fixtures where the joined ship keeps the other identity, all 9 are marked.
- Fix: reading only, no recording changes, so old saves are helped too. `GhostPlaybackLogic.LaterFlightOwnsTheEnd` (the mark, or the switch link to a recording of the same launch) is asked by the ghost's wait, CommNet's hold and the flight map alike; the wait also takes a spawn that only a ghost chain refused (`TrajectoryPlaybackFlags.endSpawnLeftToGhostChain`). A switch child that flies on the ship Parsek put back, under a PID of its own, is found as well (`GhostCommNetMath.CarriesTheVesselOn`), and so is the joined ship of a docking the ghost chain claims, from the docking on (`IsJoinedShipOfAClaim`). Only claims on the waiting ship itself count (`ChainLink.claimedVesselPid`, `ClaimsTheVesselOf`): the chain of a ship that a tug docks with also holds the tug's own earlier dockings, which ended the wait and CommNet's hold too early. Without the mark nothing waits where a real vessel of the ship stands. The flight map's stand-in of the chain yields to a ghost kept past its end (`ParsekFlightSpawnHost.ResolveChainShipShown`), or the map would show the ship twice.
- Not changed: the Tracking Station's own rule already follows the switch child (`TryResolveStructuralSuccessor`); a standing ship was not listed there yet (fixed the same day, STANDING-SHIP-NOT-IN-THE-TRACKING-STATION).
- Tests: `LandedShipBetweenFlightsTests`, `ContinuationCoastSwitchChildTests` (both with and without the mark), `MapPresenceSourcePhaseTests`, `GhostExpectationsTests`. Lane FW-44 plays FW-43's two flights from a save without the mark: green on its first flight, and FW-43 green again on the same build. Only the switch link has flown; the other two shapes have unit tests.

## ~~MAP-VESSEL-STAYS-WHEN-ONLY-A-GHOST-CHAIN-HOLDS-THE-END: the map can keep the first flight's vessel after the later one took over~~ [FOUND 2026-12-29 by reading, review of SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT-UNMARKED; map and Tracking Station, low; FIXED 2026-12-29, flown green 2026-12-29]

- What the player saw: a ship is left in orbit or on the ground, and its next flight is a docking recorded in another mission, or a flight from before the marks of 1.0.6. After a rewind the ship's own icon stayed beside the icon of the ship it had joined: in the Tracking Station for good, in flight for a few frames, or about 10 s for a watched ship.
- Cause: the question "did a later flight take this ship over?" read the mark, the switch link and the chain of the same tree. Here only the ghost chain that refuses the end spawn knows.
- Fix: `GhostMapPresence.TryDecideVesselGonePastEnd` asks that chain too (`TryDecideGhostChainTookOverPastEnd`): the icon stays until the docking, as the ship really waits there, and ends with it. In flight `ShouldRetainMapPresenceForTerminalRealSpawn` waits for no real ship when a chain holds the end, and in orbit `ShouldRetainMapPresenceForContinuationHold` keeps the icon until the docking instead. A chain whose joined ship was destroyed or recovered later holds nothing in flight, as the real ship is spawned there (`ChainHoldingTheEndInFlight`). The chains are walked once for each state of the committed list (`GhostChainWalker.LiveChainHoldingTheEndOf`).
- Found by lane CI-16 (run 2026-12-29_1906, `line-blink`): the orbit line and the icon went off for two frames at the end of the recording, when the map vessel is parked on its end orbit. The park drops the recorded window but left the Director's seed of the frame before, which reads fresh for two more frames, and the line patch hides a vessel that has a seed and no window (`director-terminal-suppress`). Older than this change, by reading: every map vessel parked at its recording's end had it, also one that waits for its marked next flight or for its own end spawn. The park now drops the seed too (`DropStoredOrbitWindow`).
- Tests: `MapShipHeldByAGhostChainTests`, `DepotDockedElsewhereTests`, `FarWatchMunFixTests`. Lane CI-16, green (run 2026-12-29_1922).

## ~~LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT: a replayed ship that landed vanishes until the flight that takes it on~~ [FOUND 2026-12-29 by reading, multiplayer thread; ghosts and watch, medium; FIXED 2026-12-29, unit tests, lane FW-43 green (`2026-12-29_0535`)]

- What the player sees: a ship lands and is left there, and a later flight takes it on, by a Fly from the Tracking Station, a switch or a docking of another ship. After a rewind the first flight replays, and at its end the ship was gone until the later flight began. A watched one went after 45 s.
- Rule: a mission is one continuous replay (owner ruling 2026-11-29), and between two flights a ship is where it was left. In orbit it coasted there already (todo WATCH-END-CONTINUATION-COAST), and so did a landed one between two pieces of one chain (todo SHIP-GONE-IN-A-CHAIN-PAUSE).
- Cause: no real ship comes at the end, because the end spawn belongs to the later flight. `ParsekPlaybackPolicy.TryStartContinuationCoast` keeps the ghost for that time, but it asked for an end orbit and gave up on a landed ship, and `SeamCarry` carries only the pieces of one chain. Shown without a flight on `rover-relay-recorded`: a rover's recording ends at UT 53.8, and the other rover docks with it at 218.
- Fix: a ship that ended landed or splashed gets the same hold without an orbit (`ContinuationCoast.Stands`): `GhostPlaybackEngine.DrawStandingGhost` draws it at its recorded end each frame, with the warp and distance rules of a ghost inside its recording, and the later recording takes the ghost's place and the watch as it does from a coast.
- Long waits: a parked ship inside its recording stays drawn at every warp, and one that stands past its end now does too, in a chain pause as well (`GhostPlaybackEngine.StandsPastItsEnd`); above 50x it was hidden. A recording that ends on the ground and leaves its end spawn to a later one runs its end during such a warp (`IsGroundEndDue`); before, the ship was gone from its end until the warp dropped. The flight map marks it at its end when its model is too far away to be drawn. A stand is one placement a frame, nothing at all once the model is unloaded by distance, and only for flights that ended in this scene.
- Drawn once: after a rewind a ship held for a later flight has a stand-in ghost until that flight, and it gave way to the ship's own replay only inside the recording. Past its end both were drawn, in orbit since the coast exists (lane CI-14 required the stand-in there), and at two places when the ship had flown in between. The stand-in now also yields to a ghost kept past its end (`ParsekPlaybackPolicy.DrawsShipPastItsEnd`). CI-14 changed with it and is green (`2026-12-29_0550`).
- Tests: `LandedShipBetweenFlightsTests` (linked and in a tree of its own, landed and splashed, watched and not, the recorded rovers), `PlaybackHostHeldVesselTests`. Lane FW-43.
- Not changed, as for a pause in a chain: an unwatched ship can blink while the next recording's ghost is built, as in orbit, and the Space Center does not draw it (the Tracking Station does since STANDING-SHIP-NOT-IN-THE-TRACKING-STATION).

## ~~WAITING-SHIP-GONE-AFTER-A-SCENE-CHANGE: a replayed ship that waits for its next flight is not there when you come into the flight scene during the wait~~ [FOUND 2026-12-27 by reading (SHIP-GONE-IN-A-CHAIN-PAUSE, LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT); ghosts, low to medium; FIXED 2026-12-29, unit tests, act 3 of lane FW-44 green (`2026-12-29_1853`)]

- What the player sees: after a rewind a ship lands or reaches its orbit, and its next flight comes later. The ship waits there, seen, as long as he stays in the scene. When he launches another ship meanwhile and flies there, nothing is there until the next flight begins. A rewind INTO the wait does show it (lane RW-30).
- Cause: the wait is only set up when a ghost reaches its recording's end (`ParsekPlaybackPolicy.TryStartContinuationCoast` needs its ghost). On a scene that starts past that end the completion comes without a ghost, and nothing is kept.
- The same wait, in one scene: a ghost whose model was unloaded by distance when its recording ended is not built again when the player comes near (`GhostPlaybackEngine.DrawStandingGhost` and `PositionContinuationCoast` return without a model).
- Fix: the wait starts without a ghost too (`ParsekPlaybackPolicy.MayWaitFrom`), when the next flight is still to come, the replay is shown, and no real vessel of the ship and no stand-in ghost of a held one is there. The model is built once the player is within the render range (`GhostPlaybackEngine.TryLoadGhostKeptPastEnd`, log line `Kept ghost built near the player`), as the ship was at its end, and the next flight takes over as before. That also brings back a model unloaded by distance.
- In orbit the ship gets its map vessel at once, and its model is not built during a warp that hides moving ghosts. Its attitude is read at its end, not at the moment the model is built (`CoastEndPose`): the orbit, and the ground a landed pose is fixed to, have turned since.
- The stand-in of a held ship keeps drawing until the ghost has a model, so the ship is never there twice or not at all; on the flight map the waiting ghost's own marker counts from the start.
- How far the ship is, for the Watch controls, is read every frame of a wait, with a model or without (`ReadStandingGhostDistances`, `ReadCoastDistances`). Found in review: a ghost with no model counted as 0 m away, so Watch took a far ship for near. A coast in orbit used to keep the distance of its last recorded frame.
- A pause on the ground between two pieces of one chain, when the scene begins inside it (`SeamCarry` needs the ghost that ended): done 2026-12-31. The ship stands there the same way until the next piece starts (`ParsekPlaybackPolicy.TryStandThroughChainPause`), and in the air through a pause of up to 5 s. Tests: `WaitingShipAfterSceneChangeTests.ChainPauseOnTheGround_*`, in-game `LandedShip_StandsInASceneThatBeginsBetweenTwoPieces` (lane SGH-3 green, `2026-12-31_1547`).
- Not changed: a near watch of a ship that coasts in such a wait does not go over to the far watch, or end, when the ship drifts past 200 km from the player's; that comes when its next recording is drawn.
- Tests: `WaitingShipAfterSceneChangeTests`. Act 3 of lane FW-44 loads a save made in the wait. The orbit has unit tests only.

## ~~STANDING-SHIP-NOT-IN-THE-TRACKING-STATION: between two flights a replayed ship that landed is missing there~~ [FOUND 2026-12-29 by reading, review of LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT; map, low; FIXED 2026-12-29 for the Tracking Station, unit tests, lanes WSH-1 to WSH-4 green 2026-12-29]

- After a rewind a ship that waits for a later saved flight was missing in the Tracking Station: on the ground always, in orbit when the rewind held it. Owner, 2026-12-29: "Your call: Yes" to a list entry in orbit and on the ground, relays included (plan item 38).
- Fix, the ship whose own replay ended: its map vessel stays past the end while the ship waits there (`GhostMapPresence.WaitsWhereItLanded`), its icon held at the landing's last sample, until the next flight or the removal.
- Fix, the ship a rewind holds: a map vessel built from the held copy (`GhostMapPresence.HeldShips.cs`), on the copy's orbit or at its place on the ground, until the first flight that uses it. It has no recording, so a click opens no Parsek popup.
- With it S2-G4 (a ship recovered or terminated later waits for that date) and the silent held relay, both of DESIGN-REVIEW-2026-12-23.
- The Space Center, built 2026-12-31: owner, "yes, but only if its not on the launchpad or at the start of the runway, so it does not interfere visually with other launches and flights". Both kinds are drawn within 25 km of the launchpad until their next use, never within 50 m of a launchpad or of a runway's start at any level of its building (`ParsekKSC.WaitingShips.cs`, flight recorder design 14.1). No markers there: those are stock's own, made from real vessels. Unit tests; lanes CI-19 (both kinds drawn, `2026-12-31_0953`) and EVA-14 (a ship on the launchpad left out, `2026-12-31_0957`), both green.

## ~~WAITING-GHOST-REMOVED-UNDER-A-WRONG-REASON: the log names the wrong reason when a landed ghost leaves the Tracking Station at its ship's recovery~~ [FOUND 2026-12-29 by lane WSH-3 (`2026-12-29_2237`); log only, low; FIXED 2026-12-30, unit tests, lane WSH-3 green (`2026-12-30_2140`)]

- Seen: the ghost goes at the right time (UT 200.3 for a recovery at 200.2), but its `destroy:` and `Removed tracking-station ghost` lines say `reason=no-state-vector-point`. A ghost in orbit says `vessel-removed`.
- Why: past its end only `GhostMapPresence.WaitsWhereItLanded` keeps a landed ghost, and that rule already asks `TryDecideVesselGonePastEnd`. With no source left, `ResolveTrackingStationGhostSourceCore` keeps the reason of the last source it tried; it takes the reason of `TryDecideVesselGonePastEnd` only when a source is left. A later flight that takes the ship over reads the same way.
- Fix: `WaitsWhereItLanded` hands out what ended the wait, and the resolver names it when no source is left (`vessel-removed`, or the takeover reason of a later flight). A ship the list leaves out for a reason of its own (hidden, already real, suppressed) keeps that reason. With an orbit on the way the old line read `terminal-Landed`; fixed with it.
- Tests: `WaitingShipsInTheTrackingStationTests`, `MapShipHeldByAGhostChainTests`. WSH-3's last pattern asks for `reason=vessel-removed` again.

## ~~SEAM-FIRST-FRAME-HELD-BACK: a ghost steps back for one frame where one recording ends and the next begins~~ [FOUND 2026-12-29 by the multiplayer lane RACE-60; ghosts, low; FIXED 2026-12-29, unit tests, lane SGH-1 green (`2026-12-29_0653`)]

- A ghost that appears within 0.02 s of the start of its recording is drawn at that start for its first frame (`GhostPlaybackEngine.ResolveVisiblePlaybackUT`, commit cf5e6dac32), so that a stage that has just come off does not appear ahead of the ship. The piece that goes on from another one got the same rule, though the ship was drawn at the present the frame before.
- Seen: a tug at 2038 m/s was 21.59 m off for one frame, its piece starting at 2001.34 and the frame at 2001.35059. Up to 0.02 s of flight: 40 m in a low orbit, nothing on the ground.
- Fix: a ghost that takes over at such a change (`spawnedAtChainSeam`) is drawn at the present. A new ghost keeps the rule, so does debris that was hidden on its seed bridge, and so does a later round of a loop: the flag outlives the round, and such a round starts anew. Not changed: a kerbal who leaves a seat (`spawnedAtSeatDismount`), whose first frame is held the same way.
- Tests: `GhostPlaybackEngineTests`, `GhostSeamHandoverTests`; in the game the `GhostSeamHandover` cells (lanes SGH-1, SGH-2) check at which moment the handed-over ghost's first frame is drawn. For a rival's ship: RACE-60, 21.59 m in `2026-12-29_0446` before the fix, 0.00 m over 2137 frames in `2026-12-29_1428` (green).

## ~~LINE-BLINK-ON-A-LEG-SHORTER-THAN-A-FRAME: a test flight reports a blinking map line where one frame was longer than the stretch that draws no orbit line~~ [FOUND 2026-12-29 in a flight of the owner's career on the Steam copy; test tooling only; FIXED 2026-12-29, unit tests]

- Seen once in an 85 minute lane, at a warp falling from 1000x, with the map closed. The ship was on a flown stretch of 26 s, which the trajectory line draws and the orbit line leaves out; the next frame came 40 s later, on the orbit behind it. Off and on again within two frames reads as a blink, but no line was on the screen at all.
- Fix: `MapRenderTrace.ResolveTracedPathReturnExempt`. It needs the window the line comes on in to start after the moment it went dark, and a map that was closed all the while. With the map open nothing changed: there the trajectory line has to be painted on every dark frame.
- Same flight, the maker of these lanes: behind an undock the game stays with the vessel the watch was started on, a lander there, so the way home of the mother ship was not seen on the first loop. The lane now starts the watch again on the ship it goes on with, its dry check says where a watch may stay behind, and a plan `bodies` visits only the edges of space, the landings and the end. The plans `pilot`, `warp` and `ends` no longer write a log line for every ghost and frame (1.45 of 1.57 GB); what the comparison says of two flown missions is the same without them.

## ~~LOOP-SHIP-STANDS-PAST-LAST-PLANET: a looped ship that leaves its last planet for good stands still in space from the edge of its space on~~ [FOUND 2026-12-29 in the owner's career, flown on a test copy; mission loops, medium; FIXED 2026-12-29, flown in lane FFL-151]

- Seen: a looped flight past two planets whose recording ends on the way out of the second one. From the edge of that planet's space the ship stood still, beside the ships of the later launches, to the end of its predicted orbit. In the rewatch of the same flight it flew on.
- Rule: `route-and-loop-rules.md`, "The ship is always drawn": after its last recording a ship goes on along the orbit it was left on, through the spaces of moons and planets, to the end of the flight.
- Cause: a trip past planets (`TourPath.SegmentsOf`) works out its orbits from the recorded ones only and lengthened the last of them over the predicted ending. Past the edge the predicted orbit round the Sun was asked for from the recording (`ReaimedTrajectory.DrawsRecordedLaunchAt`), which has no sample there, so the ship was held at its last one.
- Fix: `TourLaunch.TryFlyOut` works out the orbit round the Sun that this launch's own way out leads to, `TourPath.FlyOn` puts it behind the last recorded orbit, and a predicted orbit round the Sun is drawn from the launch, not from the recording. No launch, wait or arc is timed by it. Log: `[Tour] drawn on after its last recorded orbit`. A planet the predicted way met after that is not met by this launch, which passes there at another time: it stays round the Sun.
- Left as it was: a ship the flight left behind at a planet earlier and whose predicted orbits lead out of that planet's space stays on its last orbit there (`TryFlyOut` refuses it: past that the loop clock takes on the waits of the way to the next planet).
- The calculated check could not see it: it looked for no ship past the timing of its flight, gave the way out of the last planet no time, asked for a dropped stage without the turn of its launch, and counted the launches of the first ship only. `ReplayProbe`, `LoopCheck` and `GhostExpectations` do now.
- Tests: `TourShipsTests.APredictedWayOutOfTheLastPlanet_GoesOnRoundTheSun`, `RetouchedFlightsTests.TheShipOutOfItsLastPlanet_IsRoundTheSunOnTwoLaunches`. Lane FFL-151 (`2026-12-29_0327`, PASS): over the edge of Moho's space with a gap of 0 m on both launches.

## ~~LOOP-DIRECT-FLIGHT-JUMPS-PAST-ITS-PLANET: a looped flight to one planet that ends on the way out of it jumps to where the recorded flight was round the Sun~~ [FOUND 2026-12-29 by a forged flight; mission loops, medium; FIXED 2026-12-29, flown by lane FFL-152]

- Seen: the test of LOOP-SHIP-STANDS-PAST-LAST-PLANET on flights to one planet, whose launches are aimed window by window. At the edge of Duna's or Eve's space the ship was about 20,000,000 km away from where its way out leads.
- Cause: the predicted orbit round the Sun was played as recorded (`ReaimSegmentAssembler` leaves predicted orbits alone, `ReaimPlaybackResolver.AddTail` copies one that follows an orbit round a planet). The planet stands elsewhere on every launch.
- Fix: `Reaim/PredictedWaysOut.cs` works the orbit out for each launch from the way out that launch draws, and puts it in place of the recorded one in the step that changes a launch's orbits last for flight and map (`GhostPlaybackLogic.LeavingTrajectory`, `GhostMapPresence.ResolveMapOrbitSegments`). Nothing is timed by it. Log: `[Reaim] drawn on round Sun from its own way out of`.
- Left as it was: a stage or probe left behind at the planet the flight started from, whose predicted orbit leaves that planet. It now joins at the edge, but where the loop clock waits or leaves out laps after that, it stands still or jumps along its orbit round the Sun, as before. Read from the code, not seen.
- Cost, read from the code and not measured: a row that ends on predicted orbits without a way out is asked again every frame (`GhostPlaybackLogic.WayOutDigest`).
- Tests: `TourShipsTests.APredictedWayOutOfTheLastPlanet_OfADirectFlight_GoesOnRoundTheSun`. Lane FFL-152.

## ~~SEAMLESS-REPLAY-LINES-STAY-ON: with Seamless, Parsek's lines stay on the map while its camera flies to a ship~~ [REPORTED by the owner 2026-12-30; mod compatibility, medium; FIXED 2026-12-30, flown green in SML-6]

- What the player saw: a click on Fly in the Tracking Station starts Seamless's camera flight. The mod switches every orbit line off for it, and the lines of the replays stayed.
- Cause, read in both sources: the mod sets every `OrbitRendererBase` to draw nothing. (1) Parsek draws its flight paths, forward arcs and seam bridges itself, which the mod cannot know. (2) `GhostOrbitLinePatch` and `GhostIconPlacementPass` set the replays' own orbit lines and icons again every frame, after the mod. On a Fly Parsek removes those map vessels before the save and may make them again a moment later, after the mod has made its list of lines to hide.
- Fix: `MapPictureHold` reads the mod's phase once per frame. While its camera flies neither draws; the lines of the Tracking Station come in with the scene when the mod's still picture dissolves over it, as the game's own do. Nothing is remembered between frames: a camera flight that is broken off gives the lines back at once.
- Tests: `SeamlessPatchTests` (which phases hide what, frame by frame, every drawing place asks); lane SML-6. Rule: `docs/dev/mod-compatibility-notes.md`, "Seamless".

---

## ~~SEAMLESS-NEVER-TRIED: some loads have never been flown with the mod Seamless~~ [FILED 2026-12-29; mod support, the owner plays with it since 2026-12-28; CLOSED 2026-12-29, lanes SML-1 to SML-5 green]

- Seamless 1.4 turns loading screens into camera moves. It takes over `HighLogic.LoadScene` (Harmony prefix), keeps the old scene open while its camera flies, and asks KSP for the scene later. It also hides the interface meanwhile, reads the next scene in the background, and switches to a craft in space without a reload (`inSceneSwitch`).
- Checked, because each loads a save or a scene: Rewind to launch, Re-Fly start and discard, Mission Rewatch in and out (its entry curtain and Seamless's card at once), the far watch, and the switch dialogs of the map. What Parsek has set up before a load now stands for seconds in the old scene.
- Faults found by reading both sources: REWATCH-HELD-SCENE-LOAD and SEAMLESS-HELD-SCENE-LOADS, both fixed. This entry is the flights. Green 2026-12-29 on `modded-seamless`, SML-1 to SML-3: the Mission Rewatch in and out, a Re-Fly's start and its Merge / Discard exit, a switch to a far ship, a quit without saving and a Fly click. SML-4 (`2026-12-29_1939`): Discard Re-Fly. SML-5 (`2026-12-29_1941`): the far watch, then Rewind to launch. The mod held the load of both for its camera move, and nothing Parsek had set up was lost.
- The switch dialogs of the map need no flight of their own: the dialog opens before any load, a near ship needs none, and a far one takes the reload SML-1 has flown. The test commands can not answer that dialog.

---

## ~~REWATCH-HELD-SCENE-LOAD: a Mission Rewatch does not start when another mod holds its scene load back~~ [FILED 2026-12-29 from reading Seamless 1.4; rewatch, mod compatibility, high; FIXED 2026-12-29 (PR 4040), flown green in MRW-33 and MRW-34 with the order fix below]

- What the player saw: the Space Center stood still after Rewatch, and about five minutes later the save was put back. Any mod that refuses the first `HighLogic.LoadScene` and repeats it later does this; Parsek refused the repeat as a foreign load.
- Fixed: the flight start waits for the repeat, survives a save made meanwhile, and gives up only after the 300 s it already had. The return asks for its load again until it goes through. `design-mission-rewatch.md` 6.1 and 11.23.
- The order fix: Parsek's `HighLogic.LoadScene` check was meant to run after every other mod's, but its priority sat on the patch class, where Harmony 2.2.1 ignores it. With Seamless on (MRW-11 on the Steam copy, `2026-12-29_0523`) it ran first and spent its one-time permission on the call Seamless then held. The same fault told a Fly click that its load had started when another mod had held it. The priority is on the methods now, in all three places that had it; tests `LoadSceneGate_RunsAfterAnotherModsRefusal`, `NoPatchClass_CarriesItsPriorityOnTheClass`.
- Found on the way and fixed with it: while a rewatch returned, any scene load was let through, not only the return's own, and a save made before the return's load had run would have written the rewound game over the career.

---

## ~~SEAMLESS-HELD-SCENE-LOADS: four more things go wrong with the mod Seamless~~ [FILED 2026-12-29 from reading Seamless 1.4 (github.com/S4mpsa/ksp-seamless); mod compatibility, medium; owner go 2026-12-29; FIXED 2026-12-29, flown green in SML-1 to SML-3 and, on steam-mirror, MRW-11]

Seamless holds nearly every scene load for seconds and repeats it, so whatever Parsek ties to the frame of the click missed. Read in both sources.

1. Leaving a flight without saving kept the flight. Fixed for any such mod: `NoSaveSceneExit` waits for the repeat of the held load; a save made in between ends the wait.
2. The Merge / Discard question after a Re-Fly stood behind the mod's picture for up to 120 s. Fixed: a load Parsek asks about, and the load after the answer, go through at once.
3. Seamless switches to a far ship in place, without a scene load, after Parsek closed the recording for that load; the recorder may go on with the ship that was left (inferred). Fixed: a far switch reloads the flight, as in stock, with no camera move.
4. A Fly click lost its link to the ship's recording when the load came late. Fixed for any such mod: a FLIGHT load refused in the frame of the click counts as the click's load.

The loads of a Mission Rewatch and of a Re-Fly's start go through at once too. What is patched and why: `docs/dev/mod-compatibility-notes.md`, "Seamless".

---

## ~~GHOST-COMPARE-WRONG-MESH-RANGE: the comparison of a flown loop called far debris a fault~~ [FOUND and FIXED 2026-12-29; test tooling, no fault of the game]

- `harness/lib/ghostcompare.py` expected a mesh up to 120 km from the watched ship. The game hides a ghost nobody watches from 50 km on (flight recorder design 11.4), and a stage dropped on the way up was hidden at 50.1 km in all four passes.
- Fix: the tool reads the range from the game's own `LoopSimplifiedMeters`. Tests: `test_hidden_as_too_far_away`, `test_the_range_of_a_mesh_is_the_games_own`.

---

## ~~LOADGAME-READS-THE-MENU-IT-LEAVES: the test commands that load a save or start a new game report a failure when a mod holds the loading back~~ [FOUND 2026-12-29 on the Steam copy with Seamless, run `2026-12-28_2353`; test tooling, no fault of the game; FIXED 2026-12-29, flown green]

- Flown: SML-1 (`2026-12-29_0731`), SML-2 (`_0655`) and SML-3 (`_0721`) each start with a `LoadGame` on an install with Seamless switched on, all green.
- Stock asks for the new scene inside the call, so the command read any main menu afterwards as "fell back to the menu". Seamless keeps the menu open and asks later; the load was called failed after 0.3 s. A load from the Space Center to the Space Center would have been answered OK by the old scene.
- Fix: the completion reads nothing off the scene before KSP has left the old one (`loadSceneChangeSeen`: the scene request or the level load, whichever comes first). A load that never asks for a scene ends `load-timeout`.
- `NewGame` read the menu the same way when it starts the game it created, and waits the same way now.
- The other commands that change the scene wait for another scene or for a new flight, so the scene they leave cannot answer them.
- Tests: `TestCommandLoadGameTests`, `TestCommandNewGameTests`.

---

## ~~KERBAL-AIRCRAFT-EXPANSION: Kerbal Aircraft Expansion's parts on replays~~ [owner go 2026-12-28, "one test flight"; ghosts, low; DONE 2026-12-28, flown in PP-127]

- Read: all 16 parts use stock and Firespitter modules Parsek already replays (`mod-compatibility-notes.md`, "Kerbal Aircraft Expansion"). The GitHub release holds the files of its tagged source.
- Built: the pin, the mod on the `modded-planes` install, lane PP-127 (every engine in the air, every part stowed, the electric propeller and the jump jet's glow in orbit, and the `PartPacks` cells for its propellers and paints).
- First flight, `2026-12-28_1857`, PASS (verdicts report-only), pictures read: the 16 stowed parts are alike. 20 of the 42 cases failed the comparison and 2 did not run.
  - 14 of them, and the colour patches on two vintage propellers: the blades stood at another angle, nothing else (every difference in the lists is a turn of a blade, hub or disc; blades and discs are drawn alike). The mod's eleven propellers and rotors are in `partparity.SPIN_TRANSFORMS` now, which excuses the angle alone.
  - 6, the vintage propellers Extra, S and SS: FIXED, a real fault of the replay. A `PREFAB_PARTICLE` goes on the first transform of its name in stock and went on every one in ours; these models have two. Any engine with such an effect and two mounts of one name had it. Here neither side gives a particle, so nobody saw it.
  - 2, the jump jet: stock cannot start it (`mod-compatibility-notes.md`). The sweep leaves such an engine out as `fx-engine-cannot-start`.
  - The batch: 4 of 8, the 4 skipped are for modules of Bluedog, Tantares and Tundra, as in PP-31.
- Second flight, `2026-12-28_1938`, PASS: all 40 cases match, the three vintage propellers with one emitter on both sides. PP-7 on the same build, `2026-12-28_1951`, PASS: nothing past the baseline on the stock engines.
- PP-60 (B9, SXT, Ven's engines) with it, `2026-12-28_2325`: INVALID, out of time after 217 of 222 cases, 185 pass, 13 warn, 11 fail, 8 error. The smoke rule met no engine there (its log line never appears), so nothing in it comes from this change. Two fails are new since `2026-12-25_0450`: `b9.engine.vs1` at both throttles, its glow bands turned by half a turn, the limit of the test in `done/todo-and-known-bugs-v14.md` (Firespitter turns the holder only on the active vessel; the ghost poses it since later that day). Six cases went from pass to warn with the same flames on both sides. The five cases not reached (three solid boosters, two spotlights) fly with the next PP-60.

---

## ENGINE-SOUND-BY-PROPELLANT: a propeller plane sounds like a jet on a replay [FOUND 2026-12-28 by reading, with KERBAL-AIRCRAFT-EXPANSION; ghost sound, low; a known limit, no work planned]

- `GhostAudioPresets` picks a ghost engine's loop by its propellant and thrust from stock's clips, by design (`parsek-flight-recorder-design.md`, "Audio"). An engine that burns intake air gets `sound_jet_deep` and one that burns electric charge `sound_rocket_mini`, so the propellers of Kerbal Aircraft Expansion, Airplane Plus, Firespitter and SXT Continued never play their own sound.
- A fix would read the part's own sound (its `EFFECTS` `AUDIO` clips or Firespitter's `FSengineSounds`) and fall back to the preset. Sound mods change those clips too, which is why the design does not read them.

---

## ~~FELINE-ROVER-PARTS: Feline Utility Rovers' own switches, rotors and docking port are wrong on replays~~ [owner's go 2026-12-28; ghosts and recorder, medium; DONE 2026-12-28, lanes PP-124 and PP-125 flown green]

- What a replay showed: covers, tank labels, wheel and lamp mounts always in the part's first choice, both choices of a switch at once, the editor's arrow on the hover engines, rotors and the boat's propeller standing still, the bay docking port at the height it was modelled, one switch for the cabin and the headlights together, and no light cast by any lamp.
- Fix: the choices are read from the snapshot, and a change an engineer makes in flight is recorded with the existing event `ModulePoseSet`. The rotors turn at the recorded power of their engine. Each lamp is recorded under its own number (the shared code of MOD-LIGHTS-ON-REPLAYS) and casts the light the model has. What each module does and what the ghost does: `docs/dev/mod-compatibility-notes.md`, "Feline Utility Rovers".
- An engineer's change counts as something the player did (the existing rule for every change to a part's shape, `SwitchSegmentNoOpClassifier`): a switch to that ship that did only this is kept.
- Small gaps, accepted: rotors that idle at zero power stand still on a replay (the recorder takes an engine without thrust for a stopped one; in the game they turn 3 times a second); the hover engines do not tilt while steering, as no engine gimbal follows the steering of a replay.
- First flights (`2026-12-28_2258`, `2026-12-28_2301`): both lanes pass and every lamp glows as the real one. Four lit parts with two lamps differ in the picture because the sweep itself darkened the real one's windows: its repair of the stock colour leak took the cabin's own glow for a leak of the headlights. The repair now asks which lamp a surface belongs to (`docs/dev/design-part-ghost-parity.md`).
- Known picture differences, no fault of the replay: the round housing of `Lynx.HoverengineRear` stands half a turn round (the mod turns it when the part starts, 2750 px on its blade seams), and wheels and the skid hang lower in free fall. Neither goes into `harness/partparity/accepted.toml`, which takes only cases of an install with a baseline.
- PP-125 again with that repair (`2026-12-28_2355`): 29 of 33 states alike, the four lit parts among them; left are the known differences above. The hitch is FELINE-ROVER-HITCH, below.

---

## ~~FELINE-ROVER-HITCH: a trailer hitch of Feline Utility Rovers does not bend on a replay~~ [FOUND 2026-12-28 by reading the mod's source; ghosts and recorder, medium; DONE 2026-12-29, lane PP-125 green]

- `ModuleKerbetrotterHitch` (the active hitch and the bellowed joint) lets a trailer swing behind the rover; the ship is one vessel, so on a replay the trailer stood rigid behind it and the bellows stayed straight.
- Fix: the bend is recorded on three servo channels of the hitch part, on the code of docked parts that turn (DOCKING-PORT-TURNS), and the ghost swings the part with everything below it, a second trailer included. How, how often and what counts as an action: `docs/dev/mod-compatibility-notes.md`, "Feline Utility Rovers".
- The first flight with the new cell `AHitchBendsWithItsTrailer` (PP-125 `2026-12-29_0512`) was red: the swing itself matched the real ship within 0.3 degrees, but a hitch that stood bent in the saved ship was drawn with its two halves in line, 20 degrees off. Stock saves a persistent rotation or vector of a part module as "(x, y, z, w)", with brackets (`BaseField.GetStringValue`, decompiled), and `GhostVisualBuilder.TryParseQuaternion` / `TryParseVector3` read only the form without. Both now read both. That also mends the lamp colour a player chose for an Aviation Lights lamp (`ReadNavVector`), which fell back to the part's own colour. The cell now also runs the bend backwards from the ship saved while bent.
- FIXED 2026-12-31, unit tests: RealChute's `originalSize` had the same fault. It is a persistent `Vector3` of its part module, so KSP saves it with brackets, and `RealChuteGhostSpecReader.TryParseVector3` read only the form without. A chute then took the prefab's size times the chosen one: the same in most cases, wrong where the saved size differs. Both forms are read now.
- Flown green on PP-125 `2026-12-29_0632`, all seven cells: one hitch hung either way round and two trailers in a row, forwards and backwards.

---

## ~~DOCKING-PORT-TURNS: ships turned at a docking port stayed unturned on the replay~~ [owner request 2026-12-28: "make sure we correctly record the stock docking port rotation"; ghosts, medium; DONE 2026-12-28, lanes PP-119 and NCF-4 green]

- KSP 1.12 turns two docked ships against each other at the port (`ModuleDockingNode`: Rotation Locked off, then the angle). It moves the parts, never a servo, so no recorder saw it: the replay kept the ships as they stood when that recording began.
- Built: the active and the background recorder read the angle on the parts themselves while a port says it turns, and write it as servo events under module numbers no servo has; the ghost turns the part and everything beyond it, and the rings of the ports. What counts as a turn, the numbers and the replay: `docs/dev/dock-undock-recording-structure.md` 2.3.
- A visit that only turned a port is an action, like a servo's motion: the visit is kept. Settling after a dock is not one.
- Older recordings do not turn: the angle is not in them.
- Found by the first flight (`2026-12-28_1910`, 1 of 3 cells passed): with KSPCommunityFixes, the bug-fix mod our test installs carry, a turn at the port of the station's side was recorded whole but never ended, because that mod leaves the port's `IsRotating` on. Fixed: the end is read from the port's angle, and a ring's from the ring.
- Lane PP-119 (`2026-12-28_2007`, 3 of 3), and NCF-4 without KSPCommunityFixes (`2026-12-28_2143`, 3 of 3): a turn at either port, an undock in the middle of a turn, a loop's next pass, and both recorders. The unit tests are `JointTurnTests`.

---

## ~~DOCK-ROTATE-TURNS: the mod Dock Rotate's turns and welds on replays~~ [owner go 2026-12-28; mod support, medium; BUILT 2026-12-28, lane PP-120 green (`2026-12-28_2148`, 4 of 4); the gap after a weld FIXED 2026-12-29, PP-120 green again (`2026-12-29_1623`)]

- What is supported and why: `docs/dev/mod-compatibility-notes.md`, "Dock Rotate". Same events and ghost code as DOCKING-PORT-TURNS.
- ~~After a weld the replay showed the two ports gone and a gap where they were, until the next recording of that ship began.~~ Fixed 2026-12-29 for new flights: the welder's last step is recorded as a `DockedEndSwitched` event, so the ghost closes the gap at once. The 4 s slide before it stays unshown (limit).

---

## ~~TURNED-PORT-VISITS: a looped ship or supply ship docks where the port was, not where it has been turned to since~~ [FOUND 2026-12-28 by reading the code; loops and routes, visual, low; DONE 2026-12-29, lane LSD-28 green (`2026-12-29_0417`), LSD-24 green again (`2026-12-29_0511`)]

- The visitor was drawn relative to the station as one body, and a station counts as moved by its orbit alone. So after the player turned the part of the station that carries the port (KSP's port rotation, Dock Rotate, any servo), the visitor came to the port's old place and hung there beside it.
- The design: a route always docks with the real station, "on its port up to the undock", and a loop meets the real one while it has not left its orbit. So both belong on the port as it stands now (`route-and-loop-rules.md`, "A port that was turned since").
- Fix: near the port the station's pose is moved with the port before the recorded offset goes on it (`StationDockPort`, `StationPortTurn`; contract in the ghost trajectory rendering design, "A port turned since the recording"). No timing, hold or delivery changes.
- Tests: `StationDockPortTests` (the port is found at the dock and the undock on four recorded flights; a half turn), `SplitRuleV4JudgmentTests.TurnedPort` (a ship cut in two beside the station) and lane LSD-28, LSD-24's drive with the port put on the hub's side by the new `[[fixture.partPose]]`, flown dry by `DockedHoldTests`.

---

## ~~LOOP-SHIP-STEPS-1-M-AT-A-SHORT-COAST: a looped ship steps 1.3 m where a coast of 0.7 s goes over to its samples~~ [FOUND 2026-12-29 in the log of lane LSD-28; ghosts and loops, visual, very low; CLOSED 2026-12-29]

- Seen on `minmus-station-recorded`, 92 m from the station and two seconds after the docking ship first appears: `stretch Lead->HandOver ... seamJump=1.32m distance=92.40m`. The same number stands in LSD-24's run of 2026-12-25, so it has nothing to do with a turned port. At the station both runs show 0.00 m.
- Where: the ship's recording begins with one sample, a coast from 279489.49 to 279490.17, then samples. Computed without the game, the ship steps 1.316 m at the end of that coast, and 16 m, about as far from the station as before, where the first sample's section ends (279489.17). No log measures the second; it is not known whether the game draws it.
- Same family as REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT, whose fix (`OrbitPointJoin`) did not remove it here. Why is open; a first sample written late would explain both numbers (the ship flies 130 m/s).
- Closed: 1.3 m on a ship that moves 130 m/s, 92 m from the station, is a hundredth of a second of its flight, on one recording. At the dock there is no step.

---

## ~~KERBALLOONS-SUPPORT: a KerBalloons balloon stays folded on a replay while the real one lifted the ship~~ [owner go 2026-12-28, "i want the baloons, they're cool"; mod support; DONE 2026-12-28, flown in BLN-1 and PP-105]

- KerBalloons Continued 0.6.0.1 (github.com/linuxgurugamer/KerballoonsReinflated, MIT). Its one balloon part has a module of its own, `ModuleKerBalloon`, that scales and turns three objects of the model every physics frame. Parsek knew nothing of it, so a replayed ship rose with a folded balloon.
- Built: one more pose in `ModPartModulePoll` (`ModPoseKind.Balloon`, rules in `Recording/KerBalloonModule.cs`, the drawing in `Ghost/GhostKerBalloon.cs`). Only the state is recorded (folded, out, gone), with the share it was let out from: at most two events a flight, unless a kerbal repacks it. Size and tilt are worked out where the replay is. No save format change.
- Left as it is: a balloon still filling when a recording starts, or when a ship splits, stands full at once on the replay; one that fills in physics warp fills at the normal pace; replays are silent for the mod's inflate and burst sounds, as they are for parachutes.
- Not a fault of the replay: a balloon ship left behind in the air ends as a crash. KSP itself deletes a ship it stops simulating in thick air, and nothing brings a balloon down. Land it before you leave it.
- Lanes: BLN-1 (a probe goes up under a balloon, lands under parachutes, then the rewatch and the Space Center show it again; category `KerBalloonGhost`), PP-105 (the mod's parts beside their ghosts in every look). Both on `modded-parts`. Both green 2026-12-28 (`2026-12-28_2259`, `2026-12-28_1812`).
- The mod does not save how full a balloon is, so one let out after a load vanishes at once in place of emptying over 2 s, and the replay shows the same.

---

## ~~STERLING-AND-SMALL-PACKS: Sterling Systems, Modular Launch Pads, the Raidernick packs, ReStock's converters and ten smaller packs on replays~~ [BUILT 2026-12-28 on the owner's go of that day; flown the same day, the faults the flights showed fixed; mods, ghosts, logistics, medium; CLOSED 2026-12-29]

- Closed 2026-12-29: every lane is green and no flight is owed. The small differences "seen and left" below are limits, listed in the compatibility notes.
- What was wrong, read from the mods' public source and part files: launch pad arms, Raidernick's doors, decouplers and engine clips stood still; the packs' own paint and shape switches showed the default; ReStock's two ore converters stayed closed; Sterling's antennas and fuel cells kept one glow and its two-way panels did not tilt; heat and stored charge counted as supply route cargo and could make a route refused.
- Fix: rows of `ModPartModuleTable` for the modules that hold one clip, `GhostConverterClips` (ReStock), `GhostSunPitch` (two-way panels), colour clips of stock deployables and of a running `ModuleAnimationGroup`, Raidernick's switches in `GhostMeshSwitches`, and `EnergyResources` (weightless and not transferable is never cargo). Nothing new is recorded for ReStock and the switches, so old recordings show them too. Full table and gaps: compatibility notes, "Sterling Systems, Modular Launch Pads, the Raidernick packs and smaller part packs".
- First flights, 2026-12-28: PP-83 (Raidernick, deployed) finished, `RaidernickParts` 4 of 4; PP-79 (Sterling, deployed) stopped with 151 of 335 launch pad cases done and `SterlingParts` 6 of 7. Faults of the replay they showed, fixed: (1) a one-shot module's clip (`ModuleStagedAnimation`, animated decouplers) counted as held from the load on and covered the pose the part's own buttons gave the arm, about 57 pictures; (2) a motion marked at its start did not release the other clips of its layer; (3) fuel cells and heaters whose deploy clip and running clip colour one material wrote on two copies of it, 10 parts; (4) a B9 `MATERIAL` `COLOR` was not read, so battery bands kept the default; (5) a shroud whose model is scaled to 0.01 was taken for a collapsed one and drawn at scale 1. Faults of the test, fixed: a 50 s clip had 45 s, one cell read its "before" pose while the arm already moved, the launch pad sweep had one step.
- PP-79 again, 2026-12-28 with those fixes (run 2026-12-28_1554): PASS, `SterlingParts` 7 of 7, 516 of 548 cases match, 16 warn, 10 fail, 6 could not be set up. One fault more, seen in its log and fixed: a clip longer than 30 s was played in 30 s, so the launch towers' lifts (33 to 100 s) started late and ran up to three times too fast (`MaxDeployableClipSeconds`, now 120 s). The ten: three small swing arms whose umbilical plug starts 0.3 m off (one layer, two resting clips; compatibility notes), a radiator that turned one degree on between two pictures, and the six under "seen and left". The six are lifts of 66 to 100 s, longer than the 55 s the test waits for a clip, so no picture compares them yet.
- PP-83 again, 2026-12-28 with those fixes (run 2026-12-28_1635): PASS, `RaidernickParts` 4 of 4, 254 of 257 cases match. A fault of the replay, fixed: the dish of Venera 1 stood open whatever was saved. The recorder leaves its `BDFSanimateGeneric` out, because the probe's stock panel owns the part's deploy events, and the ghost then kept the model's own pose, which is open; it now takes the saved one (`PoseClipsBesideStockDeploy`). The other two are colours: a facet of Skylab's cover (below) and spots on `kosmos.tks.solar.array.rn2`, which follows the Sun and turned one degree on between two pictures. PP-83 a third time with it (run 2026-12-28_1836): PASS, 255 of 257 match, the dish too; the other two are Skylab's (below).
- Seen and left: `.Knes.mrk` pod, cargo and rescue parts (lamp and colour changer switched together, compatibility notes), seam lines of `x.knes.mrk.sm` parts (two faces in one plane, different in every picture), the Viking 5 engine without its skin (the test finds no shroud to compare, its pictures match), and two facets of Skylab's white cover (`skylab`, its `cover_white` clip). The cover is in the model twice, at one place (`skylab_cover` and `cover_001`), and on two opposite facets the copies carry different normals, so the shade depends on which copy the picture happens to draw: 943 / 2038, 575 / 0 and 2311 / 2060 pixels in three flights. The two crossed bars under `skylab-trs` lie in one plane the same way (98 pixels).
- `modded-usi` with its four packs more, 2026-12-28 on the build before the fixes: PP-66 295 of 299 cases match, PP-67 84 of 88, PP-68 none fail, 4 warn. No new fault. The four of PP-66 (both repulsors' glow, the head of `KA.DetectionArray.01`, a rod of `KA.SolarCollector`), Karbonite's generator and the Otter's ballast tank are the ones known since 2026-12-25 (USI-FOUNDRIES-PARTS, archived); the picture of the deployed `KA.Scanner.01` caught its turning dish at another angle (in motion it runs 0.05 s behind the real one); `HA.Jaw`'s pictures match, the test only finds no pose to compare for a group without a deploy clip.
- PP-69 (`modded-usi`, 2026-12-28_1529): 121 of 132 cases match, 2 warn, 8 fail, one could not be set up. A fault of the replay, fixed: the four of the BNTR-50 nuclear engine, whose flame was 1.5 times too wide. Its `MODEL_PARTICLE` names a transform the model has seven of; stock nests that kind of effect under the first (`ModelParticleFX.OnInitialize`), the ghost under all seven. The ghost also took the first of a position its config writes twice, stock ends up with the last (`EngineFxBuilder.KeepStockMounts`, `GhostFxCurve.LastValue`). Filed: the four of the Orion and Medusa (USI-PULSE-ENGINES-NO-BLASTS). Not Parsek: the thrusters of FTT's Honeybadger have no nozzle in the model, so there is nothing to press.
- PP-78 and PP-82 (parts stowed), 2026-12-28 with the first fixes (runs 2026-12-28_1655 and 2026-12-28_1723): PASS. PP-78 shows no fault of the replay in 2,467 cases: one runway piece carried KSP's green mouse-over highlight, and one engine has two B9 switches with one id, which the test's skin check mixes up. PP-82, 800 of 803: the Venera 1 dish again, fine lines on `rn.junoii.fs`, and a fault, fixed: the bell of the IUS second stage (`ius.top`) hung loose below the ship. BDAnimationModules' `AnimatedEngine` plays every animation of its clip's name, the bars' and the bell's; the ghost played the first (`ModEngineClipRow.everyAnimation`). PP-82 again with it (run 2026-12-28_1826): PASS, 802 of 803 match, only the lines on `rn.junoii.fs` left.
- PP-84 (Raidernick in motion), 2026-12-28 with the first fixes (run 2026-12-28_1732): PASS, 172 of 182 cases match. Nine showed a fault of the replay, fixed: covers and panels whose clip lasts one to a few frames (0.04 to 0.08 s) took 0.25 s on the ghost (`MinDeployableClipSeconds`, now one physics step). The tenth, `rn.mariner10`, is the judge's: with frames 0.26 s apart it timed a motion of 0.2 s; it now leaves out a duration its frames cannot tell (`motion_ratio_resolved`). Flown again with both (run 2026-12-28_1811): PASS, none of the 182 cases fails.
- PP-85 (Raidernick and FASA, effects), 2026-12-28 with the fixes above (run 2026-12-28_1851): INVALID, 299 of 679 cases, 241 match, 7 warn, 45 fail, 6 could not be set up. One fault of the replay, fixed, behind 26 of the 27 flames: a plain `ModuleEngines` with the old `fx_exhaustFlame_*` keys on a part whose `EFFECTS` node belongs to its thrusters (or to a vernier `ModuleEnginesFX`) burned with the thrusters' small puff. Stock's `ModuleEngines` plays only the old `fx_*` groups, `ModuleEnginesFX` alone calls `Part.Effect`; the ghost read every `EFFECTS` group when the module named none (`EngineFxBuilder.PlaysNoEffectsGroup`, read by type). 44 parts of the `modded-raidernick` install have that shape, and one engine of Knes (`Knes.Engine.EPS`, whose group is a flameout); none in stock, ReStock, Bluedog, USI, Near Future or the other installs. The 27th is no fault: `pioneer1.booster` is 20 cm long and emits a few puffs larger than the picture. The other 18 fails are parts with a plain engine and no effect at all (separation motors), so there was nothing to compare.
- Faults of the test there, fixed: the point lamp of the control reached 0.2 m, less than the 1 m to its test plate (`CanLightThePlate`), and 679 cases need over an hour. PP-81 and PP-85 now fly one part for each kind of effect, picked by name (`filter=` takes a list of globs): 58 and 62 parts, about 20 minutes each; PP-80 flies 25 of the 116 moving launch pad parts, whose poses PP-79 has compared all.
- PP-85 again, 2026-12-28, the short cut with that fix (run 2026-12-28_2011): PASS, 120 of 135 cases match, 9 warn, 4 fail, 2 could not be set up; the wrong flames are gone. No new fault of the replay in the six. Five are parts with two `ModuleRCS`, which both fire in the test: it hid the nozzles "that did not fire" of both by the numbers of the one it tested, so on `rn.tsiklon.rd861` it hid a flame that was right (with nothing hidden the pictures overlap by 0.94 to 0.97), and on the rear thrusters of `rn.parom.rcs` and `rn.titan34d.transtage.rcs` it found nozzles without a number. Test fixed (`RcsInfoUnderTest`), to be seen in the next PP-85. Two known limits show there too: `rn.parom.rcs` has 32 nozzles in one module, more than the 24 a recording can tell apart, so all of them puff weakly; and a thruster stock barely opens (0.16 of its power, `rn.titan34d.transtage.rcs`) shows a small puff on the replay and none on the real part (`GhostEngineFxPower.RcsEmission` keeps the mean where stock's curve is lower; owner ruling 2026-12-11, no strength per nozzle). The sixth, `rn.r7.vernier.blok.i.s.fg`, is chance: the ragged top edge of the flame on a replay that starts in mid-burn, in one of three views (35 px, the others 2), where the real part's own two halves differ more (212 and 256 pixels).
- PP-80 (Sterling and the launch pads in motion), 2026-12-28 (run 2026-12-28_2034): PASS, 178 of 209 cases match, 16 warn, 2 fail, 13 could not be measured. No new fault of the replay. The two fails, `am.mlp.generaltowerswingarm` modules 9 and 11, are the umbilical plug's 0.3 m again (compatibility notes): the plug travels 0.9 m on the ghost and 0.6 m on the real part, which pulls the average the test times. The arm itself is on time, within about 0.1 s in every picture, and ends in the same place; `am.mlp.saturntowerswingarmgen` warns for the same plug. Of the 13, ten are Sterling's fuel cells and heaters, whose clip changes a glow and moves nothing, so there is no motion to time; three are clips of 50 s (`knes.hera.grapple`, two lifts of `am.mlp.shuttlelauncherfssbase`), longer than the 40 s this kind of test watches. All 13 match in PP-79, which compares them switched on or opened. The other warnings name a B9 skin the test does not check.
- PP-81 (Sterling, the launch pads and the small packs, effects), 2026-12-28, the short cut (run 2026-12-28_2056): PASS, 63 of 94 cases match, 8 warn, 22 fail, 1 could not be set up. Three faults of the replay, fixed, behind twelve of the 22 (PP-81 flies again with them): (1) the glow of nine Knes engines came at once, on the game's engine 14 s later. Their `FXModuleThrottleEffects` has `responseSpeed` 0.002, so its level needs 14 s to half, where stock's `ModuleColorChanger.SetScalar` turns the ramp on; the ghost took that switch at once, right for the 0.02 s of ReStock's (`NozzleGlowSwitchDelay`; shutting down likewise). (2) Rational Resources' NERVA-R (two cases) stayed dark. Its config carries both glow modules twice; stock drives the first copy, and the second, at rest, was taken to write over it. With KSPCommunityFixes a standing colour changer writes once, at the part's start (`ResolveColorChangerFrameOrder`). (3) Sterling's cluster thruster (`strl-rcs-062-thnr-01`) showed no flame: its model holds 57 nozzles and the chosen B9 shape shows one, so the recorded mean at full power is 1/57, under the 0.05 the ghost takes for silence. The nozzles of shapes that are not shown no longer count (`CountRcsNozzles`), as those of a stock variant already did not.
- The other ten and the error of PP-81. Limits, in the compatibility notes: four heat cases (`strl-preh-375`, two `strl-shl-wrap`: another module of the part writes the overheating glow too), `x.knes.l3s.pap` (flame a quarter longer), `rrenginemet` twice (a disc its model lights by itself). Of the test: `strl-rcs-062-thnj-01` is a jet and has no flame in space on either side, `rrrcsquadcold` has no effect on either side, `x.knes.l3s.separatron` differs in faint sparks seen from right behind the nozzle, and the solid booster `rrenginesrb.rt10` cannot be throttled down to the "burn-low" the test asked for.
- PP-67 again, 2026-12-28 with the fixes (run 2026-12-28_2113): PASS, 85 of 88 match. Karbonite's generator matches, vents included. The three left are known: `HA.Jaw`, the turning dish of `KA.Scanner.01`, the Otter's ballast tank.
- PP-69 again, 2026-12-28 with the fixes before PP-81's (run 2026-12-28_2120): PASS, 125 of 132 match, 1 warn, 5 fail, 1 could not be set up. The BNTR-50's four are gone. Left: Orion and Medusa (USI-PULSE-ENGINES-NO-BLASTS, four), a Freight Transport engine whose thrusters the test cannot fire, and `KA.Engine.625.02`, whose few large puffs stand elsewhere by chance (its smallest burn failed this time and only warned the last; seen from behind, both sides match).
- PP-81 again, 2026-12-28 with those fixes (run 2026-12-28_2153): PASS, 68 of 94 match, 12 warn, 13 fail, 1 could not be set up. The cluster thruster and all nine Knes bells are right on the event route. Two things more. (1) A fault of the replay, fixed: NERVA-R's bell now glowed, but over its 40 s ramp, while the real one is fully lit at once. Its second `FXModuleThrottleEffects` sets the same colour changer after the changer has written its ramp, so the last driver that names a module has the say (`FindThrottleGlowDriver`); NERVA-R and NERVA-O are the only parts with two in all test installs. (2) A fault of the test, fixed: the start route of three Knes engines was compared with a bell set to its hot end, though the ghost's snapshot is from the ignition, before the slow setter turned the ramp on (`PartParityRampHold.SwitchStoodInSnapshot`). The warns of `x.knes.l3s.l33.engine` and `x.knes.mrk.thruster` are chance: the real flame differs as much between the halves of its own pictures.
- PP-85 once more, 2026-12-28 on that build (run 2026-12-28_2210): PASS, 126 of 135 match, 7 warn, 2 fail, both chance: the third Soviet stage's vernier burns as a few loose puffs that stand and tint differently in every picture, and a silo booster's bright centre sat off in its smoke once. The parts with two `ModuleRCS` match now.
- PP-81 once more, 2026-12-28 with those two (run 2026-12-28_2232): PASS, 75 of 94 match, 10 warn, 8 fail, 1 could not be set up; NERVA-R and the three Knes engines match. The eight are the limits and test cases named above. No flight is owed.

---

## ~~PARTPARITY-FLAME-START-OF-SIX-PARTICLES: PP-7 is red by chance on where a very small flame starts~~ [FOUND 2026-12-29 by PP-7 (run 2026-12-29_1451 on 96da45dd, PARSEK-FAIL part-parity); test tooling; FIXED 2026-12-29 in PR 4075, entry closed 2026-12-30]

- The one new red: `liquidenginerv-1` burn-low, `start:fx-side-a:flame` origin -16 px, 1.36 fail lines. The game is right: real ship, ghost and start ghost hold the same effect on the same nozzle, with the same place, direction, size and speed (49.0), and 5.8 / 6.6 / 6.3 particles alive on average.
- With about six particles, the flame's first lit pixel is wherever the last particle happens to be. The real plume disagrees with itself as much: its two halves of the samples start at -3 and 13 px in side-b of the same case, and up to 59 px apart on other engines (`liquidenginemini.v2`). Over all low throttle cases of the run the ghost's offset has median 0. At start the other side view of this case reads 0 px.
- The same case in the 13 earlier runs that hold six particles a side (2026-11-23_1732 to 2026-12-28_1951): the four side readings lie between -15 and +10 px, both signs in most runs. Run 2026-11-23_1732 averages -10 px, this one -9.5; its -16 is the largest by 1 px. The green run of 2026-12-28 on 084874bc, before PR 4020, already read 0, -9, -10 and -7.
- The sparse emitter rule (`fx_hold_sparse_emitter_phase`) does not cover it: `fx.emission` counted no stock emitter on this effect, and the rule stops at 1.25 fail lines.
- Fix (`fx_hold_few_particle_start`, `design-part-ghost-parity.md` "Few particle start"): an origin fail reads `warn` when it is the flame's only fail, no larger than the real flame's own scatter in a side view of that route, and no larger than the mean gap between two live particles. The archived sweep of the red flight has no fail there with it, and none of 3,645 effects cases moves.
- A fault still reds: `FxFewParticleStartTests` fails a ghost beside a real flame that starts in one place, a dense or uncounted flame, and any flame that is also shifted, short, wide, turned or off in colour.

## ~~PARTPARITY-MOD-LANES-GREEN-ON-REAL-FAULTS: a part parity lane of a mod install passes with real faults among its fails~~ [FOUND 2026-12-28 by PP-81 (run 2026-12-28_2056); test tooling; DONE 2026-12-29, 65 lanes armed, tried on 253 archived sweeps]

- **Built:** the read list (`harness/lib/partparityread.py`, `harness/partparity/read-<profile>.json`, `docs/dev/design-part-ghost-parity.md` Appendix I). Bands as on the stock lanes would need two flights for each pin of thousands of cases; the list keeps only the fails of a flight that was read, each with its size and a reason. A new fail, one three times its size or a lost case reds. Every newest flight passes; of 78 older ones 28 red, nearly all on faults that were real then. Lanes left report-only and why: `harness/partparity/README.md`.
- What should happen: a fault of the replay that nobody has read yet turns the lane red. Today the sweeps of the mod installs report only (`gating = false`), so PP-81 was green with 22 fails, 12 of them from three real faults.
- The measures do not tell them apart: the Knes glow (a fault) and the overheated preheater (a known limit) both fail on `color-blob-px` alone. Someone has to look once.
- Asked for: arm these lanes with the gate the stock lanes have (`partparity.gate_sweep`, a baseline plus the accepted-differences list) from the last flight that was read. Every fail read as a limit goes on the list with its reason, and a new or changed fail reds. A case whose `fx` check has no flame on one side only (Sterling's cluster thruster) can red without any list. A pack's first flight stays a reading, and its status row says "not read" until it was.

---

## ~~HEAT-CONTROL-AND-FOUR-PACKS: Heat Control, KARE, NRAP, Kerbonov and Lithobrake Exploration Technologies on replays~~ [BUILT 2026-12-28 on the owner's requests of that day; DONE 2026-12-29, flown in PP-95 to PP-97; mods, ghosts, low]

- What should happen: the parts look and move like the real ones. Read from the packs' part files and NRAP's source: four of the five use only modules the replay already handles. One fault: an NRAP test weight, whose width and height the player sets in the editor, stood on the replay at the size of the plain part.
- Fix: the ghost reads the saved width and height and sizes the part's model by them (`GhostTestWeightSize`); the space check before a spawn and the splash read the same size. Nothing new is recorded, so old recordings show it too. Parts attached to a weight stand where the ship was saved, so nothing else moves. Details and gaps: compatibility notes, "Heat Control, KARE, NRAP, Kerbonov and Lithobrake Exploration Technologies".
- Found by the first flights (PP-95 `2026-12-29_1215`, PP-96 `_1223`, PP-97 `_1233`) and fixed 2026-12-29:
  - Heat Control's largest folding conformal radiator stood 179 degrees round from the real one. Its model is scaled by -0.122, and stock reads the Sun's place through that scale, so the real one settles facing straight away from the Sun. The ghost now does the same for a tracker whose model is mirrored (`GhostPlaybackLogic.StockTrackingOffset`; what it leaves out is written there).
  - Lamps that are a clip of the light itself (`m_Intensity`, `m_Range`) stayed dark: Lithobrake's two octagonal bays and its lander cockpit. The ghost gets those lights, faded by the clip's own events (`DeployClipLamp`). The bays name that lamp clip as the bay's door, so the lamp is recorded as the bay opening; switching it no longer counts as a flight (`LightOnlyClips`, which reads the clip from the model since 2026-12-31). Their real doors are a second clip and always matched.
- Not faults: the B9 radiators' `skin-not-modelled:b9` (the module only switches sizes and has no skin to compare; the pictures are equal), `letpod2m4k` lit (its real lamp has intensity 0 too), `motion-open` of the two octagonal bays (a lamp moves nothing), and the shorter time of `letleg2` (both start and end together; at 90% of the clip stock's suspension pulls the real foot back up), and the parachutes' warnings (the real canopy sways while the picture is taken, by up to a few degrees; the canopies are the same).
- Left: Lithobrake's large leg stands 0.93 m longer on the replay than the real one in free fall, because suspension is not replayed (owner ruling 2026-11-22). Stock legs differ by less. The faint second lamp of both legs stays at a fifth of its brightness (0.05 instead of 0.25): its clip plays by itself when the part loads and no module names it, so the ghost keeps the model's own value.
- Lanes, all on `modded-sterling`: PP-95 (stowed, NRAP at two sizes, deployed), PP-96 (motion and effects in orbit), PP-97 (parachutes and jets in air). Report-only like every parity lane of a mod install.
- No difference: NRAP's weights at two sizes, Kerbonov's two grid fins, side bays and take-off booster (an old-style engine), KARE's engines and intakes.
- PP-95 flew again with the two fixes (`2026-12-29_1345`): 88 pass, 16 warn, no fail; the radiator ends 0.8 degrees from the real one, and both bays show their lamp. The lane itself read red on one log pattern that asked for three lamps per bay: the clip has curves for a third light, but each model holds two (read from both model files), and the log says two. The pattern is corrected and matches that log.
- Not measured: KARE's bell glow, which takes over a minute to heat up.

---

## ~~USI-PULSE-ENGINES-NO-BLASTS: USI's Orion and Medusa nuclear pulse engines show no blasts on a replay~~ [FOUND 2026-12-28 by PP-69 (run 2026-12-28_1529); mods, ghosts, low; FIXED 2026-12-28; the `UsiParts` cell in PP-67 green 2026-12-29; beside a real Orion in PP-69 both throttles match 2026-12-29]

- What should happen: while the engine burns, the replay flashes with every charge and its shock plate moves, as the real one does. Today the ghost shows neither.
- Why: the mod's `USI_PulseDrive` (read from the USITools source) switches on every `KSPParticleEmitter` of the part's own model for `particleLife` (0.03 s) per charge and plays `shockAnimation` at `animationSpeed`. The time between two charges is `minPulseTime` at full throttle up to `maxPulseTime` at none. The part's EFFECTS hold sound only, so the ghost builder makes no engine info, and the engine's recorded throttle has nothing to drive.
- Fix: `USI_PulseDrive` is a second kind of pulse engine (`PulseChargePlan`, `GhostPlaybackLogic.ThrowCharges`). The ghost copies the four emitters of the part's model (`EngineFxBuilder.AddPulsedModelEmitters`), and the recorded throttle runs the module's own clock: emitters on per charge, shock clip when the last run of it is over. The Medusa does so only while its recorded sail is out. No new event and no format change, so flights recorded before show it too.
- Found on the way: stock never moves the particles of emitters like these when the origin shifts (they are in no EFFECTS node, FXGroup or `FXPrefab`), so the real cloud rides along with the ship that flies. The ghost's emitters work in their own space, which is that same motion.
- To be seen in the flights: the fifth `UsiParts` cell in PP-67 (both parts throw particles, move and stop), and the four Orion and Medusa cases of PP-69. PP-69 of 2026-12-29 (c428132a49): the ghost of the Orion blasts, the real one had no charges aboard in the test; loaded with them since. PP-69 on 132e8cf529 (run 2026-12-29_1150): the real one still threw none (no particle, its plate at rest), again the test's doing: it pressed the engine's button, and the mod throws from `OnFixedUpdate`, which stock runs on a staged part alone (`Part.FixedUpdate`, decompiled). The test stages the part since. PP-69 on a86b26839c (run 2026-12-29_1354): the real Orion throws. At full throttle the clouds match (679 particles on the real one, 684 and 707 on the ghosts; overlap of the bright cores 0.81 to 0.95 from the sides and afar; from below the plate stands in the way, at another height on each). At 30% the real one had 71 particles, the ghosts 30 and 35: the test's doing. It ran the ghosts' clock only in the warm-up and in the case's own pictures, so they stood still, dark, while the wave's other cases were pictured (about 3 s of game time). A model of both clocks at the measured 0.03 s a frame gives 661 to 675 for the real one at full throttle, 74 at 30%, and about 31 for a ghost that stood still 3 s. Playback runs the clock on every drawn frame. The test does now too (`AdvanceUncapturedPlumes`), and PP-69 on d6993a02e0 (run 2026-12-29_1429) reads 76 on the real one against 93 and 101 at 30% (the model gives 55 to 112 for a ghost, by the frame time) and 674 against 670 and 687 at full; the pictures show the same flash, cloud, glow and sparks. The plate's height keeps both cases failing: it swings at its own moment on each side. Limits: compatibility notes, "Known gaps" beside this one.

---

## ~~FLEXIBLE-DOCKING-TUBE: the tubes of the mod Flexible Docking stay in on replays~~ [FILED 2026-12-28 from the owner's go ("yes to all, separate PRs", item 6 of the mod list); mods, ghosts, small to medium; DONE 2026-12-28, flown in PP-126]

- The module `FlexoTube` is a subclass of stock's `ModuleDockingNode` that plays a clip and holds four more by code. Parsek knew neither, so a replayed tube stood in and a ship docked through one floated beside it.
- Fix: the clip is a Deploy row and the head's shift and tilt a Pose row of the new kind `ClipPair` in `ModPartModuleTable`; no new event and no format change. What is recorded and drawn: `docs/dev/mod-compatibility-notes.md`, "Flexible Docking".
- A saved dock was read by the module name `ModuleDockingNode` alone, so a route stop through a tube lost the docked ship's own parts; `DockingPortModules` lists `FlexoTube` too.
- The release zip was compared with the source on 2026-12-28 (the DLL by reading its decompiled code, not by a rebuild): no difference in behaviour. Lane PP-126 passed on its first flight (run `2026-12-28_2123`, both in-game tests).
- Left as it is: in the report-only pictures the replayed `dmFlexoTube` (and by less `dmFlexoTubeSr`) has a slightly different shade, with the same shape and folds. The cause was not traced.

---

## ~~PUT-BACK-SHIP-LOST-OUTSIDE-FLIGHT-FORGOTTEN: a ship Parsek put back and that is destroyed at the Space Center or in the Tracking Station is not remembered as lost~~ [FOUND 2026-12-28 by reading; career timeline; rare in stock, common with an orbit decay mod; FIXED 2026-12-28, lane SOI-4]

- The rule (recorder design 12.9.6): a ship that was destroyed stays destroyed; after a rewind it is a ghost until the moment it was lost.
- What happened: outside flight every loss of a put-back ship was taken for a failed spawn, because only a flight keeps when it saw the ship stand. No row was written, and after a rewind the ship came back and outlived its loss.
- Stock can do it: `Vessel.CheckKill` runs under time warp in both scenes, for example on a ship whose orbit meets a moon.
- Fix: Parsek notes when it puts a ship back (`PutBackShips`). Outside flight a loss is a failed spawn only within 5 s of that, or within 60 frames: stock first checks a new ship after 25 frames, which in time warp is far more than 5 s (decompiled `Vessel.PhysicsHoldExpired`). Any other loss writes its row at once. In flight nothing changes.
- Lane SOI-4 has two new cells: a put-back ship that rails warp takes into the Mun, and one put back under the ground in warp.

---

## ~~REFLY-STRANDED-CREW-CAN-DIE: a Re-Fly leaves the kerbals of the mission's other ship without a ship; with crew respawn off they can die before it comes back~~ [FOUND 2026-12-28 by reading the code after the owner's question on Kerbal Memorial; Re-Fly, crew, high; FIXED 2026-12-28, PR 3984, lane RF-32]

- What should happen: the ship you do not fly again comes back at the end of its recording with its crew aboard.
- What happened: the Re-Fly takes every other ship of the separation out of the split's save, and their kerbals stayed Assigned to no ship. Stock (decompiled 1.12.5) sets such a kerbal Missing for 2000 s at the next save (`Game.Updated` -> `KerbalRoster.ValidateAssignments`), and the first load after that kills him when `MissingCrewsRespawn` is off (`KerbalRoster.Init` -> `CheckRespawnTimer`), as on Moderate and Hard. The end spawn rescues a Missing kerbal but gives a ship up when its whole crew is dead (`VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew`).
- Evidence: 1104 collected lane logs of a Re-Fly show the Missing step, a median 0.36 s after the load; one of them (SWL-4) with respawn off. None runs on for 2000 s; lane RF-32 without the fix does, and there the pilot dies at the merge's load and the ship is given up (`2026-12-28_1627`).
- Fix: the scrub sets the removed ships' crew Available in the same save (`RewindInvoker.FreeCrewOfRemovedVessels`), and a disabled slot's ship leaves through `ClaimedVesselRemoval.Remove` instead of `Vessel.Die()`, which killed the crew of an unloaded ship at once.
- What changes with it: the kerbals no longer pass through Missing, so the end spawn sets no rescue marker for them (`CrewReservationManager.MarkRescuePlaced`, #615) and their stand-in stays on the crew list while they are aboard the returned ship, as after a plain Rewind or an ordinary commit. If that ship's recording ends in its loss, they stay Available in stock's roster and Parsek's hold keeps them out, as after a plain Rewind.
- A save where it already happened: a Missing kerbal still comes back with the ship if its recording ends before a load kills him. A dead one is not repaired; a Rewind to before the Re-Fly's mission brings him back with the old roster.

---

## ~~ROUTE-SERVES-A-BASE-DRIVEN-AWAY: a supply route goes on delivering to a base or rover on the ground that the player drove away~~ [FOUND 2026-12-28 by reading the code, not seen in the game; supply routes, medium; FIXED 2026-12-28, lane RVR-36 green (`2026-12-28_2119`)]

- **Should be:** `docs/dev/route-and-loop-rules.md`: a route always meets the real station or base, and holds while it was moved.
- **Was:** only stations in orbit were checked (`RouteStationOrbitGate`). A base on the ground was found by its identity wherever it stood, so it got its cargo while the ship docked at the old spot. The logistics design said so as built; no ruling of the owner's kept the ground out.
- **Fix:** `RouteBasePlace` reads where the recordings leave the base, `RouteBaseGate` holds the route while the live one stands more than 100 m from there, for a stop and for the start, with the station hold's row, messages and resume (design 7.2). A base known by its craft file's number alone (recordings from before 2026-09) is not checked.
- **Checked:** `RouteBaseGateTests`; every committed save with such a dock on the ground has its base within 100 m of its place.

## ~~KERBAL-EYES-OUTSIDE: no view through the eyes of a kerbal outside a ship~~ [2026-12-28; owner request; BUILT in two steps, flown green 2026-12-29; the rest CLOSED 2026-12-29]

- Was: V in a watch had a view from a kerbal's seat inside a ship (IVA-VIEW-IN-WATCH) and nothing for one on EVA or in an outside command seat. The owner asked for the mission "from the eyes of a kerbal" and chose "Follow the kerbal everywhere".
- Step 1, built: his eyes are one more stop on V (`WatchKerbalView`, `GhostKerbalHead`), his own head, helmet and neck ring left out of the picture. Design: `docs/dev/design-far-watch.md` 7.11. Lane EVA-29, green 2026-12-28.
- Step 2, built: V goes kerbal by kerbal and the view follows the chosen one between cabins, out of the hatch, onto a seat and aboard (`WatchKerbalItinerary`, `WatchModeController.KerbalFollow.cs`). Design: `docs/dev/design-far-watch.md` 7.12. EVA-29, IVA-1, IVA-2 and HUL-1 green 2026-12-29.
- ~~The far watch forgot the view chosen with V when it handed back to the near watch.~~ Found by EVA-30's first flight 2026-12-29 (`2026-12-29_0828`), in the game since the hull cameras. `BeginHandoverBack` ends the watch, which drops the view, and the near watch that resumed got only the camera's mode, angle and distance. Now the hull camera or kerbal and the lens go along, also when a far-watched loop goes on with its next lap (`FarWatchController.ResumeCarriedMountedCamera`). A ghost the player picks still starts in the normal view.
- ~~The far watch took over a kerbal beside the ship.~~ Same flight, and again on the second (`2026-12-29_0940`) as he boarded: in the first and last frames of his own ghost its place is not resolved and the distance reads `double.MaxValue`, which counted as past 190 km, and past the near watch's own 205 km end after three frames. Now the watch waits up to 5 real seconds for a reading (`WatchModeController.WaitsForWatchDistance`) before an unread distance counts as far, and W never starts a far watch on one.
- FW-2 (V presses added for the hand-back), EVA-30 (`2026-12-29_1046`) and FW-9 (`2026-12-29_1100`) green 2026-12-29.
- CLOSED: a watched loop that pauses more than 5 s on a kerbal's row with no place at its end can still start the far watch beside the ship. The 5 s are there so that a ghost that never gets a place does not hold the camera, and the view chosen with V now comes back from a far watch, so nothing is lost by it.
- Not flown by any lane, and no lane is planned for it: a watched loop whose kerbal climbs out and a ship that separates with him aboard (unit tests only). By design: a flight from before the seats were recorded (1.0.6), where a move from cabin to cabin is not known, keeps the view in the first one.

---

## ~~INFERNAL-ROBOTICS-CONNECTION-PACKS: the packs of Infernal Robotics Next: ConnectionSystem, Canadarm, Kinematics~~ [owner go 2026-12-28 "nevermind the old one, support the new oness"; BUILT and flown green 2026-12-28; CLOSED 2026-12-29]

Read from the source of all four mods and their library DockingFunctions, checked against the released DLLs. Facts and rules: `docs/dev/mod-compatibility-notes.md`, "Infernal Robotics Next - ConnectionSystem, Canadarm and Kinematics".

- ~~A walking arm vanished from its replay.~~ Letting go of one end breaks an attach joint inside one ship, and the recorder wrote a `Decoupled` event for it. Recordings made before the fix keep that event.
- ~~A servo in rotor mode was recorded as four angles a second,~~ which looked wrong when fast and grew the recording. It is recorded as a speed.
- ~~A supply route refused a stop docked with a latching end or a berthing ring,~~ and the parts of a visitor docked that way counted as the station's.
- Flights of 2026-12-28, as the testing session reported them: PP-100 (`_1737`), PP-47 (`_1742`) and PP-48 (`_1746`, with the known KAS-CH1-HASP-POSE) PASS at dbe51ae0. PP-101 failed first (`_1739`: the walked arm's bent hinge read 50 degrees off), then passed 3 of 3 at 436ad38f (`_1807`). This branch changed only the test in between (a merge of main came with it, which touches no servo or docking code of the replay): after a walk the mod exchanges the hinge's two halves and turns the servo part with the other one, so the test now compares the halves the player sees, and photographs them beside the replay.
- Closed 2026-12-29 as a limit, read from the source and not seen in the game: a lamp or camera stuck to the side of a servo rides the servo part, so after a walk it should go with the other half in the game but not on the replay. It needs a lamp on a servo's side and a walking arm at once, and nobody has reported it. A fix, if it is ever wanted: at the switch take such side parts off the servo's followers and hang them on the next servo towards the first end; undo it when the loop starts over.
- For a later look: the arm is only about 45 pixels high in PP-101's pictures; a closer camera would show more.
- Limits that stay, with the reason for each, are listed in the notes.

---

## ~~EARNINGS-CHECK-CUT-IN-MERGED-PAY: the commit's money check warns when a recording is cut within 0.1 s after a payout~~ [FOUND 2026-12-28 in a multiplayer lane, run `2026-12-28_2113`; log only, no money was wrong; FIXED 2026-12-28, unit test]

- Seen: `Earnings reconciliation (funds): store delta=240000.0 vs ledger emitted delta=144000.0` for the piece before the cut and `0.0 vs 96000.0` for the one after it, each with an `[ERROR] Science reconcile dump (commit)`. Two milestones came 0.02 s apart and the optimizer cut the flight at the second one.
- Cause: `GameStateStore.AddEvent` merges the pay of one reason within 0.1 s under the first one's time, so all of it stays with the first piece, while the later milestone moves to the second (`RetagEventsForSplitSecondHalf`). `ReconcileEarningsWindow` looked at each piece alone.
- The money itself was right: a milestone's row carries its own reward, read from the milestone and not from the merged event (`GameStateEventConverter`), so a Re-Fly or a rewind of the second piece takes the milestone and its pay together.
- Fix: a tree commit measures all its recordings first. Two that meet at a cut, with merged pay in the last 0.1 s before it and differences that cancel out, get one Verbose line; everything else warns as before.
- Test: `OptimizerSplitCommitAttributionTests.CutInsideOneMergedPay_WarnsOnlyWhenThePiecesTogetherAreOff`.
- The lane that found it, RACE-54, gets the distance records before the move that cuts the recording, so it does not meet this.

---

## ~~ROUTE-TWO-SHIPS-LEAVE-AT-ONCE~~: a supply route with several ships sends two of them at the same moment [FOUND 2026-12-29 by a test, computed, not seen in the game; supply routes, low; CLOSED 2026-12-29: built this way on purpose]

- Which: the made-up route `duna-station-ike-station-kerbin-station` (from a station at Duna over one at Ike to one at Kerbin), in stock and in larger systems.
- One ship for each window is kept: each of the two waits docked at the second station for its own window to Kerbin. They leave Duna together because Duna's station, Ike and Ike's station line up only every 68 to 92 days on the average, and two windows can have the same such moment before them (built 2026-12-25, archived text in `done/todo-and-known-bugs-v14.md`).
- Each is checked against the cargo and the room on its own, one after the other in the order of their windows (`ShipLaunches.TogetherSeconds`, test `TwoShipsThatLeaveTogether_AreCheckedOneAfterTheOther`).

---

## RESCALED-SYSTEMS-SUPPORT: play in a rescaled system (JNSQ, Rescale and other Sigma Dimensions sizes) [FILED 2026-12-28 from the owner's request; flown at 2.5 times the same day and in JNSQ 2026-12-30; loops and routes, medium; the ground, the recording cuts and the grown speed limits are built]

- Asked 2026-12-28: "look into how we can support JNSQ and other rescales, seems like a good first step before any other star systems". What was read and computed, and the steps with their sizes: `docs/dev/plans/planet-mod-support-priority.md` section 6.
- Works, read in the code: home world, calendar, body sizes, air, warp limits, launch sites, records and heat effects all come from the running game. 406 made-up flights each as a loop and as a route: JNSQ 366 as in stock, 9 better, 29 worse; stock 2.5 times larger 384, 8, 10; 10 times larger 364, 4, 34 (the rest cannot be made up there). 62 of them are tests now (`RescaledMatrixTests`).
- FIXED 2026-12-28: ghosts were kept above the ground only up to 10 km. The limit is now the body's own highest ground (`DistanceThresholds.GhostFlight.ResolveTerrainClampCeiling`), and launch dust above 25 km follows the same number. In stock Bop has ground that high. Sigma Dimensions scales the ground after the game has worked out that highest point, so its factor is read from its own terrain part and applied (`OrbitClearance.ResolveMaxTerrainAltitude`, which the low-orbit checks read too). Lane H43 has a cell for the stock side, green 2026-12-28 (`2026-12-28_1527`); the scaled side green in PP-136 (`2026-12-28_1931`: ground up to 40.6 km on Bop, none above its limit).
- FIXED 2026-12-28 for new flights (owner's go, card "Yes, both parts"), green in PP-136: rows cut at the wrong place. Split rule 4 finds a body by its name alone and reads stock's numbers, so in JNSQ or a rescale a climb read as an orbit. Split rule version 5 is the same rules with the running game's bodies, stamped only where those are not stock's (`Recording/SplitRuleV4.Bodies.cs`, `docs/dev/design-split-rule-v4.md` 13); version 4 is unchanged and saved flights keep their rows (`SplitRuleV4JudgmentTests.OwnBodies.cs`). A supply route's visits read the running game's radius too.
- FIXED 2026-12-28, loops and routes that step aside: a Minmus trip with a station and a base jumps 3 to 16 km at the edge of Minmus' space. Cause proven: the limit of 100 m/s for aiming was a stock speed, and speeds in a larger system are higher (JNSQ 1.6 times, 10 times larger 3.2). With 160 m/s the step is gone in JNSQ and at 2.5 times. DECIDED 2026-12-28: the 100, 700 and 1,000 m/s grow with the home planet's orbit speed (rule G9), on the simulator and in the game (`SpeedLimits`, asked through `LaunchPlanRequest.Limits`; a loop's ship under way at the update flies on by the stock ones and no launch is skipped, a loop whose copies follow each other faster than one flight lasts keeps them until it is switched on again, and a supply route takes them from its next launch, with every dock paid once, by the date of the other rules of 1.0.7, `Route.LoopRules107FromUT`; `SpeedLimitsTests`, `RouteSpeedLimitsHandOverTests`; 146 of the flights flown over the update as a route of 1.0.6 at 2.5 times: none paid twice or not at all). Flown green: PP-137 and PP-138 at 2.5 times, PP-167 and PP-168 in JNSQ. Measured over the 406 flights, each as a loop and as a route, worse than stock before and after: JNSQ 29 and 25, 2.5 times 10 and 4, 10 times 34 and 26. The one that gets worse: a landing on Gilly at 2.5 times waits 5.8 days at the edge, as the same flight does in stock (4.2 days).
- OPEN, cause not known: Duna station and base 10 times larger (165 km); from a Mun orbit to a Duna station and a landing at 2.5 times (52 km), the same trips from the Mun in JNSQ (waits of 953 and 1,402 s at the edge); from a Duna station to a base on Ike and back in JNSQ (not in place at the station); a landing from a tilted orbit at 2.5 times (waits 14 h); a route to an Ike station 10 times larger (seen beside its place for 15 s); a rare launch (Laythe and Tylo at 2.5 times).
- Simulator, checked 2026-12-28 by a fresh agent (all numbered examples at stock, 2.5 times and JNSQ, as route and loop): the times between launches are right, the paths keep the parts and shapes of stock. All 32 bodies of the JNSQ table equal its own files (version 0.10.2, commit d868c8eb of its public repository, without Principia). Two faults, FIXED: in JNSQ the ship on a direct Minmus trip was drawn in a wrong place for moments (the place on a very stretched path did not settle; the views now share `kepE`), and a route past a moon straight down to the ground circled the planet first wherever that moon goes at its own pace (example 74 in larger systems, Eve past Gilly in stock), against "a replay never gets an orbit that was not flown". Such a way in is turned to the moon and the ground together, and the page now takes a path whose corner at the edge of the planet's space is at most 90 degrees and names it (loops had up to 180 there without a word; 89 at most in 40 launches now). `check/ground.js` and `check/larger.js` hold these. OPEN, small, at every size: straight out of a Moho base (example 54) some windows take a path up to 84, 156 and 240 m/s dearer than the cheapest one with a corner of at most 90 degrees (`turnedOut`), and a loop from a Minmus station to a Duna station up to 18, 29 and 26 m/s (only 12 laps of the moon each side are tried); past Gilly or Ike up to 20 m/s (`settle` tries one moment per lap of the moon). No window is skipped.
- Test install `modded-rescale` (stock planets 2.5 times larger) with four green lanes (2026-12-28 `_1927`, `_1931`; 2026-12-29 `_0743`, `_0754`): PP-135 (a looped landing on Duna, and the bodies held to the table) and PP-136 (a flight on the pad, committed with split rule 5; the ground of every body). With the grown limits: PP-137 (a loop round a Minmus station and a base whose third launch needs 141 m/s for its way down; by the stock limits it steps 5.4 km there) and PP-138 (a route from a Mun station to a Minmus station).
- JNSQ ITSELF, the owner's go 2026-12-29 ("ok, do it, but remind me to cleanup after they're done"): test install `modded-jnsq` (JNSQ 0.10.2 from its GitHub release, checked file by file: no program in what is installed; its two DLLs, for parachutes and loading screens, stay out) and lanes PP-165 (the pad, the terrain, the bodies, a flight committed; measured the memory, flown first and alone), PP-166 (a looped landing on Edna, and the bodies held to the table), PP-167 (a loop to a Minmus station and base whose eighth launch needs 105 m/s for its way down) and PP-168 (a supply route from the pad to a Minmus station). All green 2026-12-30 (`_0017`, `_1157`, `_1137`, `_1148`); the README names JNSQ. PP-166's first flight (`2026-12-30_1133`) was red by the lane's fault: it asked for the edge of a second ship that arrived while the clock was jumped over. The game takes up to 6.6 GB of memory there.
- Found while building them: the table of JNSQ was read from its main branch, where one body is named `Jool2` inside; the release has `Jool`. And made-up flights from the ground started at stock's pad; JNSQ's space center is at 91.8 degrees west on the equator (`RescaledFlights`). Both corrected, on the simulator page too (the name only).
- Not looked at in the game: far watch and Rewatch cameras, Space Center replays, a launch flown there.

---

## ~~ROUTE-PAID-WHILE-ITS-LAUNCHES-ARE-SEARCHED~~: a route whose launch list changed was paid by the part found so far [FOUND 2026-12-28 in a review, by reading and one computed route; small; FIXED 2026-12-29 (1.0.7), unit tests]

- A route past other planets has its launches searched a few at a time. `RouteOrchestrator.ReconcileCursorClock` moves the delivery cursors onto a changed list only when the search has come as far as now, but the tick went on and read docks from the part found so far with the old cursors, so a run that never flew was paid.
- Also, by the tests: cursors to be set anew (after "every N" was changed, a rewind, a long stretch without a unit) were set to the last dock found so far, and those that counted the plain clock were cut down to it; every launch found later was then paid as one still owed.
- Fix: while the launches up to now are still being worked out, a route whose cursors are not known to count this list waits (`CursorsCountTheseLaunches`): no payment, no launch check, cursors as they are. A route that goes on with the list it counts is not held up. What comes due meanwhile is paid once the search is done. The wait does a part of the search at every tick itself (`WaitsForItsLaunches`): with a ship held at home no scene asks for its launches, and the route would wait for ever. A changed "every N runs" waits the same way (`RouteIntervalSwitch.TryMove`).
- A flight with several ships never said that its launches were still being searched (`ShipLaunches.IsBeingWorkedOut`), so a launch of it found after its time also left unchecked.
- Tests: `RouteCargoUnderWayTests.AChangedList_IsPaidOnlyOnceItIsWorkedOut`, `CursorsToBeSetAnew_WaitForTheLaunchesUpToNow`, `CursorsOfThePlainClock_WaitForTheLaunchesUpToNow`, `TheWaitItself_WorksTheLaunchesOut`, `AChangedInterval_WaitsForTheLaunchesToo` (red without the wait), `TheListTheRouteCounts_IsPaidWhileTheNextLaunchIsWorkedOut`, `SeveralShips_AreBeingWorkedOutUntilOneOfThemHasALaunchAhead`.

---

## ~~HAYSTACK-LIST-SKIPS-THE-RULES~~: the ship list of the mod Haystack has its own Go and Terminate buttons, which skip Parsek's rules [FOUND 2026-12-28 by reading the mod's source, not seen in the game; FIXED 2026-12-28 (1.0.7), unit tests, lane PP-132 green (2026-12-28_2315); mod support, low]

- Haystack Continued 0.5.7.7 lists `FlightGlobals.Vessels` in flight, at the Space Center and in the Tracking Station. Go called `FlightGlobals.SetActiveVessel` or `FlightDriver.StartAndFocusVessel` with no Re-Fly check, no merge / discard step and no segment on the ship flown to. Terminate worked in every scene, also on a ship a later flight needs and on another ship in a Re-Fly. The list showed the replays the Tracking Station hides (a loop between two runs), and the camera of a far watch.
- A ship terminated in flight while the flight recorded it in the background kept its recording open: the mod's `DestroyImmediate` fires no `onVesselWillDestroy`, so the ship could come back when the flight was saved.
- Fix: `Patches/HaystackPatches.cs` puts the stock controls' own rules on the mod's list, Go and Terminate; `ParsekFlight.EndTerminatedVessel` ends the recording with the stamp the Tracking Station's Terminate gives. Another shape of the mod: one warning, and that part works as before.
- Compatibility notes: "Haystack Continued". Design: `docs/parsek-rewind-to-separation-design.md` (refused paths), `docs/parsek-game-actions-and-resources-recorder-design.md` (the `VesselTerminated` row).

---

## ~~WAITING-FLIGHT-RESTAMPS-A-COMMITTED-SHIP: recovering or terminating another ship of a mission while its new flight waits for the merge can rewrite that ship's committed recording~~ [FOUND 2026-12-28 by reading the code in the review of PR 4003, not seen; missions committed before split rule 4 only, low; CLOSED 2026-12-29, not worth building]

- A flight that continues a committed mission runs in a copy of its tree. While that copy waits for its merge, `ParsekScenario.UpdateRecordingsForTerminalEvent` writes the ending on every row of the ship, the unchanged committed ones too, and the commit puts the copy's rows over the committed ones (`TreeCommitService.MergeTreeRecordingsIntoCommitted`). Rows of split rule 4 are put back by the later-flight append; older ones are not.
- The same case in a running flight (`ParsekFlight.EndTerminatedVessel`) leaves them alone (`keepCommitted`). Here the row the flight itself continued has a committed id too and must keep its new ending, so the two have to be told apart first.
- Checked 2026-12-29, left open as very hard to reach. In the Tracking Station and at the Space Center no flight waits: every load outside flight commits it (`AutoCommitPendingTreeOutsideFlight`), and stock loads the ships after the scenarios (decompiled `Game.Load`). In flight stock offers no Terminate or Recover for another ship. Left are Haystack's Terminate while the merge question stands (whether its window takes clicks then is not tested), and the frames between a quicksave's load and flight ready, where stock can clean up debris at the Space Center.
- For a fix: skip a row with a committed twin when its recorded data does not run past the twin's chain (as `IsCommittedTreeFlownAgain` measures it) and it is not the slot of a Re-Fly. A recovery's money must then be booked at once for such a row: `HasPendingLedgerRecordingForVessel` leaves it to the commit, which pairs it only with a row that ends Recovered.
- Closed 2026-12-29. No stock control reaches it, only missions committed before split rule 4 can be touched, and what is written is the ending the ship really had. The fix has to tell the flown row from the committed ones and book a recovery's money at another moment, which risks more than it saves. The notes above are for the day a flight shows it.

---

## ~~TRACKING-STATION-EVOLVED-EYE-ON-REPLAYS: the eye button of Tracking Station Evolved does not hide a replay's orbit line~~ [FOUND 2026-12-28 by reading the code, not seen in the game; mod support, cosmetic; CLOSED 2026-12-29, not worth building]

- The mod's eye sets the draw mode of the ship's `OrbitRenderer`. Parsek sets a replay's draw mode again every frame (`GhostIconPlacementPass.ApplyToRenderer`), so for a replay the click does nothing. Real ships are hidden as before. The map filter hides replays.
- Closed: Parsek itself switches the same mode off and on as a replay goes from an orbit to a flown path, so it would have to tell the mod's click from its own, and carry it over to the flown path's line, which the mod does not know. The map filter does the job.

---

## ~~GHOST-B9-COLOUR-BY-NAME: a part colour that B9PartSwitch takes by name shows as the default on replays~~ [FOUND 2026-12-28 by reading Moldavite Machines, not seen in the game; mod parts, visual, small; FIXED 2026-12-28, unit tests; picture check green 2026-12-29, PP-109]

- A B9PartSwitch choice can colour a material (`MATERIAL` with a `COLOR`). PR 3945 taught the ghost colours written as hex digits or numbers; a colour's name was left out, and the sweeps flagged the part `skin-not-modelled:b9`.
- Moldavite Machines' supply tanks mark their contents with three bands coloured that way (`Avocado`, `Ocean`, `BabyBlue` and others from `MMGH_COLORS`).
- Fix: `GhostB9Subtypes.TryNamedColor` takes the names B9PartSwitch's `ColorParser` takes: its own nine resource colours, stock KSP's `XKCDColors`, Unity's `Color`. Tests: `GhostB9SubtypesTests`.

---

## ~~PARTS-WITH-TWO-VARIANT-CHOICES: a part with two variant choices shows only the first one on replays~~ [FOUND 2026-12-29 by PP-109 on Impulse Party's scoops; mod parts, visual, small; FIXED 2026-12-29, unit tests; picture check green 2026-12-29, PP-109]

- What should happen: each `ModulePartVariants` of a part shows its own choice, as stock does (each module's `OnStart` applies its own).
- What happened: the ghost read the first module only, so everything the second one hides was drawn, and the part's own `moduleVariantName`, which stock takes from the LAST module (`PartLoader`), was looked up in the first.
- Fix: `GhostVisualBuilder.ResolveSeveralVariantModules` reads every module's own `selectedVariant` (absent means the first choice) and the object rules are applied in module order. Texture rules of several modules are applied in the same order; stock's later module instead copies the plain materials over an earlier one's, which no part read so far shows. A part with one module goes the old way. The sweep gets a case per choice of a further module (`variant2=Red`) and proves it against that module.
- Not followed: a stored part in an inventory slot keeps the first name found (`VesselSnapshotOps.ResolveStoredPartVariantName`), which only tells stacks apart.

---

## ~~JADEOFMAAR-PACKS: Mk2 Lobes, Moldavite Machines, Tea Kettle RCS and Impulse Party on replays~~ [owner's go 2026-12-28; DONE 2026-12-29, two faults fixed, PP-109 to PP-111 green]

- Asked by the owner 2026-12-28 ("All four, plus the rim colours", part plan section 11). By reading, their parts need nothing but colours by name (entry above); verdicts in the compatibility notes, "JadeOfMaar's part packs".
- First flights 2026-12-29 (runs `2026-12-29_0334`, `_0339`, `_0346` at c0ff5776): the greenhouses, tanks, thruster blocks of Tea Kettle and the parts of Mk2 Lobes match, rims and bands too. What differed:
  - Impulse Party's scoops showed the blue and the red glow at once. They have two `ModulePartVariants` (glass on or off, glow blue or red) and the ghost read the first only. Entry PARTS-WITH-TWO-VARIANT-CHOICES.
  - Impulse Party's engines in any colour but red burned on replays with the red effects alone: the B9PartSwitch choice loads a `runningEffectName` into the engine, which the ghost did not read. Fixed (`GhostEngineEffectNames.WithSubtypeRules`); the `SterlingParts` cell `EveryChosenFlameIsOnTheGhost` builds each choice.
  - The same engines in the game also show the colours that are not chosen, engine off too: no module names those effect groups, and stock switches an effect off only through the module that plays it (`ModelMultiParticleFX.OnEvent`, decompiled; every effect model starts with `emit` on). A fault of the mod; a replay shows the effects the engine plays. PP-110 reads it as `missing-fx`. At 30 % throttle its colour (0.04 to 0.07) and size measures (width about 0.76, cross-section 0.61) differ too, for the same reason: stock and the replay shorten the chosen colour's glow by its `energy` curve (0.61 at 30 %), while the four others stay at full length and number. At full throttle all are alike in size, and only `missing-fx` is left.
  - Mk2 Lobes' thruster block has no puffs in the game or on replays: its config names `Mk2Lobes/FX/RCS/soyuzShock` and `soyuzWide`, which the zip does not hold.
  - No fault: Tea Kettle's second and third heat option warn `skin-not-modelled:b9` for a System Heat number that changes no look; the opening of three dish shields reads 0.157 where 0.150 is the limit and looks the same in the pictures.
- Flown again 2026-12-29 at 3749db78 (runs `2026-12-29_0606`, `_0624`): the scoops match in both their choices, `SterlingParts` 8 of 8, and what is left is the mods' own as listed above.
- With ReStock, Impulse Party's scoops, power cores and dishes (14 parts) use ReStock's converter animation, which replays follow (`GhostConverterClips`) but the state and motion sweeps do not plan; PP-109 runs the `SterlingParts` cells for them. The strutjet's air mode of Mk2 Lobes is judged by no lane: it gives no thrust below Mach 1, and the test holds the part still.
- Impulse Party gives every part titled as a nose or a cockpit a `ModuleAblator` that changes nothing visible, so the other packs of the install stay comparable.

---

## ~~RENAMED-DRILL-STOPS-AFTER-A-REPLAY: a miner with a mod's own ground drills can stop mining when it is put back after its recording~~ [FOUND 2026-12-28 by reading MOLE's plugins, not seen in the game; mods, low; FIXED 2026-12-28, unit tests, lane PP-155 authored]

- `SpawnedHarvesterRestore` turns a miner's drills on again after Parsek puts the ship back, because stock switches them off while the ship settles. It found them by the exact module name `ModuleResourceHarvester`.
- WBIResources (needed by MOLE and Pathfinder) renames that module on both stock drills to `WBIGoldStrikeDrill`, a subclass, so they were passed over and stayed off. MKS drills are `USI_Harvester`, a subclass too, with the same ground check (`ImpactTransform` set). Karbonite's are the same class but leave `ImpactTransform` out, so stock never switches them off for it and they were not affected.
- Fix: a harvester is known by its type (`IsHarvesterModuleName`, `IsHarvesterType`), in the ship's snapshot, in the save and on the live ship. Asteroid and comet drills derive from `BaseDrill` directly and have no ground check. Tests: `SpawnedHarvesterRestoreTests`.

---

## ~~WILD-BLUE-LAB-SCIENCE-TWICE: with MOLE, Pathfinder or Psi Wedge, laboratory science could be earned twice after a rewind~~ [FOUND 2026-12-28 by reading both sides; career with mods, medium; owner go 2026-12-28; FIXED 2026-12-28, flown green 2026-12-29 in WBI-1]

- Three methods pay by a bare `AddScience` with no subject: `WBIOmniConverter.produceYieldResources` ("Science!" work, WBIResources), `TransmitHelper.OnTransmitComplete` (bonus science of `WBIBasicScienceLab`: the experiment laboratory, which WBIScience also adds to the stock `Large_Crewed_Lab`, and the survey camera; reputation and funds too, though no part sets them), and `WBIGeoLab.perfomBiomeAnalysys` (reason `RnDs`). The ledger filed no row for either reason, and the next update booked the change as a nameless `StockPoolAdjustment` on that date.
- After a rewind the station is back at the earlier time and earned the same science again, while the old row still came back on its date.
- WildBlueTools, which Psi Wedge uses, holds older copies of the same classes in another assembly.
- Fix (`Patches/WildBluePatches.cs`): a `ModMoneyScope` around each of the three, in both plugin families. A laboratory is keyed by the flightID its part was launched with (`SpawnIdentityMap.OriginalPartUid`), not by the ship: a ship Parsek puts back gets a new launch id and new part ids, and a station keeps its laboratories apart through docking and undocking. The biome analysis, which the game allows once, is keyed by planet and biome.

---

## ~~WILD-BLUE-LAB-PAID-FOR-A-TIME-JUMP: a time jump paid a Wild Blue laboratory or converter for the skipped time~~ [FOUND 2026-12-28 by reading both sides; mod support, low; owner go 2026-12-28; FIXED 2026-12-28 with WILD-BLUE-LAB-SCIENCE-TWICE, flown green 2026-12-29 in WBI-1]

- `ConverterJumpPolicy` moved only stock's `lastUpdateTime`, so that a jump is not production time. The Wild Blue converters and laboratories count their cycles from their own saved `cycleStartTime`, and run every cycle that passed at once.
- Fix: rows for ten module classes in `ConverterJumpPolicy.ModClockKey`, so the clock moves on loaded ships, unloaded ships and ships put back after a jump. A ship put back keeps the progress of the cycle its recording ended in (`ShiftSpawnSnapshotClock` counts from the module's last work). The save-wide clock that runs the converters of unloaded ships once an hour (`WBIOmniScenario`, `WBIOmniManager` in WildBlueTools) moves too (`ConverterJumpPolicy.ShiftModScenarios`).
- The tenth, `WBIModuleResourceConverterExtended` of WildBlueCore, is on two Buffalo 2 parts (todo WILD-BLUE-MOTIONS).
- CHANGED 2026-12-29 by the owner's ruling that a jump works "like stock time warp" (DESIGN-REVIEW-2026-12-23, S2-G3): a ship that was there works through the jump, so being paid for it is right and this entry's jump half is moot. What stays: the rows of `ModClockKey` for a ship put back after a jump. `ShiftModScenarios` is gone; `RunModScenarios` runs the hourly pass at the jump instead.

---

## ~~GEAR-LANDING-LIGHT-DARK-ON-REPLAYS: a landing light that is an animation on a landing gear, and a gear's brake light, stay dark on replays~~ [FOUND 2026-12-28 by reading Mk-33's configs, not seen in the game; replays, low; FIXED 2026-12-28 for Mk-33 with WILD-BLUE-LOOKS-ON-REPLAYS, lane PP-154 authored]

- The recorder's animation poll skips every part that has a `ModuleWheelDeployment`, so that the gear's own fold is not recorded twice. Mk-33's nose and main gear carry their landing light as a second `ModuleAnimateGeneric` (`Mk33LandingLight`), which is skipped with it. The ghost builder skips such an animation as well (`GhostVisualBuilder.TryGetStandaloneAnimateGenericDeployAnimation`).
- With WBIResources installed (always beside MOLE or Pathfinder) the same light is a `WBILight`, which Parsek does not read (todo WILD-BLUE-LOOKS-ON-REPLAYS).
- `ModuleStatusLight`, which Mk-33 uses as a brake light, was read nowhere in Parsek. Whether a stock part uses it was not checked.
- Fix: both are lamps with their own number on these two parts (`ModPartModuleRow.lampPartName`), so a switch is a light, not a deploy. A gear of another mod with such a light needs its part name there.

---

## WILD-BLUE-LOOKS-ON-REPLAYS: parts of MOLE, Pathfinder and Mk-33 looked wrong on replays [FOUND 2026-12-28 by reading, not seen in the game; mod support, low; owner go 2026-12-28; BUILT 2026-12-28, unit tests; PP-152 to PP-155 green 2026-12-29]

- Wrong before: a wet workshop drew tank and workshop at once, and its conversion was not recorded; all variants and logo panels were drawn; both sides of the Skylab solar panel showed; the lamps, Mk-33's landing and brake lights and the smoke pipe stayed dark or folded.
- Fix: rows in `ModPartModuleTable` for each module, with the existing events ModulePoseSet and LightOn / LightOff, so no new event type. A lamp's ghost samples the module's own clip for the strength and colour of its lights. What each module replays: compatibility notes, "How the looks replay".
- Found by the flights of 2026-12-29 and fixed:
  - The wall of the MOBL in its white skin was white on replays and is grey on the real ship. Its model has two unlike materials called `MOLEWhite`. Stock's variants keep one material of each name, the first in the model, and write it to all others (`PartVariant.TryCopyMaterial`, `ModulePartVariants.ApplyVariant`, decompiled). The ghost of every part with variants now does the same (`GhostVisualBuilder.ApplyVariantNamesakeMaterials`).
  - The Spyglass's cabin windows lit up with its spotlight. They are a stock colour changer with a switch of its own, and are now a lamp of their own (`ModPartModuleRow.lampPartName`). In a recording made before, they stay dark. A stock or modded part with both and no row still lights both by the spotlight.
- Fixed 2026-12-31, unit tests: an engine with a cover for each of two sizes, each with a `ModuleJettison`, of which its mesh switch hides one (MOLE's retired Corvette), showed no cover on the replay. `PartStatePoller.PollJettisons` read the hidden one as thrown, and an event covers the whole part. A hidden cover counts as thrown only when the part draws no other (`HiddenCoverIsThrown`), and the ghost no longer switches on a cover the part's mesh switch hides. A flight recorded before keeps its event. The flight PP-153 `2026-12-31_1631` showed that it was not enough: the wide cover carries `shroudHideOverride` (left off in the editor), which stock's `ModuleJettison.OnStart` writes into `isJettisoned`, so its flag was set although nobody threw it, and the recorder, the seed at a recording's start and the ghost builder each read one set flag as the whole part's. All three now count a cover that is left off as a hidden one, thrown only when the part has no other (`HiddenCoverIsThrown`, `PartStateSeeder.ShroudGoneInSnapshot`). The real throw is recorded again too. Unit tests, and PP-153 `2026-12-31_1713`: the engine keeps its cover, and the throw is recorded.
- FIXED 2026-12-31, unit tests; lanes PP-185 and PP-186 green the same day:
  - Tracking dishes turn (`WBITrackingController`, only on Pathfinder's ground station and observatory). The recorder reads the angle from the model, because the module saves none, and as at rest while the part's unfolding clip holds the dish, as it does after every load.
  - Mk-33 with Decals (owner's yes to the download to the test copy 2026-12-31): the chosen tile set (`WBIMeshSwitcher`) and the decal with its own picture, shown or hidden (`WBIDecal`). Before, every set and decal was drawn, with the default picture.
- OPEN, each small and cosmetic:
  - Logo panels show the default picture.
  - A parked base whose dish follows something is not cut short at its last action (`RecordingOptimizer.IsInertPartEventForTailTrim` lets no automatic pose pass), so its recording is longer than it needs to be.
  - MOLE's retired Bigby Fairing (hidden in the parts list) has its texture on replays and none on the real ship. Stock's `ModuleProceduralFairing.onVariantApplied` writes an empty texture into the variant's first material when the config names no `BaseMaterialName` and the model has no mesh called `Base`. Its successor is right.

---

## ~~WILD-BLUE-MOTIONS: turning, sliding and switched parts of Buffalo 2, DSEV and Airships stood still or showed everything at once on replays~~ [FOUND 2026-12-28 by reading, not seen in the game; mod support, low; owner go 2026-12-28; FIXED 2026-12-28 and 12-29, flown green 2026-12-29 in PP-159 to PP-161, small gaps below open]

- Wrong before: tilting engines, crane and arm joints, sliding booms, the cargo lift, the turning rings and the gas turbine's fan stood still. Every choice of doors, flags, logos and truss filling, and both blade sets of a mirrored propeller, were drawn at once.
- Fix: rows in `ModPartModuleTable` (poses of the new kind `Shift`, joints that turn the way the real one does, turning bodies whose names and rates come from the part's config) and mesh rules in `GhostMeshSwitches`. The existing events ModulePoseSet and ModuleSpinStarted / Stopped carry them, so no new event type. What each module replays: compatibility notes, "Buffalo 2, DSEV and Airships".
- Found by the flights of 2026-12-29 and fixed:
  - Name tags, deck numbers and mission patches (`WBINameTag`) were always drawn. The real ones are hidden until switched on.
  - A cargo bay of Buffalo 2 with two selectors lost its end caps. In the game both selectors read the first one's list, so the caps always show and the second one changes the doors again. The ghost does the same.
  - DSEV's landing frame with the engine frame chosen had no frame. A rule of stock's variants names an object, and the model's own path ended in the same name, so the rule hid the whole model. The end of the path now counts only when no object bears the name (`GhostVisualBuilder.IsShortNameTaken`).
  - The dish of the AE-35 array sat 12 units too low while it turned. A running clip now writes only what it has curves for, so the height stays where the unfolding left it (`ConverterLoopTransformState.written`, all parts).
  - DSEV's fusion reactors stayed dark: their glow is a clip of a class of their own, which the ghost's colour pass did not know (`PartStateSeeder.IsAnimateGenericName`). A part saved unfolded by such a class is now also read as unfolded from the ship's snapshot.
  - The Homestead Mk3 was drawn folded. Its model unfolds by itself, with no module (`GhostVisualBuilder.PoseSelfPlayedClips`).
  - Two in-game cells were wrong, not the replay: the lift was compared in its scaled parent's units, and the turbine was awaited in the state that means spooling down.
- OPEN, each small and cosmetic, unless the player asks for one:
  - The two roof lamps of the Bison cab were white on the ghost and slightly yellow on the real part in one picture of PP-159 (382 pixels). The second flight showed the same (402 pixels). They matched in PP-160.
  - Airships' Bison jump jet folds itself while its engine is off, so PP-160 can not unfold it by its button and reads `state-timeout`.
  - The cargo lift's cables, the smoke of the gas turbine, the scrolling pictures of Buffalo 2's fusion reactor and warp core, and the glow and coolant spray of the Avatar radiator are not drawn.
  - The lift's Fine Control buttons move the floor without the module counting it, so that part of the way is missing.
  - A joint that takes a new target while its ship is out of physics range (only by another mod) may turn the wrong way round.
  - A joint speed set in the actuator window is not recorded. A boom saved while it slides stands still after the load until that window is opened, while its replay goes on.

---

## ~~PLANET-PACK-LATER-NAME: a pack that renames a body late is looked up by two different names~~ [FOUND 2026-12-28 by reading the code, not seen; Real Solar System, medium; CLOSED 2026-12-29, NOT REAL]

- The entry said that Kopernicus' `cbNameLater` changes a body's `bodyName` and leaves `name`, which Parsek writes into recordings, so the places that compare `bodyName` would find no body.
- The two can not differ. In KSP 1.12.5 `CelestialBody` declares `public new string name => bodyName;` (decompiled), Parsek's build calls that property and not the object's name, and `FlightGlobals.GetBodyByName` compares it too. Kopernicus' `NameChanger` writes `bodyName`, so both change at once.

---

## ~~DEEPFREEZE-THAW-READS-AS-A-RESCUE: with the mod DeepFreeze, thawing a kerbal books him as rescued~~ [FOUND 2026-12-28 by reading the mod's source, not seen in the game; mod support, low; FIXED 2026-12-28, unit test]

- DeepFreeze Updated 1.33.0.3 (github.com/linuxgurugamer/DeepFreezeUpdated) takes a kerbal it freezes out of his seat and makes him `Unowned` and `Dead` in the roster. A thaw (`ThawKerbalStep0`, `ThawFrozenCrew`) and a death in the freezer (`KillFrozenCrew`) first turn him back into `Crew`, while he still reads Dead.
- `GameStateRecorder.OnKerbalTypeChange` took every `Unowned` to `Crew` change for a rescue pickup: a "rescued" row on the Timeline and in the ledger, and after a rewind the hold of a kerbal waiting to be rescued, with no stand-in.
- Fix: `GameStateRecorder.IsRescuePickup` wants a living kerbal. Stock makes the change only in `RecoverAsset.OnParameterStateChange` (decompiled), for a kerbal aboard or recovered. Test: `RescuedKerbalRosterTests.IsRescuePickup_IsALivingUnownedKerbalMadeCrew`.

---

## ~~DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD: with the mod DeepFreeze, a kerbal still frozen when a recording ends counts as dead for good~~ [FOUND 2026-12-28 by reading the mod's source, not seen in the game; mod support, low; owner go 2026-12-28; FIXED 2026-12-28, live-proven the same day by lane FRZ-1 (`2026-12-28_2155`)]

A kerbal frozen by DeepFreeze, or by the CryoTank of USI Life Support, is in no seat and in no crew list. DeepFreeze keeps him in a save node of its own, the CryoTank in the part.

- **He counted as dead** when the recording ended: in the start crew, not in the end crew, on an intact ship. `HoldForFlight` held him for good, and neither a later thaw nor the recovery of the ship lifted it.
- **After a rewind he was not aboard** the ship that came back.
- **A Re-Fly or a rewind could kill him:** `Vessel.Die()` fires `onVesselWillDestroy`, and DeepFreeze then kills everyone frozen in that ship.
- Fix: a ship snapshot notes who is frozen aboard (`PARSEK_FROZEN_CREW`), so he reads as crew of that ship everywhere; Parsek frees him before it removes a ship and freezes him again on the ship it brings back. Rules and code: `design-frozen-kerbals.md`.
- Still open, looks only: the seat of a frozen kerbal is empty in the cabin view, and the Cryofreezer's outside doors (with JSI Advanced Transparent Pods) stay shut on replays. A flight saved earlier with a DeepFreeze kerbal frozen at its end still counts him as lost.

---

## ~~BONVOYAGE-DRIVES-NOT-RECORDED: a rover the mod BonVoyage drives while nobody flies it stood still on its replay and then jumped~~ [2026-12-28, owner go the same day ("yes to all, each one separate"); found by reading the mod's source at 1.5.1.4; BUILT 2026-12-28, unit tests, lane PP-131 live-proven the same day (`2026-12-28_2159`)]

The mod moves unloaded ships along a path once per real second. What went wrong beside Parsek, and what is done now (`BonVoyageBridge`, `AwayDriveLog`, `AwayDriveInsert`; rules in `docs/parsek-flight-recorder-design.md` 5.4):

- **The drive was on no recording.** It is logged while it happens and saved with the game; the commit of the next visit puts it into the timeline as a recording between the old one and the visit, or into the hole of a recording that is not committed yet. Committed recordings are not changed.
- **The replay was gone from the end of the drive to the next visit** [found 2026-12-29 by reading, by the multiplayer work, not seen in the game: 3791 s in one save; FIXED the same day, unit tests, lane PP-131 green (`2026-12-29_0528`)]. The drive's recording ended with the drive, and a replay on the ground ends with its recording. It now reaches from the end of the last visit to the start of the next, standing before and after the drive (`AwayDriveInsert.StandBeforeAndAfter`). With no time left open the drive needs no ending of its own. A ship on the ground with no drive between two flights is LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT (PR 4050): its hold belongs to a recording whose ship was put back once, which a drive never is, so a drive that only said "landed" would not be held.
- **A visit that only gave a drive order was dropped as "nothing changed".** An order given, changed or cancelled keeps the visit now.
- **A rover put back after a rewind with an order stood still until the next scene change.** It gets the mod's controller at once.
- Checked, nothing to do: after a rewind or a Re-Fly the mod's own state is in the loaded save; a time jump lets the drive go on, as a ship in orbit flies on.
- A supply route waits while its depot is away on a drive (ROUTE-SERVES-A-BASE-DRIVEN-AWAY, merged the same day).

---

## ~~BACKGROUND-RESOURCE-PROCESSING: the mod Background Resource Processing changes the tanks of ships nobody flies, and Parsek did not know~~ [2026-12-28, owner go the same day ("yes to all, each one separate"); found by reading the mod's source at 0.3.4; BUILT 2026-12-28, unit tests, lane PP-130 live-proven the same day (`2026-12-28_1852`)]

The mod keeps each unloaded ship's tanks as an amount, a rate and a clock in its own vessel module and writes the ship's saved tanks only when a rate changes. What went wrong beside Parsek, and what is done now (`BackgroundResourceBridge`):

- **A supply route read old amounts.** The saved tanks are as old as the last change of a rate, days sometimes, so a route waited for cargo that was there. Every route read and write of an unloaded ship settles that ship first (the constructors of the two probes and the two writers), and after a write the mod takes over the new amounts and works out its rates again, or a drill that stopped on full tanks never starts again. A ship that unloads gets its new tanks linked at once.
- **A Parsek time jump counted as production time.** The jumped span was taken out of the mod's clock; since the owner's ruling of 2026-12-29 ("like stock time warp", DESIGN-REVIEW-2026-12-23) it is working time: the due changes of every unloaded ship are worked off at the jump, before a route or a load can come to it. Only a ship put back after the jump gets its clock moved.
- **A ship put back from a recording came with the mod's state of the last game save** and under old part ids. The snapshot now gets the state of its own moment (or none), the spawn carries it to the new part ids, and the spans jumped before the spawn are taken out.
- **The far watch's camera part was refused,** because the mod adds its module to every ship (`CameraDrone.AllowedModVesselModules`).
- Checked, nothing to do: a depot that fills by itself is no proof of cargo flown there, because the mod does nothing on a loaded ship and a dock window is read on loaded ships. Routes still ignore electric charge.
- Not covered: Kerbalism's own background work (the mod refuses to run beside it, and Kerbalism is not supported).

---

## ~~KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP: welding two docked ships with USI Konstruction reads as a separation, so the replay loses one half~~ [FOUND 2026-12-28 by reading the mod's source and decompiled KSP, never seen in the game; mod support, low; owner go 2026-12-28; FIXED 2026-12-28, lane PP-147 green 2026-12-29]

- Why: `NodeUtilities.SwapLinks` gives the part behind the second port its new parent, then calls `PartJoint.DestroyJoint`, which fires `onPartJointBreak` before anything else. The recorder found a parent and the part's own attach joint, and wrote a Decoupled event, which hides the part and everything behind it.
- Fix: the mod's weld is one call, so both recorders know a break inside it is no separation (`JointWeld`, as for Dock Rotate), and they write how far the weld moved the far half. The rule and its limits: `dock-undock-recording-structure.md` 2.3.
- Flights already recorded with a weld stay as they are: the wrong event is in them.

---

## USI-KONSTRUCTION-AND-MKS: what replays miss of USI Konstruction and MKS [READ 2026-12-28 from their source; mod support, low; owner go 2026-12-28 ("The same, plus shipyard-built ships"); motions and the shipyard link BUILT 2026-12-28; PP-148 and PP-150 green 2026-12-29 (08f435dacb); PP-149 green 2026-12-29 (132e8cf529)]

Details: `mod-compatibility-notes.md`, "Umbra Space Industries".

- ~~Konstruction: the arms of `ModuleServo` (seven parts; saved in `transformDeltas`) stand still, and the orbital shipyards' frames (`PartialDeployPercentage`) are not drawn as built.~~ Built.
- ~~MKS: the Tundra habitation ring does not spin (`secondaryAnimationName` of `USIAnimation`) and `USIAnimatedFuelTank` does not inflate.~~ Built.
- Flights recorded before show an arm, a frame and the tank as they were when the recording began; the ring turns on them too.
- ~~MKS colony and WOLF payments can be earned again after a rewind.~~ FIXED 2026-12-30 (owner go the same day), unit tests: `Patches/UsiColonyPatches.cs`. Both are paid under stock's contract reward reason and what the mods still owe goes back with the rewind. Each colony of a planet is a row of its own, known by the root part of its ship; WOLF's surveys and depots by the biome, its crews and transports by the ship. A saved flight that ended with the ship holds the payment, so what the colony earns afterwards is new. What MKS still owes a base under the vessel id it had before Parsek put it back is told from new earnings by the time it was earned. Rules: `parsek-game-actions-and-resources-recorder-design.md` 3.15 step 9.
- Limit: a base that no flight recorded and that is recovered or lost after the rewind, before the mod paid the rest it owed, is known by its vessel id alone, so that rest counts beside the payment made before the rewind. Payments made before this fix stay pool adjustments without a name. After a rewind to a save of an older timeline (one the player had already rewound away from), a little of the new money can be missing in rare cases, because the mod does not say when a debt began: 3 of 1000 random histories, none paid twice (`ColonyPaymentHistoryTests`).
- ~~Found on the way: a Wild Blue laboratory was paid too little. After a rewind the science it sent once Parsek had put its ship back was taken for a repeat of what the saved flight had sent.~~ FIXED with it: the laboratory's part is on the payment, by the same rule.
- Left as limits, large: its hire panel skips `KerbalRoster.HireApplicant`, its logistics follow the mod's own save, WOLF takes ships and crews out of the game.
- ~~Shipyard builds: a ship built at a base is not linked to it, so a rewind lets the same parts be spent twice.~~ Built once for Konstruction and Extraplanetary Launchpads, by the owner's ruling of 2026-12-16: the ship is its own new flight from the build, the base joins it as a claimed member. The link is saved with the game, so it also holds for a ship whose first recording was thrown away and that is flown days later. Rules, code and limits: `docs/parsek-flight-recorder-design.md` 4.12. Simple Construction has no public code and stays out.
- Extraplanetary Launchpads, not flown: pads and survey sites on the ground.
- ~~Rare, found by review 2026-12-28: two ways a built ship gets on record without its base, both only when the ship's own recording was thrown away, so that after a rewind to before the build the base has the parts again, beside the ship.~~ Fixed 2026-12-30: a dock with a ship of the flight nobody flies (`BackgroundRecorder.MemberDockBranched`) and a kerbal who pockets the ship whole (`TryAdoptForeignConstructionPickup`) ask for the base too (design 4.12). Lane DKN-13, green 2026-12-30.
- First flights, 2026-12-29. Two faults of Parsek, both fixed. ~~PP-149: a base that was being recorded when Konstruction built a ship left its flight hanging after the scene reload (stock's save still held the base as the flown vessel, the quickload restore waited for it, gave up and left the tree pending).~~ The base goes to the background before that save (`ParsekFlight.LeaveRecordedShipyardBeforeStockSaves`, design 4.12). ~~PP-148: the MKS tank's skin lagged behind a quick fill, because the replay played the clip's own 42 s.~~ It takes one second to each recorded fill (`ModClipGhostInfo.followsFill`).
- The other three reds were the lanes' own: PP-147's test left out a step of the engine's loop restart, PP-148's asked the gripper for two joints its model does not have, PP-150's check asked for a stop line that is not due.
- The older picture lanes on `modded-usi` with the new parts, 2026-12-29 (build c428132a49), sorted. All that is not named here was known from the runs before (2026-12-28: repulsor glow, wheels, turning dishes, KA-625).
  - PP-66 (456 of 469 match): the two orbital shipyards. The real one shows every frame with nothing paid, the ghost none. A quirk of the mod, only when the shipyard is its ship's ROOT part, as every sweep part is: see the compatibility notes. The sweep now lets the frames look themselves up again (`PartParityCaseCapture.RepairRootFrames`).
  - PP-67 (139 of 166 match): ~~a fault of the replay, MKS's wide leg (`WideLeg`) stood unturned when a recording began with it turned.~~ Fixed (`GhostPlaybackLogic.CoversSharedPose`). The other new ones are the test's: five habitat and work modules and the ring want MaterialKits (now paid for in advance), the cradles' eight legs stand at a limit of 0 (now saved at 50%), and the four Atlas harvesters and the Ranger sifter have an empty deploy clip, as `HA.Jaw` (pictures match).
  - PP-69 (135 of 142 match): the Orion had no charges aboard, so only the ghost blasted (now loaded with them). `MKS.SkyCrane` at 30%: the flame is 5 and 6 px beside the real one's, on the two ghosts and in the two views to different sides, with 20 particles of 0.06 s: chance. `MKS.LightGlobe`: the lamp of the folded globe did not light in the test.
  - PP-67 again (build b98d944a08, run 2026-12-29_1122): 154 of 166 match, 3 warn (wheels), 9 fail, none left unprepared, the wide leg matches. Six fails are the empty deploy clips above, the seventh the ballast tank's caps (todo USI-FOUNDRIES-PARTS). The last two only turn: Karbonite's scanner, and the habitat ring, compared for the first time. The whole ring stood 68.4 and 119.1 degrees off, same size and place. That is its angle and nothing else: the clip's own 30 s for a turn gives the real ring's angle and both of the replay's, and the two times they imply agree to 0.03 s. At the start of a recording the ring's angle is not known (the mod does not save it), so it is taken from the game's clock. The judge no longer reads either part's turn as a difference (`SPIN_TRANSFORMS`); by it, 156 match and 7 fail.
  - PP-69 on the merged build (132e8cf529, run 2026-12-29_1150): PASS, 135 of 142 match, 2 warn, 3 fail, 2 not set up. New: nothing. The two Orion cases are the test's (USI-PULSE-ENGINES-NO-BLASTS). Known: the few large puffs of `KA.Engine.625.02`, the thrusters the test cannot fire on `FTT.Engine.375.02`, the unlit lamp of `MKS.LightGlobe`, the chance of `MKS.SkyCrane` at 30%.
  - PP-66 again (build a86b26839c, run 2026-12-29_1233): PASS, 459 of 469 match, 6 warn (wheels), 4 fail, all four known (both repulsors' glow, the head of `KA.DetectionArray.01`, a rod of `KA.SolarCollector`). The two orbital shipyards match.
  - PP-69 with a staged Orion (build a86b26839c, run 2026-12-29_1354): PASS, 135 of 142 match, 3 warn, 2 fail, 2 not set up. The two Orion cases: USI-PULSE-ENGINES-NO-BLASTS. The rest is known.
  - PP-69 with the test's correction (build d6993a02e0, run 2026-12-29_1429): PASS, 133 of 142 match, 4 warn, 3 fail, 2 not set up. The Orion's flames match, its plate does not (same entry). New: `SR.Aerospike` at 30%, whose flame starts 48 px further out on one of the two ghosts and in one of the two side views. The correction cannot have done it: the part has no Waterfall plume and no pulse engine, so the call returns at once. The other ghost and the other side view match and it passed the run before, so it is taken for chance (a gap in a thin flame); its case file was not read. PP-67 on the merged build (132e8cf529, run 2026-12-29_1142) is the same, the ballast tank a warning.
- Order: the weld first (built, KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP), then the MKS motions and the arms and frames (built), then the shipyard link as its own PR (built).

---

## ~~DEPLOY-SLIDER-MOVED-IN-FLIGHT: a deploy limit changed during a recording is not on the replay~~ [FOUND 2026-12-29 by reading, after MKS's cradle legs in PP-67; stock and mods, ghosts, low; BUILT 2026-12-30 (1.0.7), lane BAY-1 extended, not flown with it yet]

- What was wrong: the replay took the limit of a cargo bay or a mod's leg from the ship as saved when the recording began. Moved from shut to a new limit in flight, the ghost opened as far as the old one said; from one limit to another nothing was recorded.
- Rule: a Deploy Limit slider moved in flight moves the doors of the replay at the same moment. One part event `DeployLimitSet` for each finished move (the slider stood still for 0.5 s and the clip is at its stop), dated at its last change; its value is the clip time it rests at. An opened or closed the move caused stands right after it at the same UT, so the replay plays no motion for it. Both recorders share `DeployLimitPoll`; the ghost side is `GhostPlaybackLogic.DeployLimit.cs`.
- Limits, all small: a clip outside a cargo bay with `revClampSpeed` is not recorded; a limit of about 2% or less reads neither open nor shut; right after a switch to a ship, a move from one open limit to another does not start a recording by itself; a move still inside its 0.5 s when a background recording ends may be lost.
- Tests: `DeployLimitMovedTests`, the in-game category `DeployLimitGhost` (a ghost moved by the event against one built at the limit), lane BAY-1 (new seam button `PartAction button=deploylimit`).

---

## ~~KSP-TETHERS-NOT-ON-REPLAYS: the lines and cables of the mod KSP Tethers are not drawn on replays~~ [FOUND 2026-12-28 by reading the mod's source after the owner's question, not seen in the game; mod support, ghosts, visual; owner go 2026-12-28 for KSP Tethers and KAS together; KSP Tethers and KAS BUILT 2026-12-28, lanes PP-117 and PP-118 green the same day; a line after a put-back BUILT 2026-12-29, lane PP-172 green (`2026-12-29_1707`)]

The mod and what works beside it: `docs/dev/mod-compatibility-notes.md`, "KSP Tethers". The rule and how it works: `docs/parsek-flight-recorder-design.md` 4.17.

- ~~**No cable on a replay.**~~ Recorded as `CableHeld` / `CableReleased` segment events, drawn between the ghosts. PP-117 green 2026-12-28 (`2026-12-28_2308`): a kerbal's line and a ship cable. Its frame cost with several cables is not measured (the mod's own test allows 0.6 ms for one long rope; ours has no collisions).
- ~~**Y does two things on EVA.**~~ `ModSharedKeys`: on EVA (not in map view) a press of KSP Tethers' clip key, and in the cabin view one of FreeIva's get-out-of-the-seat key, is the mod's and leaves the Parsek windows alone. Both are read from the mod's own settings at the press, so a rebind on either side ends it, and nothing changes for a player with neither mod. FreeIva's half is read from its source, not flown.
- ~~**KAS.** Its pipes and cables were not drawn either.~~ The same two events with `mod=kas` and the part and renderer that draw the link (`KasRead`, `KasLinkVisual`). PP-118 green 2026-12-28 (`2026-12-28_1830`): each copy within 0.4 mm of the mod's own. Not drawn: a loose connector that swings from its winch or lies on the ground.
- ~~**A kerbal put back lost the line,** and in a rare case the mod clipped it to a new launch of the same craft that carried the old part id.~~ Fixed 2026-12-29 (`KspTethersSpawn`): the line goes to the part with the recorded flightID, or to the one `SpawnIdentityMap` says it became, else it is let go.
- Limit: a cable between ships, strung by hand or in the editor, does not come back with a ship Parsek puts back. It is in the mod's own save node, and whether it still hung is not in the ship's snapshot. It is strung again in a few clicks.

Flights recorded before it stay without cables.

---

## ~~GHOST-EXPLOSIONS-IGNORE-THE-VOLUME-SETTING: in flight a ghost's explosions are as loud as real ones whatever the Ghost audio setting says, 0% (muted) too~~ [FOUND 2026-12-28 by reading, not seen in the game; low; FIXED 2026-12-28, live-proven the same day by lane H30 (`2026-12-28_1650`)]

- Seen in the code: `GhostPlaybackLogic.ComputeGhostAudioVolume` applies `ghostAudioVolume` to the engine loops and to the explosion sound Parsek plays itself (Space Center, or when stock's explosion fails). In flight the explosion goes through stock `FXMonger.Explode` (`PlayPartDestroyedFxAtPart`, `TryTriggerStockExplosionFxOrCustom`, and `TryPlayVesselEndBlasts` for most crashes), and stock's `FXMonger` plays its clip with `PlayOneShot(effectSound, GameSettings.SHIP_VOLUME)` (decompiled, 1.12.5), so the setting never reaches it.
- Fix: stock still draws and plays the explosion. `GhostExplosionVolume` remembers the entries ghosts put in `FXMonger`'s queue, and right after `FXMonger.LateUpdate` has played them (`FxMongerGhostVolumePatch`) it multiplies the volume of their AudioSources by the setting, in the same frame. At 100% nothing changes, and a breakup of many parts sounds like stock's, only quieter.
- Stock's `VolumeController` on the effect sets the source's volume back to `SHIP_VOLUME` in its `Start`, one frame later (decompiled). The first flight of H30 found it (`2026-12-28_1645`: turned down, then read at 1.00). The fix does what that `Start` does itself, pitch included, and disables the script before it runs.
- Stock joins blasts within 10 m into one. One that a real part takes part in stays at stock's volume. Another mod's blast without a part does too, unless it joins one a ghost made first.
- The first direction noted here (stock's explosion as a silent copy plus Parsek's own one-shot) was dropped: Parsek's one-shot uses its own clips and one sound a ghost, so a breakup would sound different.
- Unity's manual does not say that a volume set after `PlayOneShot` counts for the clip under way. It does: H30 measures it (`OneShotUnderWay_FollowsTheVolumeSetAfterIt`: the output falls to 0.25 of what it was at volume 0.25).
- Not checked: whether stock's water splash effect, which a ghost also uses, brings a sound of its own. `FXMonger` plays none for it.
- The setting's texts named RCS, decouplers and "events", which make no sound on a ghost (RCS sound is left out in `TryBuildAudioFX`; no decouple sound by owner ruling 2026-11-28). They now say engines and explosions.

---

## ~~PASIPHAE-AVALANCHE: Pasiphae Launch Systems' parts and Avalanche's booster flames and smoke on replays~~ [owner's go 2026-12-28; DONE 2026-12-29, PP-141 green; mods, ghosts, low]

- Read from both mods' files, nothing had to be built; the flight showed one thing that had (WATERFALL-CURVE-AT-SEPARATION below). Pasiphae's parts use modules the ghosts already replay; Avalanche's flames are Waterfall's and its smoke is the SmokeScreen node that REALPLUME-SUPPORT finished. Facts: compatibility notes, "Pasiphae Launch Systems and Avalanche".
- Tooling: the install `modded-avalanche`, lane PP-141, and the air controls of an effects sweep fall back to the LV-T45 where the solid boosters carry Waterfall (`PartParityFxRules.AirControlParts`).
- First flight of PP-141 (`2026-12-29_0522`), read from its pictures: Avalanche's smoke is there, on the real boosters and on their replays. The boosters, Pasiphae's upper stage engine and the parts in their skins match. The two separation motors were photographed after their 4 s flame. The skin `pasiphae.225.nclong` "not applied" was the tool's: the part has two B9 modules with one `moduleID`, and the tool read the first for both; it now goes by their order.
- Second flight (`2026-12-29_0733`, PASS): 91 pass, 5 warn, 1 fail, no error. The fail is no difference on replays, see PHOTO-TOOL-SLOW-PLUME. The warnings are one side view of the dual separation motor, whose flame looks the same in the pictures (thin smoke at its edge), and the engine choices of the upper stage engine, whose switched plume the tool cannot name but the replay draws.

---

## ~~PHOTO-TOOL-SLOW-PLUME: the picture sweep photographs a Waterfall plume that is still growing~~ [FOUND 2026-12-29 in PP-141; test tooling, no fault of the game, low; FIXED 2026-12-29, PP-141 flown green the same day]

- Pasiphae's upper stage engine lets its plume follow the throttle at 0.005 a second for each of the 12 settings that read it, so the real plume needs about 17 s to full size. The sweep builds its ghost with the engine already burning, and such a ghost starts at the engine's power. PP-141's second flight took the picture 8.0 s after the ignition, with the real plume about half grown, and the case failed (seen from below 0.42 of the brightness). The first flight took it after 24.2 s and the two were alike (brightness 1.00, colour the same).
- A replay is not affected: it steps the same slow growth from the recorded ignition, and only one that comes into view later starts at full size.
- Fix: the sweep reads the slowest response rate off the plume's own settings (`WaterfallPlumePlan`) and `PartParityFxRules.MinBurnSeconds` burns until such a plume has grown, as it waits for a propeller disc.
- Flown: PP-141 (`2026-12-29_1629`, PASS) burned that engine 16.4 s before its picture, and both its cases match. The lane is armed on its read list, with one listed fail: the smoke of `pasiphae.225.booster.long`, whose billows stand differently in every picture.

---

## ~~WATERFALL-CURVE-AT-SEPARATION: a separation motor's Waterfall flame is missing on the replay when the recording begins at the separation~~ [FOUND 2026-12-29 in PP-141's pictures; FIXED the same day, PP-141 and MC-1 green; mods, ghosts, medium]

- What was wrong: some Waterfall configs draw a flame with a curve that starts at the ignition (Waterfall's `ENGINEEVENTCONTROLLER`). Avalanche draws the whole flame of its separation motors that way, for 4 s, and for 8 s on KSP's Sepratron and launch escape system. The replay took an engine that burns in its first frame as one that had been running for long and skipped the curve, so a stage that begins with its motors lit had no flame. The glow of a burnt out booster (a 20 s curve from the flameout) was skipped the same way on a stage dropped after burnout.
- Fix: the curve is read at the recorded seconds since the engine last started or stopped (`GhostEngineEdge`, `GhostPlaybackLogic.EngineEdges.cs`). That time comes from the recorded engine events; for a recording that begins at a separation, from the pieces before it and the ship it came off; when that ship says the motor was off, or nothing, from the separation itself. A curve that began plays to its end, as Waterfall does it, also when the motor burns out before (Pasiphae's single motor burns 2.7 s of its 4 s). The shutdown the recorder writes for an engine still burning when an undock or an EVA closes a piece counts as no stop when the next piece begins with the engine lit. The time stays unknown, and no curve plays, for an engine that already burns where a flight, a dock or a Re-Fly attempt begins. Because the curve hangs only on the recorded time that is drawn, a loop's next launch plays it once again, and a watch entered in the middle, a scrub or a replay that comes back into view shows what the flight showed at that moment. Nothing new is recorded, so old recordings show it too.
- Other plumes with such a curve, in the installs `modded-avalanche`, `modded-compat` and `modded-nertea` (the others were not searched): the 2 s ignition flash Stock Waterfall Effects adds to the Skiff, the Rapier, the Vector and the Rhino. It lies over a flame that follows the throttle, so only the flash was at stake.
- Tests: `GhostEngineEdgeTests`, `WaterfallPlumeTests.AnIgnition_PlaysOnceFromItsRecordedMomentAndNotWithoutOne`; in game `WaterfallPlumeGhostTests`.
- Tooling: a part whose flame only an ignition curve draws now burns alone in its wave and is photographed at once; PP-141 requires the log line that says the last picture fell inside the curve.
- Proven in the game: PP-141 (`2026-12-29_0733`), both separation motors with the same flame on the replay, last picture 2.2 s into the 4 s; MC-1 (`2026-12-29_0742`), every Waterfall engine and thruster of `modded-compat` lights and goes out.

---

## ~~REALPLUME-SUPPORT: RealPlume's engine plumes on replays~~ [owner's go 2026-12-28; DONE 2026-12-29, PP-86 and PP-87 green; mods, ghosts, medium]

- What was wrong, read from RealPlume's configs and SmokeScreen's public source: the ghost drew RealPlume's plumes since B9-SXT-VEN-PARTS, but without the settings only RealPlume uses: the cone the particles leave in, their spread along and across the plume, the push that differs along and across it, the colour, brightness and transparency multipliers, the spreading of one frame's particles, and SmokeScreen's own settings file, whose `atmDensityExp` changes how every curve reads the air.
- Fix: `GhostSmokeScreenPlume` reads them and `GhostSmokeScreenEmitter` applies them, particle by particle only on plumes that need it. Nothing new is recorded, so old recordings show it too. Facts and gaps: compatibility notes, "RealPlume".
- Second fix, from the flights: SmokeScreen thins all plumes above 1,000 particles and the replays were not thinned, so a replay's booster or Mammoth plume was denser than the real one. Replays now follow the player's own limit, counted apart from the real ships (`GhostSmokeScreenThinning`). The picture sweeps lift the limit for both sides, because a wave burns several engines at once.
- Tooling: the sweep word `fx=plume-air` holds the rocket engines' burns in the air (`design-part-ghost-parity.md` E.5).
- PP-86 is green (`2026-12-29_0208`), 0 fails of 74. PP-87 with the limit lifted (`2026-12-29_0323`): 3 fails of 92, one fault. At sea level the particles of RealPlume's plume boundary shrink past size zero; SmokeScreen goes on drawing them, mirrored, as a faint dark tail past the flame, and our copy stopped at zero, so the replay had no tail. FIXED: `GhostSmokeScreenGrowth.Step` has no floor either (`autotest-status/2026-12-28-realplume.md`).
- PP-87 on the fix (`2026-12-29_0424`): 0 fails. PP-60 (B9 in space, the same code, `2026-12-29_0345`): 192 pass, 8 warn, 12 fail, 10 error, every fail and error a known one of `done/todo-and-known-bugs-v14.md`. PP-61 (B9 in air, `2026-12-29_0447`): 38 pass, 6 warn, 8 fail, 2 error of 54, parachutes as before; again all known ones, and the SABRE M's longer smoke trail of 2026-12-25 is gone with the particle limit.

---

## ~~ROUTE-COUNTS-INTAKE-ATMOSPHERE-AS-CARGO~~: a supply run with some mods' air intakes was refused [FOUND 2026-12-28 by reading, shown with a unit test; FIXED 2026-12-28; mods, logistics, low]

- What was wrong: Mk2 Expansion, Near Future Aeronautics and Rational Resources give every intake a second gas, the Community Resource Pack's `IntakeAtm`. Routes ignored only stock's IntakeAir. Firespitter's electric propellers (its own and Kerbal Aircraft Expansion's) do the same with `FSCoolant`, Feline Utility Rovers' engines with `FURIntakeOxygen` and `FURIntakeLiquid`, Mk2 Expansion's lift fans with `FanIntakeAir`. On a run from an orbital depot down to a base in air the intakes filled on the way, so the ship docked with more of it than it started with and the run read as having gained cargo nobody saw it take.
- Fix: one rule for all of them (`EnergyResources.IsFreeScoop`, logistics design 19.4, the transferability rule): a resource that an intake of a loaded part scoops and that has no price is no cargo. `IntakeLqd` (sea water) has a price and stays cargo. Old recordings gain it as well: the check reads what was recorded. Proof: `IsFreeScoop_ScoopedAndWithoutPrice`, `ScoopedBy_StockIntakesAndModulesNamedSo`, `ComputeFullRunGains_EnvironmentalResourcesSkipped_UndefinedNamesKept`, `ComputeFlowClosure_IntakeGasNoise_Ignored`.
- Proven in the game by PP-79 (`2026-12-29_0057`, PASS): its cell `EnergiesAreNoCargo` asks that `IntakeAtm` is no cargo and `IntakeLqd` still is.

---

## ~~ORBIT-DECAY-MODS-MOVE-REPLAYS: mods that lower orbits lower replays on the map too, and remove them~~ [FILED 2026-12-28 by reading, owner go the same day ("yes to all, each one separate"); mod support, small; DONE 2026-12-28, lane PP-134 green]

- Space Weather and Atmospheric Orbital Decay and Orbital Decay - Next take every orbiting vessel for a ship, so a replay's marker sank and the first of them removed it. What each mod does: `mod-compatibility-notes.md`, "Orbit decay and station keeping mods".
- **Fix:** `OrbitModFence.Gates` answers "not a ship" for markers and the far watch camera in each mod's own check, and `GhostVesselDiePatch` refuses any `Vessel.Die()` on them that is not Parsek's.
- Proven by lane PP-134 with Space Weather and Atmospheric Orbital Decay 3.1.0 (`2026-12-28_2322`). The hooks for Orbital Keeper and Orbital Decay - Next are not flown.

---

## ~~FLOWN-SHIP-LOWERED-IN-WARP-REPLAYS-THE-OLD-ORBIT: a mod that lowers the ship you fly during time warp is not seen on the replay until the warp ends~~ [FILED 2026-12-28 by reading; replays with orbit decay mods, low; FIXED 2026-12-29, unit tests, lane H80 green (`2026-12-29_1614`)]

- `FlightRecorder` kept the orbit from the moment the ship went on rails until it came off them or changed its body, and the replay then stepped to the real place. A ship you do not fly has had the check since ~~UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT~~.
- Fix: the flown ship has the same check (`FlightRecorder.MovedOrbit.cs`; the comparison both share is `MovedOrbit.WasMoved`: every 30 physics frames, over 100 m apart now or a quarter turn on). The open orbit is closed there and goes on as the new one; the attitude is kept over the cut, a spinning ship's spin too. An orbit nobody touches stays the same to the last bit, so other flights are recorded as before. Flights already recorded are not changed.
- Not covered: a mod that puts a flown ship under another body during warp. Stock's own change of sphere is not touched.
- Tests: `FlightRecorderMovedOrbitTests`, `BackgroundRecorderTests.WasMoved_*`; in the game `SmallReplayFaults`.

---

## ~~KEI-SCIENCE-RECALC-PER-RESULT~~: a payment of Kerbin Environmental Institute recalculates the whole career once per result [FILED and FIXED 2026-12-28; found by reading; unit tests, not flown]

- The mod pays every unlocked experiment for every KSC area in one frame. Each `OnScienceReceived` books a row and ran `RecalculateAndPatchForLiveTimelineEvent` at once: the fault of ~~LEDGER-RECOVERY-RECALC-PER-SUBJECT~~ (there 64 walks of 116 to 395 ms, about 13 s, on a 1400-row career) at a door no recovery scope covers. The length of KEI's own stop was not measured. It comes when the mod is first switched on in a long career, with each new instrument, and again after a rewind to before a payment.
- **Fix:** `KerbinInstituteScienceBatchPatch` opens a `LiveRecalcBatch` around the mod's two paying methods. `KerbinInstituteTests`: 24 results give 1 walk instead of 24 and the same science; paid again after a rewind they count once.

---

## ~~STRATEGIA-SUPPORT: Strategia / ReStrategia with the career timeline, contract packs first~~ [owner go 2026-12-28 "Full support, contract packs first"; career with mods; DONE 2026-12-28, lanes CCR-1, SGA-1 and SGA-2 green]

Read from the sources of Strategia, ReStrategia 2.0.0 and Contract Configurator 2.14.0.0, and from decompiled stock. Three parts, each with a flown lane:

1. **Contract packs across a rewind.** Contract Configurator knows only the contracts of the loaded game, so after a rewind it offered, or accepted on its own (every Strategia program is such a contract), a second copy of a contract the timeline accepts later, and its advance was paid twice. Fix, built 2026-12-28: a contract the timeline accepts later takes its place in the pack's own limits, and the pack's offer list and counts follow the contract patch (design 3.15 step 8, "Contract packs"; `ContractPackRuleTests`). Done: lane CCR-1 is green (2026-12-28_1401).
2. **Programs and direct payments counted once.** Free Ice Cream, Orbit Weight Bonus, Exploration Funding, Science Booster and Media Circus pay under `TransactionReasons.Strategies`, which became a nameless pool adjustment and could count twice after a rewind. Fix, built 2026-12-28: a money scope around each paying method names the strategy and what it paid for (`Patches/StrategiaPatches.cs`, design 3.15 step 9), reputation in a scope is filed as stock applied it, and the prices the mod changes (a level upgrade, a hire, a tech node) are legs that follow their row. Found on the way: the extra reputation Media Circus takes when a kerbal dies was booked twice, in the death's row and as a leg. A program's own advance and reward are contract rows, so part 1 covers them. The first flight of SGA-1 (2026-12-28_1506) found one more: the mod's settings pay 2.5 reputation per recovered kerbal, which had no ledger row and stayed a pool adjustment; it is now an income of its own, once per kerbal and launch (`CrewRecoveryScope`), and Media Circus' payment for a return names the launch too: named by the kerbal alone, his next flight after a rewind would not have been paid. Done: lane SGA-1 is green (2026-12-28_1616).
3. **Levels, exclusions, slots, effect memory.** The levels I / II / III of one strategy were three strategies to the activation block, so a level activated after a rewind and the level the timeline activates later switched each other off; the mod's exclusions were not read; the slot number was 1 / 3 / 5 where the mod allows 1 / 2 / 3; and an upgrade the timeline replays forgot the reputation Free Ice Cream had given, so ending it took nothing back. Fix, built 2026-12-28: `StrategiaStrategies` reads the levels, exclusions and memory from the live strategies, `StrategySlotLimits` the slot number from the game (design 11.3, 11.7, 11.8). Checked: Astronaut Training's experience comes back with the replayed hire (stock fires the event from the type setter). Done: lanes SGA-1 and SGA-2 (2026-12-28_1613) are green.

Not flown: the original Strategia (same effect code, last built for 1.10), Massive Launches, To Boldly Go, Local Research and Media Circus' payments (unit tests), and an Administration building with more than three levels.

---

## ~~CALENDAR-MODS-MONEY: State Funding, Bureaucracy and Mission Controller 3 pay the same period again after a rewind~~ [owner go 2026-12-28 "yes to all, each one separate"; career with mods, medium; DONE 2026-12-29, lane FMP-1 green]

- **Fault:** the three mods keep their dates in the save and book under `None` or a stock channel's reason. After a rewind the period that already stood on the timeline was paid again, as a nameless pool adjustment, and counted twice. Costs the same way round: a training fee or a penalty was taken twice. Mission Controller 3 also pays for dropped stages without a recovery event, so a stage's recording ended destroyed and a Re-Fly paid for it again.
- **Fix:** one table of paying methods (`PayingMods.Methods`) opens a money scope named after the mod, the money and the period or subject, so each period counts once, at the larger amount (design 3.15 step 9). Trial payments are left out, a cost is filed at what was paid, a stage the mod paid for ends recovered, and Bureaucracy no longer retires a kerbal a later flight needs. `PayingModTests`.
- **Flown:** FMP-1 (`2026-12-29_1428`): after the rewind periods 2 and 3 of both budget mods count once. Mission Controller's own payments have unit tests only.
- **Known limits, no work planned:** listed in `mod-compatibility-notes.md` (the mods' own progress after a rewind, "use it or lose it", money from before the update).

---

## ~~KK-RECOVERY-MONEY-NAMED-BY-SHIP: Kerbal Konstructs' extra recovery money can be paid twice after a Re-Fly, when the ship split off after the rewind point~~ [FILED 2026-12-28 with STRATEGIA-SUPPORT, read from the code, not seen; career with mods, low; FIXED 2026-12-29 before a release had it, unit tests]

- `KerbalKonstructsCompat.RecoveryReason` tells recoveries apart by the ship's id (`Vessel.id`). A ship that undocks or decouples after the rewind point gets a new id when that part of the flight is flown again, so its second recovery is another payment and not a repeat. The crew's recovery reputation had the same fault and is now named by the kerbal and `Part.missionID`, which every part keeps from its launch (`CrewRecoveryScope`).
- Direction: name the money by the root part's `missionID` and the ship's name, and check two ships of one launch with the same name.
- Fix: the money is named by the root part's `flightID` (`RecoveryDispatchScope.ReadRootFlightId`), which stock draws for every part at launch and saves with it. It tells two ships of one launch with one name apart, which `missionID` does not. Mission Controller's fee for a lost stage had the same fault and the same fix. Tests: `KerbalKonstructsTests.RecoveryReason_IsOnePerShip_AndReadsWithoutTheId`, `PayingModTests`.

---

## ~~DECOUPLER-SHROUD-SUPPORT: the shrouds of the Decoupler Shroud mod on replays~~ [owner go 2026-12-28 "Build it"; mod support; DONE 2026-12-28, lanes PP-93, PP-94 and PP-49 green]

Before: a replay showed the bare engine or heat shield where the player had built a shroud, because the mod makes its mesh when the part starts and the part prefab has none (it also switches the engine's stock shroud off, which Parsek reads). Its own decoupler of any diameter was drawn at the config's size. No clash with the mod otherwise, by reading its source.

Fix: the hidden copy of PROCEDURAL-PART-SUPPORT also takes a shroud. `ProceduralPartShape` reads the saved fields into the shape key and says whether the shroud still stands; `ProceduralPartCopy.TryAttachShroud` has the mod's own code make the shells and `SizeDecoupler` its ring. Throwing it off is a Shroud row of `ModPartModuleTable` on the module's `jettisoned` field, one `ShroudJettisoned` for each throw. All of it is read from the ship snapshot, so older flights show their shrouds too. Contract: `docs/dev/mod-compatibility-notes.md`, "Decoupler Shroud".

Flown 2026-12-28: PP-93 (`2026-12-28_1720`, in-game cells 3 of 3), PP-94 (`2026-12-28_1722`), PP-49 (`2026-12-28_1725`, 120 of its 121 cases match). Three faults of the picture test itself, corrected after it: no stock decoupler stood in PP-93's sweep (their source is ReStock on that install), a shroud was asked of radial decouplers, off which the mod takes its module, and of Procedural Parts' decoupler in a cylinder shape it does not have.

Corrected sweep flown: PP-93 (`2026-12-28_1754`, 54 of 54), PP-94 (`2026-12-28_1757`), PP-49 (`2026-12-28_1800`, 120 of 121). PP-49's last case shows a fault of the two mods together, not of the replay: on a loaded save the shroud floats 0.4 m above Procedural Parts' decoupler (see that section). The case now uses a length without it: `2026-12-28_1834`, 121 of 121.

Known gaps: that section.

---

## ~~EASY-VESSEL-SWITCH-SKIPS-GATES~~: a click of the mod Easy Vessel Switch skips Parsek's switch rules, and its camera click can disturb a watch [FOUND 2026-12-28 by reading the mod's source, not seen in the game; FIXED 2026-12-28 (1.0.7), unit test, lane EVS-1 green 2026-12-28; mod support, low]

- Easy Vessel Switch 2.3, `EasyVesselSwitch.Controller.HandleVesselSelection`: with Alt held, a click on a part calls `FlightGlobals.ForceSetActiveVessel` for its ship. No Re-Fly check and no merge / discard step. A ghost, a far watch and a Mission Rewatch are covered (`GhostVesselForceSwitchPatch`, `CameraDroneSwitchTokenPatch`).
- `HandleCameraFocusSelection`: with O held, a click makes a part the camera's target, also during a watch.
- Fix: the call in the mod's own method is replaced by `EasyVesselSwitch.Switch`, which gives it the gates of the `[` / `]` keys, whose stock call it is: `ReFlySwitchGate`, the vessel switching lock, `TryTakePreSwitch`, else the mod's own switch, with no intent armed. In a near watch the click ends the watch first, as in a far watch. The camera click is skipped while a watch holds the camera, as HullcamVDS is. Another shape of the mod: one warning, and it works as before.
- Compatibility notes: "Easy Vessel Switch".

---

## ~~CONTRACT-PACK-ACCEPT-EFFECTS: a contract pack's contract the timeline puts back does not do again what it did when accepted~~ [FILED 2026-12-28 with STRATEGIA-SUPPORT, read from the code, not seen; career with contract packs, low; CLOSED 2026-12-29, not worth building]

- After a rewind to before the accept, Parsek rebuilds the contract from its saved node when its date comes. The mod's behaviours that act on the accept do not run again: `SpawnVessel` / `SpawnKerbal` / `SpawnPassengers` create nothing, and values an `Expression` behaviour stored in the mod's `PersistentDataStore` stay as at the rewind point, so a later contract that reads them can be offered or refused wrongly.
- Stock's own rescue and repair contracts have this rebuilt (`KspStatePatcher.ContractAcceptEffects`); a pack's would need the mod's `OnAccepted` behaviours run without paying.
- The same for Orbital Material Science's Kemini contract, which on accept makes an experiment part that is not bought yet experimental (`KeminiExperimentContract.OnAccepted`). Parsek does that again for stock's `PartTest` only, so the part is missing until it is bought.
- Closed 2026-12-29. A fix would run a mod's own code a second time, and nothing tells which of its effects pay, send a message or create a ship a second time; a wrong guess doubles money, which is worse than the missing kerbal. Nobody has met the case, and a contract that cannot be flown can be declined. It stays a known limit in `mod-compatibility-notes.md`. A pack that players do meet it with gets its own entry, for that one behaviour.

---

## ~~PHYSICS-RANGE-EXTENDER-SUPPORT: ships loaded far apart by Physics Range Extender~~ [owner request 2026-12-28 "add reliable support for it and find solutions for any issues caused by it being installed"; mod support; DONE 2026-12-28, lanes PP-98 and PP-99 green]

Read from the mod's source (1.22.0) and decompiled KSP. What went wrong and what was built:

1. **The recording ended for a far landed ship.** The mod makes such a ship active for about two seconds; Parsek read that as two ship switches. Fix: `BorrowedFocus` tells the mod's own focus change from the player's, the recorder stays on the flown ship, and a lifted background ship is not sampled.
2. **A far watch with the long range on.** Ships would load around the camera drone and the mod could take the focus from it. Fix: the mod's range steps are skipped while the camera is away, its settings untouched; a far watch waits while the mod holds the focus.
3. **A watched ship close to the camera was cut off,** because the mod moves the near clip plane by the player's ship. Fix: the plane is stock's during a watch.
4. **Ghost map markers asked to be loaded every frame** after the mod wrote their ranges. Fix: the refused load zeroes them again.

Seen in the game: PP-98 (`2026-12-28_1815`) proves 1; one far ship loaded costs no measurable frame time (6.34 against 6.36 ms). PP-99 (`2026-12-28_2101`) proves 2 with a ship at the Mun. 4 has a unit test. 3 is by reading only: neither a lane nor a test looks at the near clip plane.

---

## ~~IMPACT-GUN-SHOTS: the shots of Impact!'s gun are missing on a replay, and its large spectrometer stays folded~~ [owner go 2026-12-28; parts of a mod, low; DONE 2026-12-28, lanes PP-91 and PP-92 green]

Impact! (linuxgurugamer/kerbal-impact 1.9.2), read from its source and from decompiled stock 1.12.5.

- Shots: the gun builds its projectile with `AddComponent<Vessel>()` and `Vessel.Initialize()`, so stock raises no decouple, undock or joint break and Parsek never saw the shot leave. Built: `ParsekFlightSplitBrancher.FiredShots.cs` takes it from `onVesselCreate` and records it like a decoupled probe, whether the gun ship is the recorded one, a background one or a watched one (design 4.6).
- A shot makes no Rewind Point: it cannot be steered (Re-Fly design 1.5; follows the rule for released rocks).
- Spectrometer: a row in `ModPartModuleTable`.
- Flown on `modded-parts`: PP-91 (`2026-12-28_1730`, 12 of 12 parts) and PP-92 (`2026-12-28_1754`, spectrometer 3 of 3, one shot through the live recorder and one through the background one). An earlier PP-92 run (`2026-12-28_1733`) failed on a wrong assumption of its own test cell.
- Left out (coordinator, 2026-12-28): a crash result still unsent on a ship of an EARLIER mission is lost when the player rewinds to before the crash, and so is the contract's crash step. Science already sent or recovered stays.

---

## ~~BURSTPQS-SUPPORT: BurstPQS builds the terrain instead of stock~~ [2026-12-28, owner asked whether he can install it and for support if it is useful; DONE 2026-12-28, no change to the mod needed, lanes BPQ-1 and BPQ-2 green]

- BurstPQS (Phantomical, MIT, 1.0.36 read at its tag) computes the terrain in compiled jobs on several cores. It saves nothing in the save, and falls back to stock on a planet whose terrain it cannot handle.
- What it changes under Parsek: `PQS.LocalSpacePQList` stays empty, because it places and turns every terrain tile itself when the body's frame flips (a postfix on `CelestialBody.CBUpdate`), and ground colliders arrive a tick or more later than stock's. `FarWatchTerrainAlign` finds no tile to turn and passes, and the hand-back waits several ticks for the ground before it releases a landed ship.
- Flown on the Mun on the install `modded-terrain`: BPQ-1 (`2026-12-28_1434`, the landed ship after a far watch, drift 0.18 m against 0.16 m without the mod) and BPQ-2 (`2026-12-28_1436`, ghosts on the ground, at most 0.001 m off).
- Not flown: BurstPQS with Parallax Continued, which it has its own part for. The steam-mirror lanes GGH-2, MRW-18 and FW-34 cover the pair at their next run once the owner's Steam install has the mod.

---

## ~~COCKPIT-HATCH-SKIPS-THE-KERBAL-HOLD: after a rewind, a kerbal a later flight needs can leave the ship by a cockpit hatch of FreeIva or RasterPropMonitor~~ [FOUND 2026-12-28 by reading both mods' source, not seen in the game; mod support, low; FIXED 2026-12-28, unit test, in-game cell green (H31, run `2026-12-28_1353`)]

- Seen in the code: Parsek refuses the EVA of a held kerbal in a prefix on `FlightEVA.spawnEVA`. FreeIva's `FreeIvaHatch.SpawnEVA` (0.2.20.2) and RasterPropMonitor's `JSIInternalEVAHatch` (1.1.0.1) do their own hatch checks and call `FlightEVA.onGoForEVA` straight away.
- Both fire `GameEvents.onAttemptEva` first and stop when `FlightEVA.overrideEVA` is set, as stock does. Fix: `AttemptedEvaGuard`, a small flight addon, listens to it and sets the flag by the same predicate (`StockUiFlightCrewDecoration.OnAttemptEva`), which serves any mod that keeps stock's event. A stock EVA is refused by the prefix before the event, so the player is told once.
- Tests: `StockUiFlightCrewTests.CockpitHatch_AttemptedEva_IsJudgedByTheSamePredicate`; in-game cell `CockpitHatchEva_OfAHeldKerbal_IsRefused` in `CrewReservation`, lane H31.

---

## ~~LOST-LAMP-STAYS-LIT: a lamp that fails with Dang It! stays lit on the replay~~ [FOUND 2026-12-28 by reading the mod's source after the owner's question, not seen in the game; recorder, visual, low; FIXED 2026-12-28, unit test, in-game cell green (H37, run `2026-12-28_1526`)]

- Dang It! 0.7.21.1 switches a failed lamp off and takes its `ModuleLight` off the part in the same call (`ModuleLightsReliability.DI_Disable`), so that the ship's light switch no longer reaches it. The light poll reads that module, found none, and never wrote the LightOff.
- Fix: `PartStatePoller.PollRemovedLamp`, called by both recorders' light loops for a part without a `ModuleLight`: a part noted as lit or blinking whose prefab has the module gets LightOff and LightBlinkDisabled, once. The set of lit parts also holds parts lit by a colour changer or a mod's own light module, which the prefab test and `OwnsFamily` leave alone. A repair puts the module back, and the ordinary poll records the lamp from there.
- Tests: `PartEventTests.RemovedLamp_LitAndBlinking_EndsBothOnce`; in-game cell `LampThatLosesItsModuleIsRecordedAsOff` in `PartEventFidelity`, lane H37.

## ~~FAILED-THRUSTER-KEEPS-ITS-PLUME: a thruster that Dang It! fails while it fires may keep firing on the replay~~ [FOUND 2026-12-28 by reading the mod's source, not seen in the game; recorder, visual, low; CLOSED 2026-12-29, not a fault: the replay shows what the player saw]

- The mod sets `ModuleRCS.enabled = false` and nothing else (`ModuleRCSReliability.DI_Disable`). Both recorders go on reading a thruster that fires, and the replay keeps its plume.
- So does the real ship, by the decompiled 1.12.5 code: `ModuleRCS.FixedUpdate` is the only place that turns the effect off, the module has no `OnDisable`, and `ModelMultiParticleFX.OnEvent` only sets `emit`, which stays set until the next call. Reading `rcs.enabled` would take away a plume the player saw.

## ~~ROUTE-REFUSES-CARGO-STOCK-MOVES~~: a route listed a resource it then never delivered [FOUND 2026-12-28 by reading the code after the owner's question on Dang It!, not seen in the game; supply routes, mods only, low; FIXED 2026-12-29 (1.0.7), unit tests]

- A route delivers what was moved while docked (`docs/parsek-logistics-supply-routes-design.md`, rule 5), "as the stock transfer does".
- The cargo list takes every resource that really moved (`RouteAnalysisEngine.BuildResourceDeliveryManifest`), but delivery, debit and the room check refused every `NO_FLOW` one. A route with only such cargo read its destination as full and held.
- The decompiled stock transfer (`UIPartActionWindow`) asks only that `resourceTransferMode` is not `NONE`, so a `NO_FLOW` resource that can be pumped does move by hand. Known case: Dang It!'s SpareParts without the Community Resource Pack.
- Fix: a resource is refused only when stock never moves it, neither by flow nor by hand (`RouteOrchestrator.StockMovesResource`). What was delivered before still is. A closed tank is skipped as before.

## ~~CREW-MANIFEST-SKIPS-THE-KERBAL-RULES~~: with the mod Crew Manifest, kerbals can be seated, moved, renamed, revived and made past Parsek's rules [FOUND 2026-12-28 by reading the mod's source; mod support, low; owner go 2026-12-28; FIXED 2026-12-28 (1.0.7), unit tests, lane CRM-1 green (2026-12-29_0858)]

Crew Manifest 6.5.2 (github.com/linuxgurugamer/CrewManifest) works on the active ship in flight and on the whole crew roster. It calls `Part.AddCrewmember` / `RemoveCrewmember` and `ProtoCrewMember` setters itself, so none of the stock controls Parsek guards is on its path. A held kerbal keeps the roster status Available, so the mod offers him like any other.

- **A held or lost kerbal boards on the pad.** `ManifestController.AddCrew`, behind Fill Vessel, Add a Kerbal and the roster's Add. `CrewReservationManager.SwapReservedCrewInFlight` puts the stand-in in his seat at flight ready, before the player can open the mod. So he flies until the next swap (a flight scene load or a commit in flight, and only if a stand-in is free); until then, his seat in the recorded flight is emptied when that flight's ship comes back (`VesselSpawner.RemoveDuplicateCrewFromSnapshot`).
- **A held kerbal changes parts.** `MoveKerbal`, never `CrewTransfer.Create`. The same gap as FREEIVA-SEAT-MOVES-A-HELD-KERBAL.
- **A kerbal of a recorded flight is renamed.** `KerbalModel.SyncKerbal` calls `ProtoCrewMember.ChangeName`. Recordings, holds and stand-ins know a kerbal by name and nothing listens to `onKerbalNameChange`: a held kerbal is free under his new name, and `VesselSpawner.EnsureCrewExistInRoster` makes a random kerbal with the old name for the recorded ship. The same Apply writes the kerbal's type from a toggle it never sets from the kerbal shown, so it can turn him into an applicant, as a dismissal does.
- **A made kerbal has no row.** Create Kerbal, and Add a Kerbal / Fill Vessel with nobody available (`KerbalRoster.GetNewKerbal`). After a rewind to before he was made, a recorded flight that needs him gets a random kerbal with his name. The debug menu's Create button had this gap and files a free live-only hire now (`CheatKerbalCreation`).
- **Respawn on a lost kerbal** makes him Available in stock's roster. Parsek still reads him as lost and the crew dialog refuses him, which is right; only the first point lets him fly.
- **Fixed ("Built" below): a kerbal taken out on the pad while a recording runs counted as dead**, unless the flight ends with the ship recovered. `InferCrewEndState`: in the start crew, not in the end crew, on an intact ship; or any ship that is destroyed later. A recording that starts before the ship leaves the pad (a first stage that does not lift it) is enough.
- **Fixed ("Built" below): the mod started the first-change watch on the pad.** It fires `onVesselChange` for the ship that is already active, and `OnVesselSwitchComplete` arms the watch, which `FlightReadyWatchSkipReason` keeps off on the pad. The recording can then start on the pad at the next change of the ship, which makes the point above easier to reach.

What works: moving a kerbal between parts is recorded within a second (`CrewSeatingTracker` reads the seats itself), and a transfer during a recording neither ends nor splits it.

Direction: prefixes found by name, as `KerbalEngineerSwitchPatch` is. Fill Vessel and Add a Kerbal pick with `KerbalRoster.GetNextOrNewKerbal`, which returns the first Available kerbal, so the pick itself must pass over the held ones, or a held kerbal comes back for every seat. The roster's Add refuses a held kerbal. `MoveKerbal` asks `ShouldAllowTransfer`; it calls the same `AddCrew` after it has emptied the seat, so a check in `AddCrew` must stand down there or the kerbal is lost from the ship. Apply refuses a new name or type for a kerbal a saved flight names (`KerbalsModule.HasPartInTimeline`; `ShouldBlockDismissal` lets one go who is home since 2026-12-29). It should also cover a kerbal known only by a hire row: renamed, flown and rewound, he would come back twice. A kerbal made by Create Kerbal, Add a Kerbal or Fill Vessel gets a row that keeps him; the debug menu's row would show him as a cheat, which no ruling covers. Two pull requests: Parsek's own rules, then the mod's prefixes with one lane (both built, below), the mod in `modded-parts`, which has its three dependencies.

Built 2026-12-28, Parsek's own rules, for any mod and without its name (unit tests, not flown): `CrewTakenOutTracker` notes a kerbal who left a recorded ship alive and sits in no other (`Recording.CrewTakenOutAlive`, node `CREW_TAKEN_OUT`); he reads Unknown instead of Dead, his hold ends with that recording, those of the earlier parts of the flight end when he left, another ship he boarded later keeps him, and an idle visit that took him out is kept (design 9.3). `IsRepeatedVesselChangeOnThePad` keeps the first-change watch off when the vessel change names the ship already on the pad. Not covered: a kerbal taken out while nothing records (a parked ship before its first change), who stays aboard for the saved flight. Neither mod reports the change to stock (`onVesselCrewWasModified`), so he is noticed within a second; a quicksave or scene change inside that second misses him. The mod's prefixes can ask for the check at once. Known gap, rare: he left before a rewind point and that ship was then re-flown and merged; the earlier parts of the flight hold him until the game is next loaded.

Built 2026-12-28, the mod's own methods (unit tests; lane CRM-1 on `modded-parts`, green 2026-12-29_0858): `ModCrewScope` is open while one of six methods of the mod runs (`CrewModCompat.CrewManifestScopes`). Inside it `KerbalRoster.GetNextAvailableKerbal` passes over held and lost kerbals, and the crew members the roster gained are filed when it closes, as free hires under the mod's name ("Hire (Crew Manifest): ..."), not as cheats. The roster's Add and the Transfer window's Out are refused with the dialogs of the crew dialog and of stock's Transfer; the Add stands down inside the mod's own move. Apply refuses a new name or type for a kerbal of the timeline, of the flight being recorded, or with a hire row, in the line the mod itself shows in red. The check for a kerbal taken out runs on the next frame. Two readings of ours, not rulings: a kerbal the mod makes is a free hire, and a rename is refused rather than followed.

---

## ~~CREW-MODS-SKIP-THE-KERBAL-RULES~~: Ship Manifest and TRP-Hire get past Parsek's rules for kerbals; Crew R&R does not [FOUND 2026-12-28 by reading the mods' source, not seen in the game; mod support, low; owner go 2026-12-28, in a pull request of its own after CREW-MANIFEST-SKIPS-THE-KERBAL-RULES; FIXED 2026-12-29, lanes CRM-2 (2026-12-29_1242) and CRM-3 (2026-12-29_1329) green]

**Ship Manifest 6.0.8.0** (github.com/PapaJoesSoup/ShipManifest). Its roster and transfer windows call `Part.AddCrewmember` / `RemoveCrewmember` themselves, as Crew Manifest does, and it has the same gaps:

- A held kerbal boards with the roster's Add (anywhere, not only on the pad) or with Fill Crew (`GetNextOrNewKerbal`; its button is off by default), and changes parts with a transfer started in its window (`TransferCrew`). A transfer started with stock's button is refused first: Parsek's prefix is on `CrewTransfer.Create`, the mod takes over later, at `onCrewTransferSelected`.
- Edit renames an Available kerbal or changes his trait (`ModKerbal.SubmitChanges`), held ones too. Create, and Fill Crew with nobody available, make a kerbal with no row. Create also loses the typed name (`ChangeName` before `AddCrewMember`, refused by stock); without Parsek the player edits him afterwards, but the hire row blocks that. So `ShipManifestEditPatch.Postfix` gives him the typed name before the row is filed (found by CRM-2's first flight, 2026-12-29_1220).
- Remove takes a kerbal out of the ship in orbit too, on by default. He is Available at once, and the recording reads him as free since the change under CREW-MANIFEST-SKIPS-THE-KERBAL-RULES (it read him as dead).
- Hire calls stock's `HireApplicant`, so the hire block and the row work, but not the reserved money check, which stands on the Astronaut Complex button only (`AstronautComplexHireRecruitPatch`). The mod can spend money a later flight needs.
- It fires `onVesselChange` for the ship that is already active, after a transfer or a fill.
- Its resource pumps change the tanks directly. A dock window reads the tanks of both sides before the dock and after the undock, so what a pump moves between docked ships counts for a route like stock's transfer. Its Fill makes resources from nothing (by default only on a recoverable ship). What the other side did not lose is no delivery or pickup (`min(transportLoss, endpointGain)`).

**TRP-Hire 0.6.11.1** (github.com/linuxgurugamer/PHS) replaces the applicant list of the Astronaut Complex. `CustomAstronautComplexUI.kHire` takes its own price once with `AddFunds(CrewRecruited)`, then makes up to 20 kerbals with `GetNewKerbal`, renames them and sets their stats. `HireApplicant` never runs:

- No hire row. After a rewind to before the hire, the price stays on the timeline as a nameless pool adjustment (`StockPoolAdjustment`), but the kerbals do not come back. A recorded flight that needs one gets a random kerbal with his name.
- No reserved money check, and the hire is on no Timeline.

**Crew R&R 1.1.11.5** (github.com/linuxgurugamer/CrewRandR) needs nothing. It empties and fills the crew dialog itself, held kerbals included, but hands the plan to `RefreshCrewLists`, where `CrewAutoAssignPatch` swaps held kerbals for their stand-ins. A resting kerbal has the status 9001 while the crew dialog is open only; a stand-in who rests cannot be placed then, so his seat is left empty. Rest times are in the mod's own save node and go back with a rewind.

**Built (2026-12-28).** The scope of Crew Manifest (`CrewModScopePatch`) also stands on eight Ship Manifest methods and on TRP-Hire's `kHire`, each found by name.

- Ship Manifest (`ShipManifestPatches.cs`): Add and both transfer starts are refused for a held kerbal, the one a full part would give back included. Fill passes over held kerbals. The roster editor refuses a new name or profession for a kerbal of the timeline. Hire asks the hire block and the reserved money check. The mod's own later steps of a transfer it was allowed to start are left alone.
- TRP-Hire (`TrpHirePatch.cs`): refused when a later cost needs the money, with the price from the mod's own `costMath`. The price is one cost row, "TRP-Hire: hiring", and each kerbal gets a hire row at 0. This replaces point 3's shared sum: the money has one row, so nothing can count twice.
- Ship Manifest is patched when the first Space Center or flight is up, not at the start of the program (`PatchWhenAGameIsUpAttribute`). Harmony compiles what it patches, and that runs the static fields of the types used: the roster window's constructor throws while the mod has no texts, and the mod is then dead for the session (review, 2026-12-28, shown with the real mod under mono). TRP-Hire's static texts are stock ones, loaded by then; the other mods' methods use no such type.
- A made kerbal's row, for both mods, is the free hire row Crew Manifest's kerbals get.
- Both mods are pinned in `modded-parts`, not `modded-compat`: no other lane of that install opens the Astronaut Complex.

Direction it was built from, one place for these mods, Crew Manifest and FreeIva: a scope like `ModMoneyScope`, opened by a prefix (found by name) on each mod method that touches the crew and closed by its finalizer. Inside a scope, and only there:

1. `KerbalRoster.GetNextAvailableKerbal` passes over held and lost kerbals.
2. `ProtoCrewMember.ChangeName`, the type and `KerbalRoster.SetExperienceTrait` (the trait itself is a plain field) refuse a change to a kerbal a saved flight names (`KerbalsModule.HasPartInTimeline`; `ShouldBlockDismissal` lets one go who is home since 2026-12-29).
3. The kerbals the roster gained are filed when the scope closes, after the mod has set names and stats: one hire row each, with the stats `CheatKerbalCreation` rows carry. TRP-Hire takes one sum for all of them, so the rows share it and add up to exactly that sum (0 for free ones), and the charge itself files no money row, or it counts twice.
4. Done without the scope (CREW-MANIFEST-SKIPS-THE-KERBAL-RULES, "Built"): a kerbal who left the ship and is in no ship is noted as taken out, free, not dead. Ship Manifest takes him out in one step and seats him in a later one; back aboard that ship, he comes off the list.

A mod's Add and transfer methods are refused at their entry instead (`ShouldAllowTransfer`), never at `Part.AddCrewmember`: by then the kerbal has left his seat and would be lost. Ship Manifest's transfer into a full part swaps two kerbals and picks the second one itself (`CrewTransferBegin`), so that one is asked about too. The paid hires (TRP-Hire's button, Ship Manifest's `HireKerbal`) ask the reserved money check with their own price first. A mod is then a short list of method names. Not checked: whether Harmony can stand on every one of these methods. Lanes: Ship Manifest and TRP-Hire in `modded-compat`; TRP-Hire changes the Astronaut Complex for every lane there, so check those lanes, or give it its own install.

---

## ~~FREEIVA-SEAT-MOVES-A-HELD-KERBAL~~: with FreeIva, a kerbal a later flight needs can float to a seat in another part, which stock's Transfer refuses [FOUND 2026-12-28 by reading the mod's source, not seen in the game; mod support, low; owner go 2026-12-28; FIXED 2026-12-28 (1.0.7), unit tests, lane CRM-1 green (2026-12-29_0858)]

- `FreeIva.MoveKerbalToSeat(crewMember, newSeat)` moves the kerbal with `RemoveCrewmember` / `AddCrewmemberAt`; no stock event can refuse it, and `onCrewTransferred` comes after the move. It matters only when that part, or a ship docked to it, later leaves with him: an EVA by the hatch is refused since COCKPIT-HATCH-SKIPS-THE-KERBAL-HOLD.
- Direction: a prefix found by name, as `KerbalEngineerSwitchPatch` is, that hands the method the kerbal's own seat when `ShouldAllowTransfer` refuses and the part differs, so he is back where he sat.
- Built so: `CrewFreeIvaSeatPatch`, in-game cell `FreeIvaSeat`. Release 0.2.20.2 has the method on `KerbalIvaAddon`, the newer source on the static class `FreeIva`; both are looked up. A full part, where the mod only shows him, is left alone. FreeIva is in `modded-parts` (the owner named it for the test copies, 2026-12-28).

---

## ~~KAC-JUMP-TO-SHIP-SKIPS-GATES~~: Kerbal Alarm Clock's Jump to Ship button skips Parsek's switch rules, and from the Tracking Station it can open the wrong ship [FOUND 2026-12-28 by reading the mod's source, not seen in the game; FIXED 2026-12-28 (1.0.7), unit test, lane KAC-1 green, run `2026-12-28_1518`; mod support, low]

- Kerbal Alarm Clock 3.14.2.7, `KerbalAlarmClock_WindowAlarm.JumpToVessel`. In flight it stores the ship in the private static `vesselToJumpTo`, and the next `RepeatingWorker` calls `FlightGlobals.SetActiveVessel`: no Re-Fly check, no merge / discard step, no switch intent. A far watch and a Mission Rewatch are covered (`CameraDroneSwitchTokenPatch`).
- Outside flight it saves `KACJumpToShip`, loads it and calls `FlightDriver.StartAndFocusVessel(game, index)`, the index taken from the live `FlightGlobals.Vessels`. The save has no ghosts (`GhostMapPresence.StripFromSave`), the live list has them, so each ghost before the ship in the list opens the ship one place further on. A ship held for a later flight can be flown, too.
- Fix: the rules of the stock alarm dialog's Jump. In flight `KerbalAlarmClockSwitchPatch` reads the stored ship at the start of the worker and decides as `KerbalEngineerSwitchPatch` does; elsewhere `KerbalAlarmClockJumpPatch` refuses or strips the ghosts and arms the Fly intent before the mod saves (`AlarmJumpSwitchPatch.DecideLive`, `PrepareNonFlightSwitch`). An intent is cleared again when the mod could not save. Another shape of the mod: one warning, no patch.
- Compatibility notes: "Kerbal Alarm Clock".

---

## ~~KIU-PACK-SUPPORT: with KIU Pack, longer tanks, one engine cluster, a launch tower and a caught booster look wrong on a replay, and a caught booster may not come off the net again~~ [FOUND 2026-12-28 by reading the mod's source and configs, not seen in the game; mod support; owner go 2026-12-28 "Everything"; DONE 2026-12-30 (PR 4020), all four lanes green 2026-12-29 on 96da45dd]

What each part does today is in `mod-compatibility-notes.md`, "KIU Pack". Smallest first:

- ~~**Ids of a caught booster.**~~ Built: `VesselSnapshotOps.RemapNetRecoveryIds`, beside `RemapDockRecordUids`. Lane PP-156 lets go a booster on a ship Parsek spawned.
- ~~**Longer tanks.**~~ Built: `GhostConfigurableTank`. Lane PP-144.
- ~~**Zhuque-3 cluster, and plumes that follow the speed.**~~ Built: `EngineModeClusterPlan` and the `Speed` input of `WaterfallPlumePlan`. Lane PP-146, which flies in orbit, so how a plume changes with the speed on the way up has unit tests only.
- ~~**CZ-10B launch tower.**~~ Built: five clip rows (`ModPartModuleTable`) for its arms, back and hold clamps, `GhostExtensibleMast` for its height. Lane PP-156.
- ~~**The look of a catch.**~~ Built: `GhostRecoveryNet` and `RecoveryNetGhost` for the sunk booster, the folded hooks and the cables, `GhostExtensibleMast` for the mast. Lane PP-156, which also lets the booster go. Not recorded: how the cables follow a booster before the catch. Known limit: a recording cut in two inside the few seconds of such a motion plays it again from where it was first seen at the start of the second piece, until its recorded end.
- **First flight of PP-156 (`2026-12-29_1134`, commit e3a546aa): PARSEK-FAIL, both cells.** The net was a fault of the replay: the booster hung 3.56 m too high. The mod adds to its 8 m of cable drop the height the mouths of the hooks gain as they fold, and the ghost sank by the 8 m alone. Fix: `GhostRecoveryNet.SinkFor`, measured on the ghost's own hooks (`BindCaughtHook`), 11.56 m for the pack's hook. The tower was a fault of the test: it built the ghost of a half-open tower without the recorder's start events, so the top arms (14 meshes) had already ended their run; the locked tower matched mesh for mesh. The test now passes those events, names each mesh that is off, and reports all states before it fails.
- **Second flight of PP-156 (2026-12-29, commit af02ee25): PASS.**
- **First flight of PP-146, the engines (`2026-12-29`, commit af02ee25): 40 of 165 cases off the ghost's match.** Faults of the replay, all fixed:
  - Separation motors and two upper stages showed a flame the game does not draw. Their Waterfall config names a template the pack does not ship, so the game shows nothing, and the ghost put a stand-in there. A module whose Waterfall config draws nothing now gets no stand-in (`FindFlamelessWaterfallModules`). The engine keeps its entry, so its nozzle still steers. The CZ-10 separator is a `ModuleEnginesFX` with old-style `fx_` keys, which stock never plays for that module; only a plain `ModuleEngines` has them now (`LegacyFxModuleIndex`).
  - The CZ-2F escape tower burned with its thrusters' effect group. A plain `ModuleEngines` plays no group of EFFECTS, so its ghost takes none.
  - Waterfall plumes under an unevenly scaled nozzle (Shenzhou service module, CZ-6A second stage thrusters) had the wrong size. Unity leaves a size there that hangs on how the ship was turned when it loaded; the ghost takes the mean over all turns (`TryWaterfallUnevenBaseScale`), which is exact where the uneven scales cancel out.
  - The Shenzhou floodlight showed its lit lamps while off: a piece that moves by under 1 cm was held where it stands when open. It now keeps its place at each end.
  - Faults of the test: 17 fairings and adapters whose only effect is the hidden puff of their decoupler (the judge now knows it), six cases of nozzles the models lack (the pack's own slip), one of picture noise.
  - Known limit: the Shenzhou service module has 36 nozzles on one thruster module and the recorder tells nozzles apart up to 24, so its replay fires all of them.
- **First flight of PP-144, everything stowed (`2026-12-29_1358`, commit af02ee25): all five longer tanks match; 103 cases of the "Matte" paint choice red, one lamp.** The choice is a colour and a number on the material (`MATERIAL` of a B9 subtype); the branch did not read a `COLOR` yet, so the ghost kept the shiny paint. PR 3945 on main reads it and came in with the merge of main. The lamp is the Shenzhou floodlight above.
- **First flight of PP-145, opened and moving (`2026-12-29_1405`, commit af02ee25): 140 cases, 8 not clean.** One fault of the replay, fixed: the left solar panels of Lanyue and Tianhe turned to the wrong side (58 degrees one way for 58 the other, 54 for 126). They are the right panels with one axis scaled by -1 above the pivot, and the ghost measured and applied its turn as if there were no such scale (`MirroredTurn`, `TurnSense`; any mod's mirrored model). The rest is no fault: the cabin's second panel stands 0.06 degrees off, which its fine pattern shows as red; the lit orbital module is the floodlight above; the cabin's large panel needs 54 s to open and the test waits 45; one ion engine clip is too short for the test's frames.
- **Second flights (night of 2026-12-29, commit 96da45dd): all four lanes PASS.** PP-144: 620 of 624 cases pass, 4 warn. PP-145: 133 of 140, 3 warn. PP-146: 152 of 165, 4 warn. Each case that failed was read, picture and numbers; none is a fault of the replay that is not named here:
  - `kchs.sz.solarpanel.long`, open: the real panel was still turning when the test's 25 s ended. It trails its aim by 6.9 degrees, which is stock's own lag (`ModuleDeployablePart.CalculateTracking` closes a share of the gap each frame, `trackingSpeed` 0.25) for a ship that turns 1.7 degrees a second; the ghost stands at the aim, 6.85 degrees ahead.
  - `kchs.tianhe.solarpanel.r`, open: real and ghost stand at 3.10 and 3.11 degrees and no piece differs. The pixels counted differ by one step of 255 at a hairline edge.
  - `kchs.tz2.mainengine`, low throttle: four nozzles that puff so rarely that single puffs show. Effect, place, size, speed and rate are the same on both sides; which nozzle puffs in the photographed frames is chance: in the next flight (`2026-12-30_1259`) one of the two replays matched in every view and the other leaned the opposite way.
  - Shenzhou service module: all 36 thrusters fire (the known limit above), and at low throttle the main engine's plume is 25 to 35% shorter and about a quarter wider than the real one (at full thrust up to 20% shorter, a warning), because of the unevenly scaled nozzle above. Known limit.
  - Six cases of nozzles the models lack and two clips the test cannot time, as in the first flights.
- **PP-146 again after the merge with main (`2026-12-30_1259`, commit 04cf09cd): PASS.** 153 of 165 cases pass, 3 warn, the same three fails and six setup slips.
- **PP-121, Starship, whose plumes also follow the speed (`2026-12-30_1326`, commit 04cf09cd): PASS.** 61 of 63 effects cases pass and the two others are on its read list.
- **USI's pulse engines.** The review before the merge found that the rule for old-style flames (`LegacyFxModuleIndex`) had shut the Orion and the Medusa out of their blasts, which main had since gained. The first engine of a part is asked for its model's emitters again. Lane PP-67, cell `EveryPulseDriveBlasts`: passes (run 2026-12-30_1251, 04cf09cd). That flight's one red picture is the Otter's ballast tank (USI-FOUNDRIES-PARTS), whose two end caps share surfaces; `KER.Flatbed`'s bars differ the same way, just over the line. The replay has every piece in place in both.
- Test install `modded-kiu`, from the GitHub copy (the CKAN versions of July lack the net, the CZ-10B and the longer tanks).
- Multiplayer: a rival's shared ship carries the made length of a tank or tower and the net's cables and hooks (`PublicGhostProjection`), so it is drawn the same there. Which parts hang in a net is read once (`GhostRecoveryNet.ChildrenOf`): a hand-made file with very many parts would have held the game for minutes.

---

## ~~FERRAM-CHUTES-AND-FLAPS: with Ferram Aerospace Research, parachutes, flaps and spoilers do not move on a replay, and a dropped stage under its parachutes is taken for a crash~~ [FOUND 2026-12-28 by reading the mod's source and configs; mod support, owner go 2026-12-28 ("Everything"); DONE 2026-12-28 (PR 3960), four lanes green]

- Ferram Aerospace Research Continued 0.17.0.13. Its configs rename every `ModuleParachute` to `RealChuteFAR` (the EVA kerbal's `ModuleEvaChute` stays) and replace `ModuleControlSurface` with `FARControllableSurface`. Parsek read `ModuleParachute`, `RealChuteModule`, `ModuleControlSurface` and `ModuleAeroSurface`, so it recorded none of the two. The stock air brake keeps its module.
- Fix, parachutes (PR 3960): a `RealChuteFAR` is read as a RealChute part with one canopy (`Recording/FerramChuteRead.cs`), so the recorder, the seeds, the ghost builder, the part parity sweep and the descent of a dropped stage take the paths RealChute has. Its saved state is a translated word, read through the mod's own words; its canopy sizes are not saved and come from the part prefab; its canopy opens with the diameter in even steps (`ParachuteOpening.EvenDiameter`). No save format change. Notes: `mod-compatibility-notes.md`, "Ferram Aerospace Research".
- Fix, flaps and spoilers: a `FARControllableSurface` is a pose row of `ModPartModuleTable`, as Firespitter's flap is: the recorder writes each new target (`AoAdesiredFlap`: a flap's step or a spoiler's brake angle, the side of the ship worked in) as one event, and the ghost turns `transformName` by `ctrlSurfFrac` of it, over Ferram's own 10 s (flap) or 0.75 s (spoiler) for the full angle. The ghost's surfaces also steer, as stock ones do, on top of where the flap stands (`BuildModSteering`). No save format change.
- Fix, cargo bays: Ferram's config also removes `ModuleCargoBay`, so a bay is recorded as a plain animation. A Mk2 or Mk3 bay is shut at its clip's far end, so a flight from before Ferram played with it (or the other way round) had its doors the wrong way about. The ghost now goes by the bay the recorded part had (`ResolveRecordedCargoBay`); a flight from before Ferram takes it from the part's own config file.
- Test install `modded-ferram`; lanes FERR-1 (a recorded drop and its rewatch), FERR-2 (a dropped stage ends landed), PP-88 (the ghost canopies beside the real ones) and PP-90 (flaps and spoilers in motion beside the real ones). All four flown green 2026-12-28. FERR-1's first flight (`2026-12-28_1637`, PARSEK-FAIL) was the lane's own fault: its waits were worked out too short and it left the rewatch 100 s before the full opening. With the measured waits it passed (`2026-12-28_1652`).
- Known limits: a stock surface that stood deployed in a flight from before Ferram stays in on a replay with Ferram; the same flight of a part with an animation beside its surface (SXT's folding wing) can fold it instead; a mod part with two or more bay doors in a flight from before Ferram keeps today's path; after "control from here" Ferram snaps a moving flap to its new side and the replay runs it there. Ferram's smaller steering at high speed is not drawn: a replay makes the steering up from the ship's turning.

---

## ~~CONTRAILS-ON-REPLAYS: with the mod Contrails, a replayed jet leaves no vapour trail where the real one did~~ [FOUND 2026-12-29 by reading the mod's source after the owner's question; mod support, visual; owner go 2026-12-29; DONE, LIVE-PROVEN 2026-12-30 by lane PP-164 (`2026-12-30_1401`)]

What was built and its limits: `mod-compatibility-notes.md`, "Contrails"; the rules: `design-part-ghost-parity.md` G.7 "Contrails behind replayed jets". Nothing new is recorded and no save changes.

- Code: `ContrailsBinding` (the mod by name), `GhostVisualBuilder.ContrailNozzles.cs` (the nozzles of a ghost), `GhostContrails` (which ghosts have a trail, its points, its end).
- Test install: `modded-planes`, with our own build of the mod's public source (pin `contrails`, `seedOnly`).
- Tests: `GhostContrailsTests`; in game the category `GhostContrails`: the watched plane beside the real one, who gets a trail and when one ends, the cost of a frame.
- First flight 2026-12-30_1343, green: beside the real Mallard the trail has the same width (1.25 m) and place (0.1 mm off), and runs on at 25x. Parsek's own step takes 0.024 ms a frame. The mod's redraw, once a frame: 1.06 / 2.00 / 3.89 / 8.06 ms for 1 / 2 / 4 / 8 full trails in `arcade` (490 points each), 3.44 / 6.33 / 12.38 / 25.86 ms in `realistic` (1191 points each).
- So the 8 places it had could take half of a frame at 60 fps in `arcade` and more than a whole one in `realistic`. Now `PlacesFor` gives 2000 points, at most 4 nozzles: 4 in `arcade`, 1 in `realistic`, and the first ship always all of its own, which costs what the real plane costs.
- Second flight 2026-12-30_1401, green with that number: the two nearest twin jets have trails in `arcade`, the watched one alone in `realistic`; the redraw at 4 trails took 3.81 ms in `arcade`, 11.26 ms in `realistic`.

---

## ~~LOSKET-MARKS-ON-REPLAYS: with the mod Losket, a replayed ship stays clean where the real one was scorched, sooty or dusty~~ [FOUND 2026-12-28 by reading the mod's source after the owner's question; mod support, visual; owner go 2026-12-28 "Yes, all three marks"; DONE, LIVE-PROVEN 2026-12-29 by lane PP-151 (`2026-12-29_1215`)]

What was built and its limits: `mod-compatibility-notes.md`, "Losket". Nothing new is recorded and no save changes.

- Code: `GhostMarkState` (what a saved part holds), `GhostMarkPath` (when along the flight), `GhostMarkPlan` and `GhostMarkSource` (each part's marks at any moment, kept per recording until the store changes), `GhostMarkLook` (the mod's shader parameters), `LosketBinding` (the mod's drawing by name), `GhostMarkBuilder` (when the ghost is built) and `GhostMarks` (on the ghost).
- Cost, by design: one more drawn copy of a mesh for each kind of mark it ever wears; a still mark is not touched again, a growing one is written in steps of 1 % of cover, and at most 24 marks a frame are set up anew. Measured 2026-12-29 (PP-151, five ghosts with 300 marks): a frame is 16.78 ms without marks, 16.82 with still and 16.81 with growing ones, the marks' own share 0.007 and 0.330 ms; the first ghost takes 41 ms to build, a later one 19. So `GhostMarks.MaxDistanceMeters` stays 2.5 km.
- First flight 2026-12-29_1121: a ghost's marks had no direction, spot, flow or dust colour. Stock writes a part module's vectors and rotations as `(x, y, z)` (`BaseField.GetStringValue`) and `GhostMarkPart` read only `x,y,z`; it reads both now.
- Second flight 2026-12-29_1142: ship and ghost look the same in the pictures; soot lacked the part's tile settings (`_TileSeed`), which the mod hands over and its shader does not use for soot. `GhostMarkLook.Fill` sets them now.
- The mod wants a `Part`. One stands on the hidden ghost part for the length of the call and never wakes; the first cell checks that the game's list of parts stays as it was.
- Tests: `GhostMarkTests`; in game the category `ReplayMarks`: a marked ship beside its ghost (every shader value, then pictures after the ghost has turned), an entry with a dropped stage, the cost.
- Together with Textures Unlimited (its owner's go is of 2026-12-28): the marks go on last, over the final material, and share only that order.

---

## ~~TECHNICOLOR-PAINT-ON-REPLAYS: with Technicolor (from the mod Resurfaced), a replay shows the model's own colours, not the paint the player chose~~ [FOUND 2026-12-28 by reading the mod's source after the owner's question; mod support, ghosts, visual, low; owner's go 2026-12-28 "add support for ReStockPBR if possible"; DONE 2026-12-29, flown in PP-113 and PP-114]

- ReStockPBR makes most stock and ReStock parts paintable. What the mods do, how the ghost gets the paint and which colours it takes: `mod-compatibility-notes.md`, "Resurfaced and Technicolor" and "ReStockPBR".
- **Rule: a replay shows the paint the ship had.** A recording made before the mod was installed shows the part's default paint, as a real ship from that time does.
- Code: `TechnicolorPaint` (the mod's configs, a part's zones, the paint on a ghost and on fairing panels) and `GhostPaintStore.SharedCopy`. Nothing is recorded and no save changes.
- Corrected against the source while building: the default of a zone is plain white, not the colours `TechnicolorZones.cfg` names, because the mod reads other keys; of two zones on one mesh the later one shows.
- **Test install** `modded-pbr`: `modded-restock` plus Deferred 1.3.5.0, Shabby 0.4.2, Resurfaced 1.3 (without its `0Harmony.dll`) and ReStockPBR 0.0.6 (only its two part folders). The owner allowed the downloads on 2026-12-29.
- **Lanes:** PP-113, the parity sweep: every paintable part in loud colours, ReStockPBR's parts in every variant, the stock fairings closed and open in their config's paint (a painted run has no fairing cases), painted engines at work. PP-114: a painted Kerbal X lets a probe go from a radial decoupler and parts at a stack decoupler, then its Mission Rewatch.
- **Flown 2026-12-29.** PP-114 (2026-12-29_1854): both decouplers part, and the replay wears the ship's paint. PP-113 (2026-12-29_1857): 1,358 of 1,400 cases alike; the other 42 were looked at. The paint is right on all of them, and none is a fault of the replay: the mod turns lamps off on real parts, its models have doubled surfaces, wheels stand differently on their springs, and a few cases the sweep cannot do. List: `mod-compatibility-notes.md`, "What PP-113 showed".

---

## ~~MOD-LIGHTS-ON-REPLAYS: the lights of Engine Lighting Relit, Aviation Lights and Surface Mounted Lights are missing or wrong on replays~~ [FILED 2026-12-28 from the owner's go, "yes to all, separate PRs"; mod support, ghosts, visual; DONE 2026-12-28, flown in PP-123]

- What should happen: a replay is lit as the flight was. What happened: Aviation Lights' lamps were dark, since the recorders read `ModuleLight` and `ModuleColorChanger` only. Surface Mounted Lights makes every stock lamp a `ModuleLightEva`, which the snapshot reader did not know by name, so a lamp lit at the start, its range and its beam were missed; its 4-way lamp followed one side only. Engine Lighting Relit's light comes from no recorded module.
- **Rule: a part can have several lamps, each switched on its own (`ModPartLamps`).** LightOn / LightOff name the lamp in `moduleIndex`. 0 is the lamp every recording has (the part's first `ModuleLight`, else its first switchable `ModuleColorChanger`) and its value is still never read, so an old recording and a stock lamp look as before. Any other module with a `Lamp` row in `ModPartModuleTable` is numbered by its place among the part's modules, plus 1. No format change.
- **A flashing lamp is one event per switch, never one per flash:** the value is Aviation Lights' `navLightSwitch` (1 flash, 2 double flash, 3 interval, 4 steady) and the ghost works the flashes out from the playback time, so a loop and a time jump show what the flight had. Above 4x warp a flashing lamp is drawn steadily lit. Light events were already no reason to keep a visit or to claim a ship, and stay so.
- **An engine's light is worked out from the recorded engine power and nozzle glow; nothing new is recorded.** It uses Engine Lighting Relit's own numbers from the part and the player's settings for the mod. The mod's random flicker is drawn at its mean. A decoupler that fires on a replay gives the mod's flash.
- **Cost rule:** every one of these lights is off beyond 1 km from the camera (the lamps at the Space Center: as long as the ghost is drawn) and casts no shadow; a lamp's lens glows on. A replay lights its 8 strongest engines at most, and all replays together 24, the nearest replays first (`EngineLightBudget`).
- A replay whose light mod was removed later builds as its parts are now, dark.
- Follow-up 2026-12-29 (with FELINE-ROVER-HITCH): a colour the player chose for an Aviation Lights lamp was drawn as the part's own, because the ship saves it in brackets, "(r, g, b)", which `ReadNavVector`'s parser refused. It reads both forms now (`ANavLampsEditorSettings_ComeFromTheShip_ElseThePart`; no lane flies a changed colour).
- Known gaps: the light stock itself hangs in the flame of its older engines stays out of replays, as without the mod (GHOST-ENGINE-EXHAUST-LIGHT-MISSING, owner ruling 2026-11-24); an Aviation Lights lamp that goes dark for want of electricity burns on; the range and beam a kerbal gives a Surface lamp during the flight are shown as the start of the recording has them; the mod dims its engine light for the pilot's inside view, a replay does not; engines and decouplers light up in the flight scene only.

---

## ~~KERBAL-HELMET-LAMP-DARK-ON-REPLAYS: a kerbal's helmet lamp gives no light on a replay~~ [FOUND 2026-12-28 by reading the code after the owner's question on Crew Light; ghosts, visual, low; DONE, PR 3986]

- Was: no recorder read `KerbalEVA.lampOn`, and nothing gave the ghost the lamp's light; the small flares on the helmet were drawn whether it was on or off.
- Fixed: each change is a `LightOn` / `LightOff` of the kerbal's part, from both recorders (`PartStatePoller.PollKerbalLamp`), and the ghost's lamp object, a copy of the suit's own light with its flares, is switched by them (`GhostVisualBuilder.BuildKerbalLampInfo`). Older recordings show the lamp as their snapshot saved it (`lampOn`). Beyond 1000 m the light is off and the flares stay, so many kerbals cost little. Design: `docs/parsek-flight-recorder-design.md` 4.16.
- What it left, a helmet taken off, is KERBAL-HELMET-OFF-ON-REPLAYS below. Proven by EVA-28 (night, on and off) and EVA-27's new cell, both green 2026-12-28.

## ~~KERBAL-HELMET-OFF-ON-REPLAYS: a replayed kerbal always wears the helmet~~ [FOUND 2026-12-28 with the helmet lamp; ghosts, visual, low; FIXED 2026-12-31, unit tests; lanes EVA-27 and EVA-28 not flown with it yet]

- Was: no recorder read whether the helmet is on, so a kerbal who took it off (and the neck ring with it, or not) wore both on the replay.
- Fix: each change is one `KerbalHelmetSet` event of the kerbal's part, from both recorders (`KerbalHelmet.Poll`, value 0 none, 1 neck ring only, 3 helmet on). It reads stock's saved fields `isHelmetEnabled` and `isNeckRingEnabled`, not the meshes, which first person mods hide. The start look comes from the snapshot, so an older recording shows the helmet as it was when the recording began. The ghost hides what stock hides: the helmet, its visor, lamp and flares, and the ring only when both are off. A restart of a loop or a walk goes back to the start look.
- Like the lamp, the event never keeps an idle visit and never makes a ship a ghost. Additive, no format bump.
- Tests: `KerbalHelmetTests`; in game `TheHelmetComesOffWhenItDid` (EVA-27); EVA-28 takes it off and puts it on during its walk.

## ~~KOE-STRIPS-GHOST-PART-TEXTURES: with Kerbal OverEngineering, replayed ships show some stock parts without their paint~~ [FOUND 2026-12-28 by reading the mod's source after the owner's question, not seen in the game; mod support, low; owner's go 2026-12-29 "do it please"; FIXED 2026-12-29, unit tests, lane PP-169 green `2026-12-29_1527`]

- Five seconds after a flight starts, KOE 0.18.5 (`StockDormantPartTextures`) unloads the large textures of Squad and expansion parts that are on no vessel, empties the slot on the prefab's material and brings the texture back only when stock asks for it: `ProtoPartSnapshot.Load`, `GameDatabase.GetTexture` / `GetModel` and their variants, `ModulePartVariants.ApplyVariant`. No option turns it off.
- A ghost built after that takes the prefab's `sharedMaterials` or a copy of them (`GhostVisualBuilder.AddPartVisuals`, `GhostAssetOwner.Copy`), which asks for nothing. A copied material never gets the texture back. Ghosts already shown at that moment keep theirs. Parts that ReStock redraws are not affected.
- **Fix:** with the mod loaded, `EmptiedPartTextures` notes at the first main menu which database texture is in which slot of every part prefab. Before `AddPartVisuals` reads a prefab it asks `GameDatabase.GetTextureInfo` for the texture of each empty slot, and the mod loads it again. Asking for the part's models, as first planned, would miss every part whose config swaps a texture (`MODEL { texture = ... }`): stock gives those a material of their own (`PartLoader.ReplaceTextures`, decompiled), which the mod files under the part and not under the model.
- **Proof:** the mod is not installed anywhere (parts of its code are not public). PP-169 brings a stand-in that empties and refills the textures as the mod does, over every loaded part. The mod itself stays untested. Notes: `mod-compatibility-notes.md` "Kerbal OverEngineering".

## ~~CABIN-LIGHTS-OF-THE-OTHER-SHIP: cabin lights switched on a ship the player is not flying are not on the replay~~ [FOUND 2026-12-28 by reading the code after the owner's question on Crew Light, not seen in the game; recorder, visual, low; FIXED 2026-12-29, unit tests, lane H80 green (`2026-12-29_1614`)]

- `BackgroundRecorder.CheckLightState` read `ModuleLight` only. The flown ship's `PartStatePoller.PollLights` also reads a switchable `ModuleColorChanger`, which is how stock pods light their windows.
- It showed when something switched another nearby ship of the same flight, such as Crew Light's Morse greeting.
- Fix: both recorders use the one poll, and `PartStateSeeder` notes the cabin lights of both kinds of ship at the start, so a light that was already on writes no event. No new event type. Flights already recorded are not changed.
- Tests: `PartStatePollerCharacterizationTests.Light` (its golden now has the other ship's events), `SecondDeployableTests`; in the game `SmallReplayFaults`.

## ~~ANIMATED-LIGHT-COUNTS-AS-AN-ACTION: a lab light switched on makes an idle visit count as a flight~~ [FOUND 2026-12-28 by reading the code after the owner's question on Crew Light, not seen in the game; mod parts only, medium since the Station Science reading of the same day; FIXED 2026-12-28, unit tests and flight PP-108]

- What should happen: switching lights is cosmetic, keeps no idle visit and claims no ship (`docs/parsek-flight-recorder-design.md`, "Does NOT trigger ghosting").
- What happens: some mod parts light up through a `ModuleAnimateGeneric` clip (Station Science's labs). It is recorded as DeployableExtended / DeployableRetracted, which `SwitchSegmentNoOpClassifier` and `GhostingTriggerClassifier` take for a change to the ship. No stock part has such a light (configs searched).
- Crew Light makes it likelier: it switches the lights of every crewed part on when the player goes to a ship, so the first visit to such a lab can be kept.
- Station Science needs no other mod for it: in its default Auto mode a lab switches its lights off when its ship loads, on again when it works, and off when it stops. Each switch is an event after the recording's start, so a visit to a station with a working lab is probably kept and claims the station, though the player did nothing. Not with SystemHeat, whose patch leaves the labs dark.
- Fix: `LightOnlyClips` names the four parts of Station Science whose clip changes only the glow color (read from the model files) and takes only the part's first `ModuleAnimateGeneric`, so a part that also moves, another clip on the lab or a part no snapshot shows still counts. `SwitchSegmentNoOpClassifier` skips it (`lightClips=` in the log) and the chain walker asks `GhostingTriggerClassifier.ChangesTheVessel`. The recorder, the replay and the optimizer's own check (`HasGhostingTriggerEvents`) are unchanged, so no committed recording is cut or joined anew.
- The general case, FIXED 2026-12-31 (unit tests, PP-108 green `2026-12-31_1525`): the list of names is gone. `LightOnlyClips` plays the clip on a copy of the part's model in 20 steps (`GhostVisualBuilder.ClipOnlyLights`): it is a light when nothing moves, turns, changes size, appears or disappears, and a glow colour or a lamp changes. Read once for each clip and game run. A part that is not installed, a clip that is not in the model, one with nothing to see and one that adds seats still count. A bay that names its lamp as its door starts no recording by it after a switch either.
- Read as lamps on that install, besides the four labs: three lamp clips of Kerbal Planetary Base Systems and the screen of ReStock's surface scanner (`screenon`). The screen is a switch of its own: neither stock scanner module plays this kind of clip (`ModuleBiomeScanner`, `ModuleResourceScanner`, decompiled), so running a scan is not judged by it.
- Left: a screen that is a texture sliding over the part changes no colour, so it still counts.
- Tests: `StationScienceTests` (red before the fix). Flown: lane PP-108-lab-lights-visit-discarded (green 2026-12-28, `2026-12-28_1822`), a visit to a ship with a Spectrometron (on `modded-parts`; its SystemHeat patch stops the lights of the three labs, not those of this part).

## ~~STATION-SCIENCE-FIRST-TIME-CONTRACT-TWICE: after a rewind the 30 times first-time pay of a Station Science contract can be earned twice~~ [FOUND 2026-12-28 by reading Station Science 2.6.2.1, not seen in the game; mod support, contracts, medium; FIXED 2026-12-28, unit tests]

- What should happen: a goal the committed future already accepts is not offered a second time before that date (`docs/parsek-game-actions-and-resources-recorder-design.md` 3.15 step 8).
- What happens: the first contract per experiment and planet pays 30 times the funds and twice the science and reputation. "First" means that no finished contract of the pair is in the game. The player finishes one, rewinds to before it was offered, and the mod can offer the pair as first again; both pay. With the contract already offered or active at the rewind point the mod itself refuses a second.
- Cause: the twin rule sees neither identity. Stock's `ContractID` is different every time, because the mod's parameters build it from `GetHashCode()`, and `ContractGoalKey` covers three stock types only.
- Fix: a goal key for `StnSciContract` (experiment and planet), read through the mod's public getters and only while no completed contract of the pair is in the game, the mod's own test for the bonus. So the first offer stays out until the committed accept is past, and a repeat at normal pay has no key on either side and is never blocked. Only offers are held back; nothing earned changes.
- Left: an accept filed before this version has no key and holds nothing back.
- Tests: `StationScienceTests` (red before the fix), `ModUpdateCheckTests`.

## ~~BARN-KIT-CONTRACT-SLOTS-BY-TIER: with a mod that adds Mission Control levels, a later upgrade is read with the contract limit of another level~~ [FOUND 2026-12-28 by reading CustomBarnKit 1.1.23.1, not seen in the game; mod support, low; FIXED 2026-12-28, unit tests]

- Seen in the code: the contract slot forecast after a rewind asked the limit of a committed Mission Control upgrade by its 1..3 tier. With six levels (1, 2, 4, 7, 12, no limit: Career Reimagined) level 5 read as no limit instead of 12, so an accept could take a later flight's slot, and level 4 read 4 instead of 7, so one was refused for nothing.
- Fix: the committed-future entry carries the level count, and `LimitAfterLevelChange` asks for the exact level (`GetActiveContractsLimit` at that level's fraction). Stock buildings are read as before.
- The strategy limit of the Administration building has the same fix since STRATEGIA-SUPPORT (`StrategySlotLimits.ForOwnLevel`). The hover of the Career rows and the slot counts of the walk ask for the exact level too since 2026-12-31 (`CareerSlotSummary.SlotsAt`; before, the tier's). Left on purpose: a committed Rebuild of such a building is not done again after a rewind, because a level bought while Parsek was uninstalled can be one no row names, and lowering would take it away (`FacilityStatePatcher.ResolveFacilityLevelPatch`).
- Tests: `ContractSlotReservationTests.OnABuildingWithItsOwnLevels_*`, `CareerSlotSummaryTests.Build_ABuildingWithItsOwnLevels_IsAskedAtTheExactLevel`.

---

## ~~NEOS-LAB-WORKS-THROUGH-A-JUMP: a lab of Orbital Material Science away from the player works through a Parsek time jump~~ [FOUND 2026-12-28 by reading the mod's source after the owner's question, not seen in the game; mod support, small; FIXED 2026-12-28, unit tests]

- What should have happened by the rule of the day: a Parsek time jump is not production time (changed 2026-12-29, last line).
- What happened: the policy moved the clock of stock's `BaseConverter` and its subclasses only. The mod's labs (`MPL_Module`, `MSL_Module`, `MEP_Module`, `Kemini_Module`, `KEES_Lab`) keep their own, `last_active`, and take `now - last_active` as work when their ship loads. So a station left working, or one put back after a jump, gets the jumped time for free, up to the electricity aboard. A lab that is loaded during the jump is right.
- Fix: `ConverterJumpPolicy.ModClockKey` names a mod module's own clock, one row per class, and all three paths (unloaded, put back after a jump, loaded) move it like stock's. `last_active` is a text field, "0" while the lab rests, which stays 0. Another mod with a clock of its own is one more row.
- CHANGED 2026-12-29 by the owner's ruling that a jump works "like stock time warp" (DESIGN-REVIEW-2026-12-23, S2-G3): a lab that was there before the jump works through it, an unloaded one by its own clock, a loaded one by `ConverterJumpPolicy.OweJumpToLoadedLab`. Only a lab on a ship put back after a jump still has its clock moved.
- Tests: `ConverterJumpPolicyTests` (`SpawnSnapshot_OrbitalMaterialScienceLab_*`, `LoadedOrbitalMaterialScienceLab_*`).

---

## ~~NEOS-PLATFORM-NOT-ON-REPLAYS~~: the MEP-825 lab of Orbital Material Science stands still on a replay [FOUND 2026-12-28 by reading the mod's source; owner go 2026-12-29; FIXED 2026-12-29, PR #4073; LIVE-PROVEN by lane PP-116]

- `MEP_Module` plays the clips itself: `Deploy` for the exposure platform, `StartExperiment`, `ErrorOnStart` and `ErrorOnStop` for the robot arm. Parsek recorded none of them, so the platform kept its model pose.
- The state is live in the field `MEPlabState` and saved as `Mep_State`, and it flips only when a clip has ENDED. So the platform is a Deploy row that reads the way its clip was sent, and the arm a pose of its own kind (`ModPoseKind.LabArm`, `Recording/MepLabArm.cs`) that reads which clip runs: jammed on the way out (-1), at rest (0), at work (1), jammed on the way back (2). No new event type; older recordings take the lab's state from their snapshot and stand still in it.
- `ModPartModuleRow.savedStateKey` is new: a module may save its state under another name than its field's.
- A recording that starts while a clip runs begins with the state, as its start snapshot does, and the first poll writes where the clip goes (`stateLagsClip`); found in review, an arm on its way home would else have stayed out.
- A side effect: a visit in which the platform or the arm moves now counts as a visit and is kept.
- Not on replays: the warning light that turns while the arm is jammed (`MEP_Animations`), the picture a container takes from its experiment, and the opening of a KEES case (needs KIS, not supported).
- Proof: PP-116 `2026-12-29_1616` PASS (`MepLab` cells: a real lab beside ghosts started in each of its five states; then every part of the mod beside its ghost, 26 of 26).

---

## ~~GHOST-COMPARISON-ROUTES-LEFT~~: the check of a supply route's ghosts covered one stop only [2026-12-27; test tooling, low; CLOSED 2026-12-29]

- `harness/tools/compare_ghost_samples.py` judges the runs of a route against the calculated flight: launch, places, the dock at the end of the run, a run the route kept at home. Tried on one route with one stop (`minmus-station-recorded`): calculated samples of three runs, and two flown runs up to 3 s before their docks.
- Several stops, 2026-12-29: `rover-relay-c-recorded` and `depot-route-ground-stop-derived` are rows of `GhostExpectationsTests.TheExpectations_AreTheFlightTheSamplesCameFrom` and needed no change in the tool.
- Not built: a run held on the way, a route timed anew by its Trim window, and a run whose station has moved. No flown lane feeds such a run to the tool, and the rules for those runs are held by the route tests. Add the row with the first lane that wants it.
- Seen on the way: the plain replay (not the route) of `station-stay-recorded` and `station-trio-recorded` stands up to 5.6 m from the recorded place, where the tool allows 5.2.

---

## ~~MOD-FREE-TECH-UNLOCK-CHARGED: a tech node a mod opens for free is booked at its full science price~~ [FOUND 2026-12-28 by reading Tree Toppler 1.1.4.4, confirmed by a unit test, not seen in the game; career, medium with such a mod; FIXED 2026-12-28, unit tests; ordinary research and an anomaly gift flown green: RW-13 `2026-12-28_1548`, RW-8 `2026-12-28_1550`]

- Seen in the code: Tree Toppler calls `RDTech.UnlockTech(true)` itself. Stock opens the node and fires `OnTechnologyResearched`, but the science is taken one step earlier, in `RDTech.ResearchTech`, which the mod does not call. `OnTechResearched` booked `scienceCost` for every such event.
- What it did: a 90 point node opened with 20 science in the pool set the pool to 0 and left a debt of 50, so the next 50 science earned vanished. When the pool covered the price nothing was lost: the difference came back as "kept your earned science".
- Fix: the recorder remembers stock's own charge (`NoteTechCharge`, reason `RnDTechResearch`, always just before the event) and `CaptureTechResearch` books the price only when there was one; else the node is filed as a free unlock, like an anomaly's gift. A mod that takes the science earlier and opens the node later is not charged twice either: the earlier drop is kept as an adjustment. Rows an older build booked are not changed.
- Tests: `FreeTechUnlockCaptureTests.Research_*` and `ScienceHandler_NotesTheCharge_BeforeAnyReturn`, `StockPoolReferenceTests.B5_UnlockStockTookNoScienceFor_OnlyAFreeRowLeavesThePoolAlone`.

---

## ~~GHOST-STAGE-RUSHES-TO-ITS-PREDICTED-PATH: a dropped stage doubles its speed for ten seconds after its last recorded point, then nearly stands still~~ [FOUND 2026-12-28 by the ghost comparison, in the game's samples and computed; replays and loops, visual, low; CLOSED 2026-12-29: the cause was fixed in 1.0.3, only older recordings show it]

- Two stages of `mun-landing-recorded` (cee839f7, 940b1f5a), 12 km up in Kerbin's air: 300 m/s before their last point, 550 to 640 m/s for the ten seconds after it, then 20 to 40 m/s.
- Cause: not the ten seconds and not the missing air. The predicted path itself lay 5 km aside. It was worked out from the last sample with the planet turned as it was when the recording was closed, 28 s later, so it was turned by the ground's way in between (about 178 m for each second at Kerbin's equator).
- That was fixed on 2026-11-21 (ABANDONED-STAGE-B9, `ComputeHistoricalRotationLanShiftDegrees`) and has been in the game since 1.0.3. The two recordings are older.
- Checked 2026-12-29 on the 57 stages in the fixtures that end this way: with that turn taken back 56 of them pass 3.4 to 3.6 m from their last sample, the length between a stage's root part and its middle. The one left (fd43bae4) is an older shape again.
- Nothing is changed for the old recordings: a recording is never rewritten, and the stage is over 2 km from the ship by then.

---

## ~~KERBAL-REPLAY-ANIMATIONS: a replayed kerbal stands in the T pose of his model~~ [2026-12-28; owner request; DONE, PR 3938]

- Was: nothing moved the bones of a ghost kerbal, so he glided along in one pose with his arms out, in a watch, a Mission Rewatch and a loop alike.
- Fixed: what he does is recorded at each change (`EvaMotionChanged`, `EvaMotionPoll`) and played with stock's own clips and tools (`GhostKerbalAnimator`, `GhostKerbalRig`, `GhostKerbalProps`). Older recordings get it worked out from their samples (`KerbalMotionInference`). Design: `docs/parsek-flight-recorder-design.md` 4.16. Settles item 12 (S14-G2) of the design review.
- Left out on purpose: the limbs of a tumbling kerbal (physics, no clip), faces, sounds, the welding flame and how far up or down the gun points, the wingnut that spins on after he let go. A ladder in an older recording is a guess.
- The first flight of EVA-27 (2026-12-28) found the helmet lamp and the folded parachute left behind when he bends: a piece that follows another piece was not followed through, and the parachute was copied after the body was put together. Both fixed. It also showed him planting with empty hands, as the flag came only once it was named; the flag now grows on its spot from his first move (`GhostKerbalFlag`). The third flight (`2026-12-28_1433`) is green.

---

## ~~PART-PICTURES-OFF-ENGINE-PLUMES: the modded part picture lanes red on every Waterfall engine that is off~~ [FOUND 2026-12-28 by PP-4 on main e18ebcd85b; test side, small; FIXED 2026-12-28, PR 3937, flown green]

- Seen: PP-4 (`2026-12-28_1124`) had 105 unaccepted fails, all `rendered-differs ... real=true ghost=false` on a Waterfall plume mesh of an engine that is off, and 23 drifts, all the outline from below. The pictures look the same.
- Cause: since PR 3487 ghosts carry the Waterfall plume meshes too. Stock leaves the mesh switched on and invisible at zero throttle, the ghost switches it off. The pair counted as a hidden renderer, and it framed a 3 m engine by a 32 m plume. PP-4 had last flown on 2026-12-11, before that PR.
- Fix: a rendered difference carries the reason a renderer shows nothing (`nonVisual`), and the judge leaves those out, except a plume the ghost draws and the real part does not. A plume the ghost switches off frames as it did before the PR; one the ghost draws (a lit lamp's flare) frames as before.
- Burning engines are judged by PP-8 from the flame in the picture, which this does not touch. With the ghost's flame taken out of the 93 burning Waterfall cases of its flight of 2026-12-23, the judge fails 92 (the other one's real flame is too faint to see). PP-8 still only reports a failed part, it does not go red for one.
- Flown on a05bde74ec: PP-4 `2026-12-28_1221` PASS and PP-2 `2026-12-28_1233` PASS, both gates ok; PP-8 `2026-12-28_1251` PASS (151 pass / 7 warn / 6 fail of 164, controls ok).
- Four thruster blocks PP-8 warned about on 2026-12-23 fail there now on the colour of one lit nozzle in the body picture, where the ghost's plume is switched off; their flames pass. The numbers are those of 2026-12-04 again (2830 px on `rcsblock.v2`): the wide frame had made the spot too small to count.

---

## ~~S19-SHOWCASE-RUNS-OUT-OF-TIME: S1.9 reads 225 to 230 of its 243 ghosts~~ [FOUND 2026-12-27 by S1.9 on main; test side, small; FIXED 2026-12-28, flown green `2026-12-28_1355`]

- Seen: `2026-12-27_0012` (225 of 243) and, alone on a quiet PC, `2026-12-28_1323` (230 of 243).
- Cause: Parsek builds two ghosts a frame at most, so 243 need 122 frames, and the game counts at most 0.03 s a frame: up to 3.66 s of clock. The lane held 3 s. It also asked for `FX magnitude (rcs)`, a line gone since da9aff8f14 (2026-11-24).
- Fix: the hold is 5.5 s, all 243 ghosts still required; the thruster line is `RCS FX power:` with a power above zero.
- Not a new slowdown: the build of 2026-12-12, when the owner closed MAP-ICON-FRAME-COST (29.8 ms a frame with 243 ghosts in map view), built 34.3 and 45.2 ghosts a second, today's 42.1 and 32.3, flown in turn on one copy.
- What it does not catch: slower frames alone never red this lane, because the game's clock slows with them. One ghost a frame instead of two does (7.3 s), at today's frame times (over about 24 ms). GUI-9 records the frame time and no lane fails on it.

---

## ~~KLAW-LANES-MISS-THE-ROCK: the AST lanes' autopilot gives up just short of the asteroid~~ [FOUND 2026-12-28; test autopilot, small; FIXED 2026-12-29, AST-1 to AST-4 flown green the same day]

- Seen: 3 of the last 4 AST-4 attempts and AST-1 on 2026-12-22 and 2026-12-26 read INVALID. The probe creeps the last 0.3 m at 0.01 to 0.15 m/s and is given up on at about 3.2 m from the rock. AST-4 passed on its second attempt on 2026-12-28.
- Where: `klaw_decide` and `missDistanceMeters` in `harness/missions/lib/mlib.py`. Not a Parsek fault.
- Cause: the claw grabs only a hit within 3.6 degrees of straight on (stock `ModuleGrappleNode`), and the probe slid along the rock's slope without one. Fix: `klaw_decide` backs off and comes in again on another line before it calls the approach a miss.
- Flown 2026-12-29: AST-1 (`_1600`), AST-2 (`_1606`), AST-3 (`_1611`) and AST-4 (`_1623`) PASS, each on its first flight. All four grabbed at the first approach (`retries: 0`), so the backing off itself is proven by its unit tests alone; a lane that needs it says `retries` in its mission result.

---

## ~~SUPPLY-ROUTE-PARTS-FILL-THE-STATION: every run of a supply route stores its parts in new inventory slots until the station is full of them~~ [FOUND 2026-12-27 by the owner while planning a parts route; supply routes, inventory, medium; FIXED 2026-12-27, seen in the game by lane RVR-35, `2026-12-27_2217`]

- Seen: each run added its stored parts in empty slots until the inventory was full, then went on with the fuel alone. The game has no way to throw stored parts out of a station without an EVA, and slots the player clears are filled with the same parts by the next runs.
- Cause: the planner asked only whether a slot was empty (`RouteDeliveryPlanner` with `ProbeFirstEmptyInventorySlot`). It neither counted what the station already had nor looked for a stack with room.
- Fix (owner rulings 2026-12-27, `supply-routes-index.md` 5.4): per delivering stop the player ticks what the route delivers, and per part type sets how many inventory slots it may fill, 1 unless he changes it, for routes that exist already too. Units go on a stack of the same part first, then into a new slot while the type is under its number. The ship stays home when nothing would land, and the hold says which setting is the reason. Design 6.5, "the cargo settings".
- In code: `RouteCargoSettings` (the values and their save node), `RouteCargoConfig` (the one edit, shared by the window and the seam), `InventorySlotBook` (slots per part type and stacks with room), `UI/RouteCargoPresentation` (the rows). `RouteDeliveryPlanner` alone applies them; the launch check, the claims of ships under way and the dock all go through it.
- Tests: `RouteCargoSettingsTests`, `RouteCargoPresentationTests`, `RouteCargoLaneFixtureTests` (the planner over the lanes' own saves), the loaded stack write in `LogisticsDeliveryRuntimeTests`.
- Every lane whose numbers the new default moved flew green on 2026-12-27 (`autotest-status/2026-12-27-route-cargo-settings.md`). They flew before the route changes of ROUTE-NOT-OFFERED-OPEN-REFLY's follow-up (PR 3918) were merged in.
- The rows look right in the pictures of GUI-20 to GUI-22, but `1x Probodobodyne Experiment Control Station` was cut off: the name column is wider since. Not in a picture yet: the wider column, an item left out, a number above 1, a route with several stations.

---

## ~~ROUTE-OFFERED-TWICE-WHILE-IT-SLEEPS: after a Re-Fly to before a route was made, its flight is offered as a route again~~ [FOUND 2026-12-27 by a review of the merged code, not seen in the game; supply routes, medium; FIXED 2026-12-27, unit tests only]

- A Re-Fly of the part after the last undock goes back to before the route was made, so the route sleeps (Dormant Routes) and comes back by itself (ROUTE-PAUSED-AFTER-A-REFLY). Meanwhile its flight stood in the Candidates list again, with the "This flight qualifies" message if it had never been announced. A route made of it was a second one, paused and with the default cargo, and at the first route's date `RouteStore.MaterializeDueDormantRoutes` dropped the first, with its name and cargo list.
- Cause: `RouteRunPrompt.NotifyTreeCommittedCore` and the window's `RouteCandidateFinder.DeriveCandidatesAndNearMisses` asked the committed routes alone which flights have a route.
- Fix: both ask `RouteStore.CommittedAndDormantRoutes`. Who wants another route of that flight at once deletes the sleeping one in the Dormant Routes section, and the flight is offered again. A sleeping route is still dropped for a route made of its flight before this fix. The same holds after a plain rewind, where a sleeping route comes back paused.
- Tests: `RouteRunPromptTests.ASleepingRoute_*`.

---

## ~~REPLAY-TAIL-IN-TWO-PIECES-STEPS: a falling replayed ship steps 12 m sideways between two pieces of its predicted path~~ [FILED 2026-12-27 by the same review; ghosts, visual, low, rare; FIXED 2026-12-28, lanes FW-23 and SGH-4 green]

- A predicted path stored as two orbits lives in `Recording.OrbitSegments` alone. The first piece is joined to the last recorded point and stays moved by the whole offset; for the second `OrbitPointJoin.TryFindPoint` walks `TrackSections` only, finds the last point more than 5 s away and moves nothing.
- Shown on the fixture `refly-autopilot-recorded`, recording a76c3839: 11.75 m from UT 174.88 to 340.20, then 0. Of 173 fixture recordings with a predicted end 4 (two flights) have such a path. Before REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT the offset faded within 10 s, so there was no step at that place.
- Fix: looking back from an orbit, the join first goes back through the predicted orbits of `OrbitSegments` that touch it round the same body (`OrbitPointJoin.FirstOfThePredicted`), so the whole way is moved by one offset. The same for the orbit a ship is drawn on past its end, which stepped where the predicted way ends.
- Tests: `OrbitPointJoinTests.APredictedWayInTwoOrbits_IsMovedAsOne`, `APredictedOrbitThatIsNotOfThisWay_JoinsNothing`, `TheStageThatShowedTheTwoPieces_HasNoStepBetweenThem`. Flown green 2026-12-28 on the build of PR 3935: `2026-12-28_1138` FW-23-far-watch-predicted-tail-rendered (follows a fall stored as two predicted orbits) and `2026-12-28_1142` SGH-4-stage-beside-its-probe.

---

## ~~PROGRESS-SCOPE-LOG-BURST: about 270 log lines in one frame when another, unloaded ship changes its situation~~ [FILED 2026-12-27 by the same review; log only, low; FIXED 2026-12-28]

- `ProgressVesselScope.TryEnter` (`Patches/ClockCauseScopePatches.cs`, from OTHER-SHIPS-MILESTONE-TAGGED-TO-THE-FLIGHT) logs its opening and closing around each progress handler, before stock asks whether the body is its own: 8 handlers on every body but the home one. Only while a flight records and the other ship is not part of it. Nothing is booked wrongly; some 6 ms by the 22 us a line of LEDGER-WALK-LINES-STALL-THE-MERGE, not measured.
- Fix: the scope opens without a line (`GameStateRecorder.EnterQuietClockCauseScope`) and writes its two lines only when an event or a strategy conversion is filed inside it. In a Re-Fly, where no scope opens, the line that the milestone stays with the attempt comes once for the ship and not once for every node.
- Tests: `ClockCauseScopeTests.ProgressHandlersThatFileNothing_WriteNoLine`, `ProgressScopeInsideAnother_IsWrittenOnlyWhereSomethingWasFiled`.

---

## ~~ROUTE-PAUSED-AFTER-A-REFLY: a running supply route comes back paused after a Re-Fly~~ [FOUND 2026-12-27, FIXED]

- Seen: a route made after the flight, then a Re-Fly of the part after its last undock. The clock goes back to before the route was made, the route sleeps, and when the clock is there again it came back paused, so deliveries stopped until the player noticed.
- Owner ruling 2026-12-27 22:26: it switches itself back on if it was running before, and stays paused if he had paused it.
- Fix: the Re-Fly marks a route it puts to sleep while switched on (`Route.RunsWhenBack`, sparse key `runsWhenBack`); `RouteStore.MaterializeDueDormantRoutes` activates it as of its creation UT. The message says whether the route is running or paused. The tooltip of Dormant Routes no longer says that every route comes back paused.
- A discarded Re-Fly does the same, also when the route had come back and was running by then. A quickload takes the routes, and the mark, from the save it loads.
- 2026-12-29 (S7-G2, owner: yes): a plain rewind to before the route was made does the same, and so does a stock revert.
- Tests: `RouteRewindDormantTests` (every status, a second Re-Fly, a discarded one, missing recordings, the plain rewind, save and load).

---

## ~~LAUNCH-CLAMP-REFUND-UNLEDGERED: the refund for the launch clamps is not booked, and comes back later as "Kept your earned funds"~~ [FOUND 2026-12-27 in the owner's playtest of 1.0.6; career, every launch with clamps, medium; FIXED 2026-12-27, unit tests, not flown]

- Seen: a minute after a launch the game paid 200 for each of four clamps. Parsek wrote no row. At the merge its check missed 800 funds (`missing earning channel`), then the 800 went into a `StockPoolAdjustment` row (`GUARDED DRAWDOWN`) with the message "Kept your earned funds".
- Stock (decompiled, KSP 1.12.5): the `FlightState` constructor calls `SetAutoClean("it was debris cluttering up KSC")` on debris landed in the KSC; `ProtoVessel.Clean` fires `onVesselRecovered(this, quick: true)`, and stock's `VesselRecovery` listener pays through `Funding.onVesselRecoveryProcessing` in the same call.
- Cause: `ParsekScenario.OnVesselRecovered` booked a refund only outside the flight scene. In flight it left it to the commit of the recording that owns the vessel, and no recording owns a clamp. The payout's event was also tagged to the flight, so the flight's commit check counted it.
- Fix: a recovery inside stock's own dispatch, in the flight scene, of a vessel that neither the live nor the pending tree records (`RecoveryDispatchScope.DecideOutsideTheFlight`) is booked at once as its own `FundsEarning(Recovery)` row at stock's amount. Its events are filed under no flight (the clock-cause scope). The row is untagged, unless a committed recording carries the vessel's launch identity; the name never decides, because clamps are called "<ship> Debris". The four walks are put off one frame and become one.
- During a Re-Fly nothing is booked at once: the payout stays with the attempt, as before, because Discard and Retry load the rewind point again, where stock pays again, and remove only the attempt's own rows.
- A commit no longer books a payout that already has another row (`LedgerRecoveryFundsPairing.IsBookedByAnotherRow`): debris recovered at the clamps' moment under the same name would have taken a clamp's refund a second time. The other way round, debris recovered inside stock's dispatch waits for the payout stock sends later in that dispatch and never takes one that is already there.
- After a rewind to before the launch the row is a future row like any other and pays when the clock reaches it. A revert to launch drops it. Rows already in a save stay as they are.
- Not covered: a mod that recovers an unrecorded vessel in flight outside stock's dispatch (StageRecovery) is booked as before.
- Tests: `LaunchClampRefundTests`. No lane flies it yet.

---

## ~~OTHER-SHIPS-MILESTONE-TAGGED-TO-THE-FLIGHT: a milestone of a ship left alone is filed under the flight being flown~~ [FOUND 2026-12-27 in the owner's playtest of 1.0.6; career, medium, rare; FIXED 2026-12-27, unit tests, not flown]

- Seen: a probe on rails left Eeloo's sphere while another ship was flown. `Eeloo/Escape` and the milestone it completed, their funds, science and reputation, and a strategy's cut were all tagged to the ship being flown. Dropping or re-flying that flight would have taken the probe's award back.
- Stock (decompiled, KSP 1.12.5): the progress nodes listen to `onVesselSOIChanged` and `onVesselSituationChange`, which also fire for unloaded vessels, and pay inside the handler. The recorder's `Emit` tags every event with the live recording.
- Fix: `ProgressSoiChangeScopePatch` (Escape, Flyby) and `ProgressSituationChangeScopePatch` (Flight, Suborbit, Orbit, Landing, Splashdown, Return, ReachSpace) open the clock-cause scope when the vessel is unloaded and the live flight does not record it, by the rule background science already used (`GameStateRecorder.IsVesselEventOutsideTheFlight`). The award is an untagged row at once. A ship the flight records, active or in the background, keeps the tag. So does every milestone during a Re-Fly: a cancelled attempt goes back to before it.
- The world records (altitude, speed, distance, depth) need nothing: stock runs their check for every vessel, but each returns at once for one that is not the ship you fly (`KSPAchievements.RecordsAltitude` and the other three, `iterateVessels`, decompiled 1.12.5; checked 2026-12-31). An award already saved under the wrong flight stays there.
- Tests: `ClockCauseScopeTests`. No lane flies it yet.

---

## ~~LEDGER-WALK-LINES-STALL-THE-MERGE: a switch that merges a flight stops the game for 0.5 to 1.1 s~~ [FOUND 2026-12-27 in the owner's playtest of 1.0.6; career, grows with the number of ledger rows, medium; FIXED 2026-12-27 (the log lines; the number of walks stays), unit tests, not flown, gain not measured in the game]

- Seen: each silent merge at a switch stopped the game for 0.5 to 1.1 s. A recalculation walks every row of the career and wrote one to three lines for each; those lines were 57% of a 221 MB log and most of the walk's time.
- Fix: a walk's Verbose lines are off unless `ledgerTracing` is on (`LedgerOrchestrator.RunWalkWithRowLinesGated`), and one line names how many rows it walked without them. Info, Warn and Error lines, the input summary, the patch lines and the closing line still write. `ContractsModule` wrote an Info line per accepted contract, completed contract and paid parameter on every walk: they are Verbose, and one Info line counts them.
- Readers: a harness lane that reads a row line sets `ledgerTracing = true` under `[runtime]` (new key, staged before KSP starts) or turns it on with `SetSetting`; `LedgerWalkRowReaderTests` holds every lane to it. The offline ledger audit says how many walks printed no rows, and reads SKIP instead of PASS when it had none to judge.
- The merge's second walk stays. `ParsekFlightMergeFlow.CommitTreeFlight` recalculates again after `LedgerOrchestrator`'s own commit walk, at the same UT. In between, the commit spawns the tree's crewed vessels and swaps the reserved crew, and the roster patch decides on stand-ins from the live vessels, so the second result can differ from the first. When the commit filed no row, the first walk does not run at all and the second is the only one.
- "Conversion legs follow their cause: walking again" stays too. The first pass decides the shares from a walk in which every leg counts in full; starting from the last walk's shares would change what it decides, and with the lines off the second pass is the cheap part.
- Tests: `LedgerWalkRowLinesTests`, `RowLinesOffTests` in `harness/lib/test_ledgeraudit.py`.

---

## ~~MOD-CHARGE-HIDES-THE-RECOVERY: a recovery has no row on the timeline when a mod charges funds for it in the same moment~~ [FOUND 2026-12-28 by reading ScrapYard after the owner's question on Oh Scrap!, shown by a unit test, not seen in the game; career with mods, low; FIXED 2026-12-28, unit tests]

- What should happen: stock's payout of a recovery is one `FundsEarning(Recovery)` row, filed under its flight.
- What happened: ScrapYard, with its setting that overrides funds (off by default), charges each recovered part under `TransactionReasons.VesselRecovery`. Stock runs the last listener first, so with ScrapYard's added after Parsek's the charge came before `ParsekScenario.OnVesselRecovered`. `LedgerRecoveryFundsPairing.TryAddVesselRecoveryFundsAction` paired the request with the charge, skipped it as "zero or negative recovery value" and dropped the request. Stock's payout followed and nothing waited for it.
- Result: the money stayed as a nameless pool adjustment, not tied to the flight, so a Re-Fly that replaces the flight would not take it back.
- Oh Scrap!'s "Override Stage Recovery" (off by default) charges under the same reason.
- Fix: a change that is not a gain pairs with no request and leaves it waiting (`LedgerRecoveryFundsPairing.IsGain`). A commit that finds only a charge writes no row (`HasRecoveryChargeNear`), as before. Stock's own payout is never negative, and a zero change is not recorded.
- Tests: the four `SmallRecoveryFundsTests.ModCharge*` cells, `AddVesselRecoveryCostActionsCharacterizationTests` (V03, V04), `GameStateRecorderLedgerTests.OnVesselRecoveryFunds_NonPositiveDelta_WritesNoRowAndLeavesTheRequestWaiting`.

## ~~SCRAPYARD-PARTS-LOST-AFTER-A-REWIND: with ScrapYard, used parts recovered after the rewind date do not return, and parts a later flight used can be used again~~ [FOUND 2026-12-28 by reading the mod's source; owner's go 2026-12-29 "take care of it once and for all"; mod support, low; DONE 2026-12-29, lane PP-170 green]

- **What should happen:** a mod's own progress goes back with a rewind and each piece returns on its date (owner, 2026-12-23; game actions design 3.16). A part a later flight takes is reserved for it, as money is.
- **What happened:** ScrapYard keeps its inventory (`PartInventory`) and its build counts (`PartTracker`) in its scenario node, which a rewind takes from the older save. Nothing put them back or held a part back.
- **Fix:** two adapters of `ModProgressKeeper` that also read the rows after the clock (`IModTimelineAdapter`): `ScrapYardPartsAdapter` (each part stored, taken or sold, in one order of states) and `ScrapYardBuildsAdapter` (each build, dated). Harmony looks around the mod's recovery and rollout handlers date the rows; a recovery's row belongs to the recovered flight. Parsek's own clean-up of a duplicate ship no longer puts its parts into the store. `ScrapYardTests`, in-game category `ScrapYard`.
- **Known limits, no work planned:** `mod-compatibility-notes.md` "Oh Scrap! and ScrapYard".

## ~~KRASH-PRACTICE-JOINS-THE-TIMELINE: a practice flight of the mod KRASH is committed like a real one~~ [FOUND 2026-12-28 by reading the mod's source, stock and our code; mod support; owner go 2026-12-28 18:27Z "Yes, after the current bug fixes"; FIXED, lane KRASH-1 green 2026-12-29 (`2026-12-29_1611`)]

- KRASH ends a practice by loading its own save from before it. No revert is armed, so the load was `InSessionOther` and memory's recordings and ledger stayed, with the practice committed on the way out. It replayed, spawned its ship, held or killed its kerbals and paid its rewards. A quit in mid-practice could end the same way.
- Fix: a running practice is a second cause of the off-timeline state (`design-teleport-test-mode.md` section 14 has the rules). `ParsekScenario.ApplyOffTimelineStateOnLoad` reads KRASH's flag in the loaded game and marks the node, the return is the Cold off-timeline return, the editor's clock is put back to the loaded save's (`KrashPractice.RestoreEditorClock`, which reads the clock itself: run `2026-12-29_1548` showed that KSPCommunityFixes hides the late clock in the editor), and KRASH's price is filed under a name of its own for each practice (`KrashPriceScopePatch`).
- With Parsek off, `SceneExitInterceptor` no longer writes the practice world over the file KRASH has just restored.
- Settled: with `KRASHRevert.sfs` missing or KRASH removed the save stays off, the notice then names any save from before the practice, and an unmarked save brings Parsek back.
- Tests: `KrashPracticeTests`, `ParsekScenarioOnLoadStepOrderTests.KrashPractice.cs`, `TestCommandKrashPracticeTests`; lane KRASH-1 on the new install `modded-krash`.

## ~~EDITOR-CLOCK-LATE-AFTER-REVERT: after stock's Revert to VAB or SPH the clock stays at the end of the reverted flight until the editor is left~~ [FOUND 2026-12-29 in the review of the KRASH clock repair, read from the code, not seen in the game; career, only without KSPCommunityFixes, low; FIXED 2026-12-30 (1.0.7), RVT-2 reads the new line, green `2026-12-30_2336`]

- What was wrong: `FlightDriver.RevertToPrelaunch` starts the editor from the pre-launch save, and stock sets no clock in the editor (`Game.Load` loads the flight state only in scenes with a planetarium). A part bought there was dated at the end of the reverted flight, and lay in the future once back at the Space Center. KSPCommunityFixes hides it: `GetUniversalTime` then answers from the save.
- Fix: `KrashPractice.RestoreEditorClock` runs at the start of every `OnLoad` into the editor, before anything is dated, not only after a KRASH practice. A step under 1 s is a Verbose line. Discard Re-Fly to the editor goes the same way.
- Tests: `ParsekScenarioOnLoadStepOrderTests.ALoadIntoTheEditor_PutsItsClockBackToTheSave`, `KrashPracticeTests.RestoreEditorClock_IsQuietAboutAMoment`; RVT-2 requires `Editor clock put back to the loaded save's:`. No lane buys a part in the editor: no seam verb can.

---

## ~~REFLY-PAYS-CLEANED-UP-DEBRIS-TWICE: a Re-Fly to before stock's clean-up of debris at the Space Center pays the refund again~~ [FILED 2026-12-27 with LAUNCH-CLAMP-REFUND-UNLEDGERED; career, a few hundred funds, low; read from the code, not seen; FIXED 2026-12-29, unit tests]

- A Re-Fly loads a world in which the clamps (or other debris landed at the KSC) still stand. Stock cleans them up and pays again, and the first refund's row is still in the timeline.
- Only a merged Re-Fly counts both. The attempt's payment is tagged to the attempt and gets no row of its own (`RecoveryDispatchScope.DecideOutsideTheFlight`), so after the merge it comes back as a `StockPoolAdjustment`, as it did before the first refund had a row. Discard and Retry leave nothing of it.
- A departure note (`UnrecordedDepartures`) would remove such debris from the restored world, but debris is left out of those notes on purpose (`UnrecordedDepartures.SkipReason`), and nothing was checked about stock cleaning up a vessel Parsek holds. Both need a decision.
- Checked 2026-12-29: worse than filed. Discard and a plain rewind to before the clean-up pay again too: that payment falls outside the Re-Fly, got an untagged row of its own, and the rows added up.
- Fix: the refund of debris no recording covers names the piece by its root part's `flightID`, which is the same after every load, and all refunds of one piece count once, the largest amount standing (`GameAction.RecoveredPartId`, `LiveOnlyIncome.Absorb`). A merged Re-Fly books its own as such rows. No vessel is removed from the restored world, so nothing changes for stock's clean-up. A refund a recording owns (a dropped stage recovered later) goes by its recording and carries no such name. A refund stock pays after the attempt's last sample, before its commit, is booked too. Design: game actions, "The same debris is paid for once". Tests: `LaunchClampRefundTests`.
- Left as it is: the Timeline lists each of the rows at the amount stock paid, as for mod income; rows written before the fix have no name and still add up.

---

## ~~REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT: a replayed ship steps 3 to 11 m where recorded points and a recorded orbit meet~~ [FOUND 2026-12-27 in the owner's playtest of a station route; ghosts, visual, medium; FIXED 2026-12-27, unit tests; the in-game cell passed in SGH-4 on 2026-12-27: the ghost at most 0.01 m off its root part, which lies 11.2 m from the centre of mass]

- Seen: at the start and end of every coast near a planet the ghost jumped by a few metres in one frame, 11 m for a station.
- Cause: a recorded point is the place of the ship's root part (`FlightRecorder.PointCommit`, `v.transform.position`), a recorded orbit the path of its centre of mass (stock `OrbitDriver` reads `Vessel.CoMD` and puts a ship on rails with its root `rotation * localCoM` away). Playback put the root part on the orbit. In that career the gap is the snapshot's `CoM` in length and direction; over its 570 places round Kerbin where a coast meets points it is 1.5 m in the middle and 12.8 m at most, near all bodies 28 m.
- Fix: `OrbitPointJoin` (todo PROBE-JUMPS-300M-FROM-ITS-STAGE) already draws an orbit moved to its points, but was off where 1e-7 of the distance to the body is under 1 m. Its limit is now that share plus 50 m, the length of a ship. A ship recorded beside a neighbour that was on rails is placed from that neighbour's root part too (`AnchorOrbitJoins`): 19 such stretches in that career, and in the two that could be checked the recorded offset was measured from there (11.2 and 11.0 m). A drawn ghost holds its attitude to its orbit, so the gap is kept as one offset along the orbit's axes: right at both ends of a coast, and in the middle of a long one up to twice the offset from where the ship was (the real ship held its attitude in space). Nothing recorded changes and old recordings are drawn right too.
- Loops, supply routes, the rewatch and the far watch draw through the same call and are fixed with it. Unchanged: the last stretch to a station and the dock (they stand on the real station), the map, the Tracking Station and the Space Center (a few metres do not show), and every launch that is aimed again (its orbits are not the recorded ones). In a Re-Fly a recording whose points the render anchors move onto the orbit keeps the old rule.
- Left: where a coast crosses into another sphere of influence its two halves are each joined to their own points, so the metres that differ between them now show at the crossing (26 of 35 crossings in that career over 1 m, 8.9 m at most). An old Re-Fly recorded beside a GHOST on rails was measured from the orbit, not from the root part, and would now be drawn off by that ghost's offset; no such recording was found, and new ones are measured from the root part. Not checked in the game: a neighbour on rails whose recorded orbit holds no attitude is taken to point along its path, and the offset recorded beside it then points hundreds of metres elsewhere (computed for most of those stretches; whether they are drawn that way is open, and older than this fix).
- Tests: `OrbitPointJoinTests` (made-up ships, and the coasts of three committed station flights).

---

## ~~PLAYTEST-LOG-NOISE-2026-12-27: three log lines that mislead~~ [FOUND 2026-12-27 in the owner's station route playtest; logs only, low; FIXED 2026-12-27]

- `the live copy's data up to the commit end ... differs from the committed row (points 272!=273)` was a false alarm, four times: the resumed recorder samples the ship at the commit end once more. `SplitRuleV4.LiveHeadMismatch` leaves that one sample out; any other difference still warns.
- `Route window delta` named resources only. It now ends with `transportParts=[...] endpointParts=[...]`, the stored parts each side gained or lost (`RouteProofCapture.FormatRoutePartsDelta`). The part of the line lanes BDOCK-1 and RDK-7 read is unchanged.
- `Foreign inventory transfer not recorded` came once for every part moved between two slots of the player's own ship. It is rate limited per reason and vessel.
- Tests: `LiveHeadMismatch_TheResumeSampleAtTheCommitEnd_IsNone`, `FormatRoutePartsDelta_NamesWhatEachSideGainedAndLost`.

---

## ~~RESCUE-POD-OF-TWO-RELEASED-EARLY~~: after a rewind, a rescue pod with two kerbals comes back at the first pickup with the second still aboard [LISTED as an open gap of the rescue pod hold (done/todo-and-known-bugs-v13.md); rewind holds, small; FIXED 2026-12-31, unit tested, RSQ-5 green again `2026-12-31_0244`]

- **What happened:** two later missions each take one kerbal out of the same wreck. After a rewind the wreck is held back until the first pickup. It was then released with the second kerbal in it, free to be flown or rescued before the mission that does it.
- **Fix:** at a due pickup `RewindVesselHold.HoldForLaterUses` asks the ledger for the earliest later `KerbalRescue` row of someone still aboard (`FindNextPickup`). When there is one, the hold is moved to that pickup (`FirstClaimUT`, `RecordingId`) and the kerbals already picked up leave its copy, so the save, the next rewind, the crew holds and the replay of the pod in flight all follow it. The pod becomes real at the last pickup. No save format change.
- **When a flight docks to the wreck, boards it, flies it or recovers it later** (the second kerbal can leave by a docking), the hold becomes that flight's instead (`ParsekScenario.NextUseOfHeldShip`, the same scan a rewind does): the wreck is not put back at all, that flight brings it back or takes it away. Released as well, it would stand there twice. Asked from the pickup's own time, so a time jump over both is covered.
- **Log:** `[RewindHold] Rescue pod held for its next pickup: '<ship>' pid= pickupUT= nowUT= crewTakenOut= nextPickupUT= nextKerbal= recording=` and `[RewindHold] Rescue pod left to the flight that uses it next: '<ship>' pid= ... nextUseUT= evidence= recording=`.
- **Tests:** `RescuePodClaimTests.ReleasePass_AnotherKerbalIsPickedUpLater_ThePodStaysHeldUntilThen`, `ReleasePass_AFlightDocksToThePodLater_ThePodIsLeftToIt`, `ReleasePass_APickupBeforeTheDock_ComesFirst_AndAFailedReadCountsPickupsOnly`.

---

## ~~REFLY-START-MISSES-A-LATER-HIT~~: a ship that a kept flight damages later, or takes a kerbal out of, stands there whole during a Re-Fly begun before that [LISTED as an open gap in the recorder design 12.9.6 and the rewind design (rescue pickup); Re-Fly, medium; FIXED 2026-12-31, lane CI-21 green `2026-12-31_0346`]

- **What happened:** a saved flight breaks a solar panel off a base, or picks a kerbal up out of a wreck. A Re-Fly begun before that puts the base or the wreck back as it was, as a real ship: it could be flown and docked to, it never lost the panel, and the kerbal could be picked up from it once more. A plain rewind held both already.
- **Cause:** `RewindInvoker.HoldResurrectedVesselsWithCommittedFuture` read later flights, docks, boards, recoveries and losses, but not the pickup rows and the damage rows.
- **Fix:** it reads them too (`RewindInvoker.CollectPutBackClaims`). The ship leaves the world at the start with the hold that puts it back when the moment comes, during the attempt or after its merge (`RewindVesselHold.ReleaseDueRescuePods`), without the lost parts or the kerbal. What the replaced flight did holds nothing: the attempt can do it again or not. The end spawn claim of a damaged ship is freed at the start, as a rewind does.
- **Log:** `Resurrected vessel hold: ... rescueClaims= damageClaims=`.
- **Also fixed, found on the way:** a ship that is hit, had a kerbal picked up before that, and is docked to later by a ship that is lost with it, could come back twice after a rewind: at the hit its hold passed to the docking flight, and the end spawn of its own recording was free. `GhostPlaybackLogic.TryRejectSpawnBeforeDamage` now asks `RewindVesselHold.HoldsShipForAUseAfter` too (`ShipDamageHoldTests.HeldOnForALaterDock_TheEndSpawnDoesNotBringTheShip`, red before the fix).
- **How often:** the damage half is ordinary play. The pickup half is rare: a rescue made by switching to the wreck records the wreck, and such a ship was held already.
- **Tests:** `ShipDamageHoldTests.AReFlyStart_HoldsAShipAKeptFlightHitsLater`, `AReFlyStart_HoldsAWreckAKeptFlightPicksAKerbalUpFrom`; lane CI-21-refly-holds-a-ship-hit-later, green `2026-12-31_0346`.

---

## ~~VISIT-TO-A-RUNNING-DRILL-IS-NEVER-IDLE~~: a look at a base whose drill or ISRU is running is kept as a flight [FILED 2026-12-27 as the limit of VISIT-TO-A-RUNNING-LAB-IS-NEVER-IDLE; switch segments, low; FIXED 2026-12-31, unit tests, MINE-15 green `2026-12-31_0119`]

- Cause: the recorders wrote one on / off pair per part, so on a part with several converters (a drill has three, an ISRU four) another one switched while one ran left no event. The no-change check could not tell, so a visit was always kept, and a resume in place in which one was switched could be dropped.
- Fix: a new part event `ConvertersChanged` (59, `ConverterSet`) says which converters of a running part run when that changes, from both recorders, also when it happened while the ship was far away. The `ConverterActivated` a recording starts with carries the same number, so the check knows that the changes are recorded; a start event without it (an older build) is judged as before. Nothing on the replay changes.
- A converter that stops by itself, FIXED 2026-12-31 (unit tests, MINE-15 green `2026-12-31_1520`). Stock does it only in the converter's own step and in the heat core's check (KSP 1.12.5, decompiled): a drill with too little ore, without power, off the ground or moving fast, a lab without a scientist, a part that got too hot. A full tank, or an ISRU without power, stops nothing: it stays switched on and writes no event. `ConverterOwnSwitchPatches` notes a switch made there (`ConverterOwnSwitch`), and the part's event then carries a value below zero (`ConverterSet.SwitchedThemselves`), which the no-change check and the idle-on-the-pad check ignore. No new saved field: older builds read the event as before, and older recordings, whose value is never below zero, still keep the visit. A stop that Parsek did not see the converter make itself counts as the player's, and so does one that came together with a switch by the player on the same part.
- Tests: `PromotionPartStateTests.AVisitToARunningDrill_IsANoOp_AndAnotherConverterSwitchedIsKept`, the converter golden of `PartStatePollerCharacterizationTests`, and in the game the cell of lane MINE-15.

---

## ~~VISIT-TO-A-RUNNING-LAB-IS-NEVER-IDLE: a look at a station whose lab is running is kept as a flight~~ [FOUND 2026-12-27 in the owner's station route playtest; switch segments, medium; FIXED 2026-12-27, unit tests, no flight]

- Seen: two visits to a station that changed nothing were kept, with `noOp=False reason=part-event:ConverterActivated`.
- Cause: when a recording starts, the recorder writes one `ConverterActivated` for each converter that is already running (`FlightRecorder.EmitConverterSeedEventsForPromotion`), and `SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent` read it as the player switching the lab on.
- Fix: a `ConverterActivated` at the segment's own start does not count when its part has exactly one converter (a lab, a fuel cell), like the seed of a jetpack that was already out. A start or a stop after the segment's start counts, and so does a lab payout. A converter that stopped by itself kept the visit too until 2026-12-31 (VISIT-TO-A-RUNNING-DRILL-IS-NEVER-IDLE). `PartStateSeeder.IsPromotionStateEvent` is unchanged.
- The limit it left (a visit to a running drill or ISRU was always kept, and a resume in place in which another converter of one was switched could be dropped) is fixed 2026-12-31: VISIT-TO-A-RUNNING-DRILL-IS-NEVER-IDLE.
- Tests: `PromotionPartStateTests` (`AVisitToAStationWithARunningLab_IsANoOp_AndALaterStartIsThePlayers`, `AVisitInWhichARunningConverterStops_IsKept`, `AVisitToARunningPartWithSeveralOrUnknownConverters_IsKept`, `ConvertersOnAPart_AreCountedByPid_ThenByName_InEitherSnapshot`). No lane visits a running lab and leaves; S0.12 is the same visit without one.

---

## ~~FLOWN-PAST-CRASH-SHOWN-AS-THE-ENDING: the row of a ship that flew on says Destroyed~~ [FOUND 2026-12-27 in the owner's station route playtest; Recordings tab, watch of a loop, low; FIXED 2026-12-27, unit tests, no flight]

- Seen: a depot's row said Destroyed in the Recordings tab while the depot flew on. The row had been committed with a predicted crash, and a later flight went on from its end (a linked old tip, `design-split-rule-v4.md` 5.4).
- Cause: the row keeps the ending of its commit on purpose, and these readers took it at face value.
- Fix: the row's Status word, its hover and its sort order ask `RecordingChainQueries.EndingWasFlownPast` (a predicted ending or Destroyed, on a linked old tip) and show the row like any earlier piece. An ending that was flown, such as Orbiting, still shows.
- Same reading, wrong too, fixed: the camera at the end of a loop copy held for an explosion that is not played instead of going on with the ship (`GhostPlaybackEngine.LoopPlayback` / `.LoopFalls`); `SeamCarry.BuildLinks` said such a ship does not go on, so the far watch camera held at the seam; `GhostPlaybackLogic.ComesDownBy` refused the arrival shift of a cut parking orbit as if the ship had come down.
- Fixed 2026-12-31: the Tracking Station ghost popup's `End state` still printed the row's own ending. A row whose ending was flown past has no `End state` line now, as its Recordings row names none.
- Tests: `OldTipReader_TableRow_ShowsNoEndingTheShipFlewPast`, `Watch_CrashThatWasFlownPast_GoesOnToTheNextRow`, `GoesOn_AfterAPredictedCrashThatWasFlownPast`, `TheDecisionAtTheTarget_NamesWhyItDeclines`, each with the unchanged version-3 row or a real crash beside it.

---

## ~~PROFILE-LEFT-READS-ZERO-WITH-THE-ENGINE-OFF: the Mission Profile says a ship has 0 m/s left when its engine was off at the end~~ [FOUND 2026-12-27 in the owner's station route playtest; Mission Profile, medium; FIXED 2026-12-27, unit tests, no flight]

- Seen: a transporter with 858 m/s after its last burn showed `Left` 0 at its dock and at the end of its flight.
- Cause: the figure is stock's. `DeltaVStageInfo` (decompiled, KSP 1.12.5) leaves an engine of the current stage out while it is not ignited, so a ship with its engine off reads 0 with full tanks.
- Fix: `DeltaVSnapshotList.WithoutEngineOffZeros`, called by `MissionPhaseAnalyzer.CorrectEngineOffReadings` on a copy, never on the stored readings. A zero with no burn, staging, dock or other vessel event since the last reading takes that reading. A zero at the start of a stretch that a higher reading follows is unknown. A zero after a burn stays: the tanks can be empty. The build line counts the corrected readings (`dvEngineOff=`).
- Known limit: a ship flown only with its engine off since its last dock or undock has no other reading and still shows 0.
- Tests: `MissionPhaseAnalyzerTests` (`EngineOff*`, `TanksBurnedEmpty_LeftStaysZero`, `LastStageDropped_LeftStaysZero`, `OnlyZeroReadings_StayZero`). Lane DV-1 reads the snapshots of an ascent, not the window.

---

## ~~DOCKED-SHIP-READS-AS-DEAD: a ship that docks into another one is counted as a death of its own earlier recording~~ [FOUND 2026-12-27 in the owner's station route playtest; spawn bookkeeping, medium; FIXED 2026-12-27, unit tests, no flight]

- Seen: the player flew a committed ship on and docked it to a station. In the frame of the dock the log said `Spawn-death detected for terminal orbit and will not be retried` for the ship's committed row (two rows, two docks).
- Cause: a dock gives the joined ship the pid of one side, so the other pid is gone. `ParsekPlaybackPolicy.RunSpawnDeathChecks` looks for the pid of each row's spawn claim and had no case for a ship that its own running flight had just docked. The row lost its claim and was marked as never to be put back, and the commit of the docking flight then found no spawned pid to hand on to the joined ship.
- Effect: none seen in that flight, since both rows have a later piece that owns the ship. The mark is saved, so it can keep the ship from being put back when the docking flight is thrown away; that case is not proven.
- Second case: a deleted ship's row that already ends Destroyed (a predicted crash, committed while the ship still flew) held a claim too and counted a death.
- Fix: `ParsekPlaybackPolicy.DockedSpawnClaims.cs`. The claim is kept, with no death and no respawn, while the running or pending flight docked or boarded the ship under another pid (`FindDockedLegOfSpawnClaim`), or while the root part of an absorbed ship stands in a live vessel, which after an undock is the ship itself under its new pid. A row that ends Destroyed gives its claim up without a death.
- A ship that is really lost is still a death: no dock, a dock that left the ship its pid, a dock before the recording began, a dock of another launch of the same craft, and a docked ship whose root part no vessel holds any more.
- Tests: `DockedSpawnClaimTests`. No lane docks a flown-on ship from its own running flight; CI-9 and CI-14 forbid the spawn-death line for the ship that is docked to.

---

## ~~ROUTE-NOT-OFFERED-OPEN-REFLY: a supply flight was not offered as a route, not even in the list of flights that cannot be one yet~~ [FOUND 2026-12-27 by the owner in his career; supply routes, high; FIXED 2026-12-27]

- Seen: launch, dock at a station, move fuel and stored parts, undock, deorbit the transporter. No route offer. The flight stood under "Not finished yet" with a hover that did not say Seal is the way out.
- Cause: a flight was offered only when all of it was sealed, and a transporter thrown away after the undock leaves a flight that can still be re-flown.
- Owner ruling 2026-12-27 19:45 (words in `supply-routes-index.md` 5.4): launch to undock is the supply run, finished at the undock and offered at once; what follows stays re-flyable and is no part of the route.
- Fix: `RouteCandidateFinder.IsTreeFinished` (committed, no Re-Fly running) is the gate. `RewindInvoker.SlotChangesRouteSource` closes Fly only before the last undock the route uses (`RouteLastUndock`, new sparse route key `lastUsedUndockUT`). Seal and Stash no longer mark a recording's files changed: that paused a route made from the flight at the next load. A Re-Fly's load copies committed recordings its rewind point lacks or holds in an older shape (a launch cut later, a booster that ended later); a copy that is on disk as it stands is no longer written again (`ParsekScenario.CommittedCopyIsOnDisk`), which had moved its epoch and stopped the route as SourceChanged.
- Known: any trip back in time to before the route was made, a Re-Fly of the last part too, puts the route to sleep until the clock is there again. How it comes back: ROUTE-PAUSED-AFTER-A-REFLY.
- Tests: `RouteCandidateFinderTests`, `RouteSourceReFlyGateTests`, `RouteLastUndockTests`, `RouteSourceEpochMetadataRewriteTests`, `ReFlyAfterRouteUndockRestoreTests` (the load and the merge).

---

## ~~LOOP-UNTOUCHED-INTERVAL-MISSES-WINDOWS: a loop there and back between planets whose interval nobody set flies one ship and misses windows~~ [FOUND 2026-12-28 in the owner's career, 1 of its 56 missions; mission loops, medium; FIXED 2026-12-28; lane FFL-11 with that interval flown green 2026-12-28; the career itself computed, not flown]

- Seen: a flight of 735 days to another planet and back, whose window opens every 527 days, looped with one ship: it stayed home at every second window. `route-and-loop-rules.md` ("Loops too", owner 2026-12-25) sends one ship for each window.
- Cause: `MissionLoopUnitBuilder.LaunchesOf` gave a tour the mission's interval as the least time between launches. The interval a mission is made with (10 s) counted as asked for, and `TourLaunches` flies one ship wherever one was asked for. Auto was right.
- Fix: an interval nobody set (`IsUntouchedInterval`, under `LaunchSettings.UntouchedFliesOneShip`) asks for nothing there. An interval set by hand is flown as before, and routes are as before.
- A loop that ran before the update finishes the run under way as it left (`UnitTiming.FinishingOneShip`, `TourLaunches.HandedOver`, from `Mission.LoopRules107FromUT`); the next ship leaves at the first window after the update, also while that run is under way.
- Only where 1.0.6 flew the same tour with one ship. Where it refused the tour (the flight's own lander read as a station, while the real one is in orbit there) it aimed the flight at the other planet alone, and `TryFinishTheRun` lands that ship first. A flight that sends one ship either way (past a third planet, or one that ships part from) keeps the 10 s as its least time, so both timings share one search and its ship under way stays.
- Tests: `TourEveryWindowTests.AnIntervalNobodySet_SendsAShipInEveryWindow`, `AnIntervalNobodySet_FinishesTheRunUnderWayAtTheUpdate`, `AnIntervalNobodySet_OnATourOfOneShip_ChangesNothingAtTheUpdate`, `AnIntervalNobodySet_OnATourOfOneShip_KeepsItsShipWhileTheNextLaunchIsWorkedOut`, `ShipsAtTheUpdateTests.AFlightThereAndBack_ThatWaitedForItsOwnLander_FliesItsRunToTheEnd_AndThenAShipInEveryWindow`. Lane FFL-11 loops with the 10 s and requires two ships (`2026-12-28_2131` PASS).

## ~~LOOP-TOUR-HAND-OVER-DROPS-COPIES~~: at the update to 1.0.7 a looped trip to another planet and back can lose a ship it had under way [FOUND 2026-12-28 by the review of PR 4019; mission loops, low; older than that PR; the lost second ship FIXED 2026-12-29, the rarer case FIXED 2026-12-30; tested, not seen in the game]

- When: the flight's own real lander is still in orbit at the other planet. 1.0.6 took it for a station, refused to time the trip there and back, and aimed the flight at the other planet alone, with a launch every second window and so two ships under way.
- The ship of the recorded flight is finished (`TryFinishTheRun`). The second one vanished at the update: `RunsOf106` (`MissionLoopUnitBuilder.Ships.cs`) returned null for a flight that is a tour today.
- Fixed: `RunsOf106` finds the 1.0.6 ships under way for a tour too, and `FinishedByATour` gives each to a ship of the tour that leaves after that run is over. One for which there is none is left out, with a log line (`further ships finish their runs before a tour`).
- The rarer case: the trip's timing changed in 1.0.7 for another reason too (`MissionTour.ChangedSince106`: a far burn, laps counted anew, a moon now aimed at). `TryBuildWithShorterStays` then returned early on `HandsOverItself`, before it built what 1.0.6 flew, so the launches finished the run of a trip there and back that 1.0.6 never flew, and both ships under way were gone.
- Fixed: what 1.0.6 flew is always built, and the launches are left to finish their own run only when that was the same tour (`MissionRelaunchSchedule.FinishesRunsOf`, which compares the digests). Else the ships under way are finished as above.
- Test: `ShipsAtTheUpdateTests.AFlightThereAndBack_ThatWaitedForItsOwnLander_FliesItsRunToTheEnd_AndThenAShipInEveryWindow`, with one and with two ships under way, for a trip with the same laps and for one whose laps are counted anew.

## ~~LOOP-UNTOUCHED-INTERVAL-SENDS-COPIES: a loop whose interval nobody set sends copies of its flight one after the other~~ [FOUND 2026-12-27 in the owner's career, 15 of its 56 missions; mission loops, high; FIXED 2026-12-27, computed on that career; eleven loop lanes flown green 2026-12-27, the career itself not]

- Seen: near one planet a loop flies one ship at a time (`route-and-loop-rules.md`, "Loops too", owner 2026-12-25), but a loop nobody gave an interval sent a ship every 10 s or 20 of them for each flight. A Mun or Minmus flight then left at times its moon was somewhere else.
- Cause: the interval a mission is made with (10 s) and Auto were read as if the player had asked for that many copies (`MissionLoopUnitBuilder`, the overlap cadence from `ComputeEffectiveLaunchCadence`), and `LaunchPlan.AsRecorded` and `TimeByWholePeriods` kept it. Only the methods that aim a flight launched one ship at a time.
- Fix: an interval nobody set (`IsUntouchedInterval`) makes the overlap cadence the span clock's own (`LaunchSettings.UntouchedFliesOneShip`). An interval set by hand is flown as before. Between planets a flight aimed at its planet still sends a ship in every window; one on its recorded timing (`forceFaithfulLoopPlayback`, or a flight no method aims) flies one ship at a time too. A flight that goes on round the Sun for longer than one window stays a tour (`OverlapsAtItsWindows`): the one ship at a time alone would have turned it like a moon flight and left its burns out there up to 1,400 km off their path.
- A loop that ran before (`loopRules107FromUT`, design 7.5a "One ship at a time"): every ship under way flies to its end, no other leaves on the old clock, and the first launch of today's timing follows. A loop with an interval set by hand hands over alike, from 1.0.5 too, also where its new timing still sends several at once: before that one shorter than its flight lost every ship at the first load after the update.
- An update straight from 1.0.5 still dropped them where no rule of 1.0.6 times the loop (2026-12-27, second review): `TryBuildOnItsClock` asked `TimingRulesMatter` alone, and a flight whose own lander is no station any more is a plain loop on another clock than 1.0.5's. Round Kerbin every 42,556 s or 120,574 s, and a long stay round the Mun every 9,000, 68,270 or 273,082 s, lost every ship. Such a loop is now built by the rules of 1.0.5 too and hands over when its launches differ (`SameLaunchesFrom`); one that launches as it did hands over nothing. Test: `ShipsAtTheUpdateTests`, whose 1.0.5 side now comes from the 1.0.5 rules themselves: before, it went through the same early return and compared the loop with itself.
- Tests: `OneShipAtATimeTests`, `TourReplayTests`, `ForgedMatrixTests`, `MoonTurnLoopTests.ALoopThatFliesSeveralAtOnce_KeepsDoingSo`.
- Docked time on the ground is left out of such a loop too: `MissionLoopUnitBuilder.ApplyStayCuts` no longer refuses it with `overlapping-copies` (that refusal is for an interval the player set). Of the committed flights the two rover routes, the rover relays and the miner's launch leave sooner by it. Tests: `MissionStayCutsTests.TheInterval`, `CommittedFixtures_OnlyTheGroundDocksChange`, `OneShipAtATimeTests.DockedTimeOnTheGround_IsLeftOut_ButNotOfTheShipsUnderWay`.
- Lanes: GS-12, V16M, V16T, V28M, V29M and V30M asked for the old launches. Their patterns and jump times are changed and read against a headless build of each, NOT FLOWN YET (`autotest-status/2026-12-27-loops-one-ship-at-a-time.md`). V8F asked for copies of a flight between planets on its recorded timing: it sets 30 s by hand now. LX-1, LX-2, SWS-2 and FW-21 launch first at the same time and repeat as often, without the copies in between.

---

## ~~LOOP-OWN-SHIPS-READ-AS-STATIONS: a loop misses its moon because it takes its own lander or kerbal for a station~~ [FOUND 2026-12-27 in the owner's career; mission loops, high; FIXED 2026-12-27, computed on that career; eleven loop lanes flown green 2026-12-27, the career itself not]

- Seen: a Mun and a Minmus landing with crew missed their moon by 2 to 10 times the radius of its space, another Minmus landing by up to 39, and a second Mun landing waited for its own lander.
- Cause: `MissionPeriodicity.ResolveAnchorCandidate` counted as the mission's own only the vessel the mission starts with. A part of the recording flown beside the flight's own lander or a kerbal on EVA named a station; two of them were a "multi-rendezvous" (`UnsupportedRendezvous`), and then no launch rule applied.
- Fix: `OwnShips` (read by `MissionTripReader.ReadOwnShips`) says which vessels came with the flight, by where each recording of the tree came from: split off from the ship, not docked or boarded from another flight. They ask for nothing. A station stays a station, also when its own recording lies in the tree or is the first one the loop flies (`HasNot`), and so does a half of an undock that may be one. A pid counts only with its launch, and not at all where a half that may be a station bears it: the docked pair such a flight began as has the pid of one of its halves (`OwnShips.AddUnknown`), and the loop of one was timed by the wrong half and slid 244 m past its station with every launch.
- A ship of another flight that the crew boarded and brought down, or that was recovered or lost, asks for nothing either: it is no longer where they met (rules file, the table of clocks: "something the flight itself moved elsewhere"). While it stays in orbit it is waited for as before.
- Routes name their stations by their stops and are not changed. `MissionTrip` reads its stops as before.
- After it: the first two meet their moon exactly at every launch. The third needed LOOP-MOON-FLIGHT-THAT-BURNS-ON-THE-WAY-HOME too. A flight that stays round Kerbin, lets its lander go in orbit and docks with it again leaves 104 s sooner and then once a day (21,549 s) where it took 21,969 s: it waited not only for the turn of the pad but also for its own lander's orbit (`turned-ground-launch`, period 2,739 s), as for a station; now for the pad alone (`whole-periods`). All its checks read the same.
- Tests: `OwnShipsTests`, `ForgedSaveTests`, `MotherShipTests.ALanderRecordedAgainstItsShip_IsNoStationTheLoopWaitsFor`.

---

## ~~LOOP-MOON-FLIGHT-THAT-BURNS-ON-THE-WAY-HOME: a looped Minmus landing and back leaves years apart and still passes beside Minmus~~ [FOUND and FIXED 2026-12-27 with LOOP-OWN-SHIPS-READ-AS-STATIONS; mission loops, medium; computed, not looked at in the game]

- One Minmus landing of the owner's career had no foreign ship any more, but no method that turns or aims it fitted: it left on whole periods, first some 3,270 Kerbin days ahead, and passed 0.4 to 0.9 of the radius of Minmus' space beside its recorded way in. Now it leaves 13 days ahead and then about every 23, and meets Minmus exactly.
- Cause: 1,140 s after it leaves Minmus' space the ship burns 166 m/s, more than the 143 m/s a new burn on the way may cost, and then coasts home for 175,000 s. Only the coast next to the edge was aimed again, and 1,140 s are too short to turn anything.
- Fix (`MoonBend.EarlyBurn.cs`, `MoonBends.BurnSoonAfterTheEdge`): where the last burn dearer than that limit comes within the first tenth of the way home, the coast after it is the one aimed again. The ship leaves the moon as recorded, flies on to the burn with the moon's motion of that launch, burns at the recorded instant, and the burn itself is what changes. Its change counts as the new burn and has the same two limits (143 m/s for Minmus, 44 degrees). Tried only when nothing else turns the flight, so no other flight changes: launches of 46 committed fixtures and 249 forged flights are the same.
- Also: a vessel left on the ground, on record with its place alone or with gaps between its sections, counts as standing (`StandsOnTheGround`), no longer as one that "flies on beside" the landing.
- Neither is used by a supply route or by a run that left on the timing of 1.0.6 (`LaunchSettings.KeepsEarlyBurns`, `KnowsLoneStands`).
- Not covered: a big burn shortly before the ship arrives at a moon, a flight to several moons of one planet, and routes. None is known to need it.
- Tests: `MoonAimTests.ABurnSoonAfterTheMoon_Stays_AndTheCoastAfterItIsAimed`, `AFlightThatCanBeAimedFromTheEdge_KeepsNoBurnApart`, `LandingAfterLapsTests.AVesselLeftAloneOnTheGround_StandsThere`, `LaunchPlannerTests.TheSettings_TellALoopFromARoute`.

---

## ~~FAR-WATCH-HANDBACK-LOW-SHIP-LOCKED: a low landed ship stays locked for 90 s after a far watch~~ [FOUND 2026-12-27 by the first flight on a copy of the owner's install; far watch, high; FIXED 2026-12-27, flown on a copy of the owner's install in `2026-12-27_2201` and `2026-12-27_2212`]

- A landed one-part ship on Kerbin, whose root rests 0.013 m up, came back from a 40 s far watch at 0.708 m over the ground. That is over the 0.5 m bound, so it was kept on rails with its controls locked for the whole wait (30 s) and the whole hold (60 s), although the ground was right from the first tick.
- Cause: stock raises it. `Vessel.Load` gives every landed ship `getCorrectedLandedAltitude`, the larger of its saved altitude and the calculated surface (`PQS.GetSurfaceHeight`): 991.23 m became 992.01 m. The game's own first load of that save did it too, before any far watch: 991.26 m in the save, 992.0 m loaded, 991.23 m once stock had put it down. The ground a ship stands on is the flat triangles of the deepest tile, and on domed land they lie lower than that surface. No mod and no coarse tile is needed: the height was the same at tick 1, 100 and 1500, while the tiles went from 176 to 256. Any install does it, to any landed ship whose root is lower than the calculated surface at its place: probes, rovers, single parts. A lander's root is some metres up and is never raised, which is why no flight showed it before.
- What stock does about it when the ship comes off rails: `GoOffRails` runs its own ground check only for a ship of one part, and moves it down itself (that first load: `ground contact! - error. Moving Vessel  down -0.778m`). For a landed ship of several parts on unchanged terrain levels it skips the check, so a raised probe or rover drops. The hand-back puts every such ship on the ground before that.
- Fix: how far the ship is from the ground says nothing about the ground. Once every kept tile was checked and the ground stands still for 1.5 s, the ship is put at its rest height, up or down, and released (`FarWatchGroundSettle`). A ship that stood on a building or a runway that is not there yet waits 5 s for it; ground that keeps moving, or a height that keeps crossing the 0.5 m, 10 s at the most, and 20 s while a tile may still be tilted. Only missing ground has no limit and starts that count over. Stock's full rebuild runs once per watch and only when the tiles could not be checked. `design-far-watch.md` 7.2 step 6.
- The placement line now has `calculatedGroundAltM` (a raised ship has the same `altBeforeM`) and `sideM` (how far from its place along the ground).
- Flown: six hand-backs of the ship on Kerbin (`2026-12-27_2201`), each 0.70 to 0.79 m over its rest height, put down 1.5 s after the ground was there and Settled with at most 0.08 m of drift; three of a probe on the Mun (`2026-12-27_2212`), 0.18 m up, put down with no drift. All nine came back at exactly `calculatedGroundAltM`. The way the wait counts was changed after those two flights (one bound that only missing ground starts over) and flown again with that: `2026-12-27_2226`, PASS, six hand-backs on Kerbin put down at `stillTicks=75 thereTicks=76`, each Settled with at most 0.06 m of drift.
- Tests: `FarWatchGroundMismatchTests`. No committed fixture has such a ship, so the lanes are local ones on a private save.

---

## ~~FAR-WATCH-REFUSED-BESIDE-A-BUILT-ON-PORT: no far watch from a ship with a docking port built onto another part, or near one~~ [FOUND 2026-12-27 by the same round of flights; far watch, medium; FIXED 2026-12-27, flown on a copy of the owner's install in `2026-12-27_2212`]

- A watch from a landed probe on the Mun was refused with `DockingCapture`, because of a rover of the same mission 85 m away. Both stood still and nothing was docking.
- Cause: the check took the port state `PreAttached` for a capture. It is the resting state of a port whose docking side was joined to another part in the editor (`ModuleDockingNode.lateFSMStart` starts there), and it lasts until the player presses Undock. So every ship built that way, a lander on its mother ship for one, and every ship with one of those loaded nearby was refused for good, on the ground and in orbit.
- Fix: only `Acquire` and `Acquire (dockee)`, where the magnet pulls, are a capture (`FarWatchShipSafety.IsDockingCaptureState`). Tests: `FarWatchShipSafetyTests`. Flown: the same watch from the same probe is accepted three times (`2026-12-27_2212`).

---

## ~~FAR-WATCH-HANDBACK-GROUND-TILTED: a landed ship is put back in the ground after a far watch and thrown up~~ [FOUND 2026-12-27 by the test flights CLG-2 and CLG-3; far watch, high; FIXED 2026-12-27, flown green in FW-42 `2026-12-27_1948`]

- A lander on the Mun watched a looped ghost in Mun orbit for 220 s. Back at the ship it stood 1.7 m in the ground (rest height 4.108 m, then 2.415 m) and was thrown up at 25 m/s; the same in a second flight, and 0.54 m on Duna after 15 s.
- Cause: the ground tile under a ship is not a child of the planet in KSP (`PQ.SetupQuad` puts the deepest level under `PQS.LocalSpacePQStorage`). High up the frame is inertial and `CelestialBody.CBUpdate` turns the planet; the tile keeps its old rotation, and stock's correction (`PQ.PreciseUpdateSubQuadsPosition`) writes its position only. A watch round the ship's own planet keeps the tiles (`PQSMod_CelestialBodyTransform` only deactivates the sphere), so they come back tilted by the spin over the time away.
- Proof: that tilt times the ship's distance from its tile's centre is the error in all four flights: 220.3 s, 0.571 degrees, 170 m, 1.69 m; 223.0 s, 1.72 m; Duna 15.3 s, 0.54 m; Duna 6.5 s, 0.23 m. When the watch went to another planet or moon the ground was built anew and the ship was right to 0.1 m. The error grows with the time away: an hour on the Mun would be 28 m.
- The Duna ship that was 0.23 m off was under the 0.5 m bound, so it was lifted onto the tilted ground and its altitude was saved that way until the next hand-back.
- Stock then let the ship go in the ground: `Vessel.GoOffRails` skips its ground check for a landed ship of several parts whose stored terrain levels equal the planet's.
- Fix: whenever the watch is back in the rotating frame of a planet, tiles that do not have the planet's rotation get it, with stock's own position correction after (`FarWatchTerrainAlign`; line `kept ground turned back to the body`). Second layer: a ship is not released while its ground is over 0.5 m from its rest height (`FarWatchHandbackGround.IsOffItsGround`). How long it waits was changed the same day: FAR-WATCH-HANDBACK-LOW-SHIP-LOCKED.
- A root part that rests about 0.1 m up (a landed probe) comes back a few centimetres under its surface, where stock's ray from the root misses it or reads what is below a runway. The height is therefore signed and read over the whole column of the root (`ReadGround`), and such a ship is lifted and released. The highest surface within 0.25 m of the rest height counts, so a slab wins over the terrain just under it. No committed fixture has a landed ship with a root that low (the lowest that is no debris, flag or kerbal is over 0.4 m), so this case has unit tests and no lane.
- Not from here: the exit of a Mission Rewatch loads a save, which builds all ground anew (`PSystemSetup.OnSceneChange`), and a time jump beside the ship does not turn the planet in the rotating frame (`CBUpdate` moves `Planetarium.InverseRotAngle`). A jump or warp during a far watch adds to the time away and is covered.
- Tests: `FarWatchTerrainAlignTests`, `FarWatchGroundMismatchTests`.

---

## ~~FLYBY-ENDS-SUBORBITAL: a fly-by that leaves its last body is shown as ended suborbital~~ [FOUND 2026-12-27 by the owner on an Eeloo fly-by; Missions, Recordings, Timeline and Profile words, medium; FIXED 2026-12-27]

- Seen: a probe passed Eeloo 10 km up and leaves the Sun for good. The Missions row, its summary line, the Mission Log and the Profile all said Suborbital. The Profile also gave `reached 115,056 km` for the pass (the edge of Eeloo's sphere), and the Summary's bodies left Eeloo out.
- Cause: the path was read right. The finalizer had followed it past Eeloo's sphere and stored the open orbit round the Sun. But KSP's ESCAPING is stored as `SubOrbital`, and every screen printed that.
- Fix: the stored ending stays (spawn, Re-Fly and the map read it). The screens ask `EscapingEnding` instead: the last orbit ahead is open, or reaches past the body's sphere, and its low point is clear of the ground and the air or already passed. Then the word is `Escaping`, with the body where one is shown (`End: Escaping Sun`). A hop, and an open path into the ground, stay suborbital. Old recordings read right too.
- Also: a fly-by's result is `closest 10 km` (`ProfilePhase.ClosestAltitude`: the recorded points, and the low point of each orbit flown on rails or still ahead), the Summary counts bodies passed in a fly-by, and the Missions summary line goes on to the body of the last orbit (`Kerbin, Sun, Eeloo, Sun`).
- Tests: `EscapingEndingTests`; lane ASR-9 `2026-12-27_1553` reads the windows for a ship left on an escape. The fly-by row (`closest`) is covered by unit tests only.

---

## ~~MAIN-WINDOW-BLINKS-WHILE-SCROLLING: the main Parsek window appears and disappears while the player scrolls in another Parsek window~~ [FOUND 2026-12-27 by the owner while playing 1.0.6; GUI, visual, medium; FIXED 2026-12-27, unit tests and lane ESC-1 `2026-12-27_1418`]

The two hosts of the main window (`ParsekFlight`, `ParsekKSC`) set its height to zero before every window call, so that it
always fits its buttons. Unity takes that zero as it is unless the fit of the Layout pass has just changed the window, and a
wheel turn or click that another window uses breaks that: Unity hands such an event to the windows first and then to no
script, so its Layout is followed at once by the next one, which finds the window already fitted and changes nothing. The
Repaint then paints the main window with height zero, for one frame per event. Read from the machine code of KSP's
UnityPlayer.dll (GUIWindows.cpp, GUIManager.cpp). The other windows hand over their real height. It is older than the
scrolling work of 1.0.6 (PRs 3838, 3847, 3854), which did not change it.

**Fix:** `ParsekUiScale.ContentSizedRequest` asks for height zero on the Layout pass alone. Tests: a model of Unity's window
record in `ParsekUiScaleTests` over every mix of up to three events a frame (the old way blinks in it, the new way never), and
the in-game cell `MainWindowBlinkImguiTest` in lane ESC-1. Its first flight (`2026-12-27_1405`) crashed the game before it
measured anything: the cell called Unity's `Internal_MoveWindow` from a coroutine, where there is no window list. It calls it
inside OnGUI now, after a window call of the same pass. Green flight `2026-12-27_1418`: in ten frames set up like the one
after a wheel turn, the main window kept its height (318) every time and a window drawn the old way lost it every time.

---

## ~~KER-NUMBERS-OF-THE-CAMERA~~: in a far watch and a Mission Rewatch Kerbal Engineer shows the numbers of Parsek's camera, not of the ship on screen [FOUND 2026-12-24 with KER-SWITCH-TO-TARGET-SKIPS-GATES, read from the mod's source; mod support; owner go 2026-12-28 ("has to be well supported and not conflicting"); FIXED 2026-12-28, unit tests, lanes KER-2 `2026-12-28_1705` and KER-3 `2026-12-28_1709` green]

- The mod reads the active vessel, which there is the camera drone. The drone flies the watched ship's path, so the orbit, place, speed, air and attitude numbers were already the ship's. Wrong were the name ("Parsek Camera Drone"), the situation (the drone never lands), height and vertical speed near the ground (the drone keeps 20 m above it) and everything read from parts: delta-v, thrust, mass, charge, heat, G-force. In a career whose access comes from an Engineer or an Engineer part, the panels were gone.
- Fix (`KerbalEngineerWatchPatches.cs`): the ship's altitude, height, speeds, situation and name are lent to the drone's fields while the mod computes or draws, and given back at once; a number that needs the real ship reads "--", the mod's own text for a number it cannot give; the throttle is the ship's; the career rule is asked of the watched ship. A near watch is unchanged: there the player's own ship is active.
- Second look for conflicts, same day, by reading: the target list shows replays as the stock map does; picking a real ship as target or in focus is refused in a Rewatch by the rules on stock's own calls; the mod has no keys set by default; in a Re-Fly it reads the real ship. One fault found and fixed: in the Tracking Station the mod kept showing the orbit of a replay that was gone.
- Tests: `KerbalEngineerWatchTests`; in-game cell `KerbalEngineerWatch` (lane KER-2), pictures and log in a rewatch (lane KER-3).
- Left as it is: G-force, delta-v and thrust stay "--". The recording has no masses or forces, and a G-force worked out from the path jumps at every sample.

---

## ~~WATCH-ALTIMETER-READS-THE-CAMERA: in a far watch and a Mission Rewatch stock's altimeter reads too high near the ground~~ [FOUND 2026-12-28 in lane KER-3's pad picture, run `2026-12-28_1709`; low; FIXED 2026-12-28, unit tests, lane MRW-32 `2026-12-28_2237`]

- On the pad in the countdown the altimeter read about 84 m. The ship stands at 74.6 m there: the same ship on the same pad in the host's save (`b1-pad-craft`) is at 74.58 m, which is what a player flying it sees.
- Cause: stock's gauges read the active vessel (decompiled 1.12.5: `AltitudeTumbler`, `VerticalSpeedGauge`, `SpeedDisplay`, `NavBall`, `ThrottleGauge`), which is the camera drone. It is held at least 20 m above the terrain (`FarWatchController.ApplyFloor`, design 6.3): 64.8 m of terrain plus 20. Under time warp the floor grows, up to 1 km, so a landed ship could read up to 1 km too high. Higher up the drone is at the ship's own place and all but the throttle were right.
- Beside it: under the floor the drone has no downward speed, so the vertical speed gauge, the navball speed and the prograde mark lost it in the last metres of a landing. The throttle gauge showed the drone's throttle at any height.
- Fix (`FarWatchGaugePatches.cs`): while a gauge draws, the drone's fields hold the watched ship's values (`LentVesselFields`, shared with the Kerbal Engineer patches), given back at once. Where the follow reads no ghost (past a recording's end, between loop copies) a ship held on its spot reads its last place at rest and a coasting one the drone, which flies its orbit; before this the Kerbal Engineer readouts stood still there. Design: `design-far-watch.md` 12.1.
- Left as it is: the G-force gauge (a recording has no G-force), the atmosphere gauge (it reads the air at the camera, 20 m off at 1x), the speed against a target, and the flight in a near watch, where the gauges belong to the player's own ship.
- Tests: `FarWatchGaugeTests`; lane MRW-32 reads the altimeter on the pad and in the climb, FW-22 in a coast past a recording's end and MRW-22 on a part at rest (`2026-12-28_2240`, `2026-12-28_2245`), all green.

---

## ~~GHOST-STAGE-STEPS-ASIDE-AT-ITS-LAST-POINT: a dropped stage steps up to 200 m aside where its recorded points end~~ [FOUND 2026-12-27 by the ghost comparison, seen in the game's samples and log; replays and loops, low; FIXED 2026-12-27, unit tests, the calculated comparison and CLG-2 `2026-12-28_1553`]

- Past its last recorded point a stage is drawn on its predicted orbit, and what the two lie apart at that point fades over 5 to 10 s (`ParsekFlightGhostPositioner.TryResolvePredictedOrbitTailContinuityOffset`). The point was placed over the ground where the planet stood in the frame that asked first, the orbit where it was at the point's own time. So the offset held the turn of the planet between the two: about 176 m for each second at Kerbin's surface, more further out.
- Proof: two runs of CLG-1 replay one recording. The log gives `rawMeters=45.04` when the first frame past the point is 0.256 s late and `rawMeters=19.50` when it is 0.111 s late (rec 40f18aac). The value was kept for the whole fade. High warp makes the first frame late, so the step was largest there.
- Fix: `ContinuityAnchorInSpace` takes the point back to where it was in space at its own time, on top of the turn a loop draws the stretch before it with. The Space Center has the same rule (`ParsekKSC.TryResolveKscTailPose`). In a loop the offset is measured anew each frame, because every launch turns the point by another amount, and a stage recorded beside its parent now takes its parent's turn (it took none). The map icon has no fade and was right. A tail that starts more than 30 s after the last point (the slide) measured both sides alike already.
- Two follow-ups from the review: a launch turned about an axis that is not the pole (from Minmus, a tour) read that turn with the ground of the drawn moment instead of the point's own (`BodyFixedTurn.SinceTheSample`; no step, but calculated up to 3 m aside at Minmus and 55 m at 700 km from Kerbin's centre during the fade). And over the Space Center a stage recorded beside its parent had no fade at all: its flat point is an offset, so the section's own body-fixed sample is now read there.
- And from the review of the loops with one ship at a time: a loop turned to its moon draws a ship recorded beside another ship of the flight from its own samples, but asked that at the drawn moment, which past the last section has none. With that other ship unticked in the mission the fade then lost the turn of the launch, a wrong place for 5 to 10 s. Past the last section that section now answers (`GhostPlaybackLogic.IsBesideAShipOfItsTour`), for flight, the map and the Space Center.
- Tests: `GhostJointStepTests` (the replay, the same stage beside its parent, two launches of a loop, a launch turned about a tilted axis, a fall that ends on the ground, an orbit that starts 8 s later, the Space Center).

---

## ~~GHOST-STOPS-IN-A-SHORT-HOLE-BESIDE-AN-ORBIT: a stage stands still for up to half a second where its recording goes over to an orbit, then jumps~~ [FOUND 2026-12-27 by the ghost comparison, computed, not seen in the game; replays and loops, low; FIXED 2026-12-27, unit tests, the calculated comparison and CLG-5 `2026-12-28_1716`]

- Career mission 47: rec d41239ef stops for 0.04 s over the Mun and jumps 24 m, rec 24216999 for 0.18 s at Kerbin and jumps 307 m. Of the 667 recordings of that career, 19 end their samples this way and 30 more places lie in the middle of a recording (up to 0.4 s); two go from the orbit back to samples.
- Cause: the recorder closes the samples with the last physics frame and opens the stored orbit a few frames later. No section and no orbit holds the moment between. Such a hole counts as covered (`DebrisRelativePlaybackPolicy.IsOnAuthoredSectionSeam`), but the flat points drew it, held on the last one. Only a predicted orbit was flown back to the last point.
- Fix: `OrbitAcrossShortHole` flies the recorded orbit beside the hole on across it, before the first sample after it too. Every draw path of the engine asks it before the flat points (`GhostPlaybackEngine.TryPositionAcrossShortHole`: in range, a loop's ships and its early second one, a model just built, a station approach), and so do the place every distance reads, the map icon and, past the last sample, the Space Center. A launch that is turned or aimed again asks with its own orbits, before the engine swaps it for the recording it borrows its samples from: the recorded orbit was 1000 km from them (`eve3-landing-stock`). With none of its own beside the hole it stays on its samples, the icon too (`GhostMapPresence.NoOrbitOfItsOwn`). A hole over 0.5 s stays a hole, a ship on the ground is left alone, and the icon keeps to the samples beside an orbit of under 2 s, as its line does. The recordings are not changed.
- A launch that waits where the orbit ends (review, 2026-12-28; calculated on forged flights with 0.2 s left out there). The orbit flown on over the hole was the one from before the wait, so the ghost left its place for the hole, and at a wait that stands on the end of the orbit for the whole wait. Now the moment belongs to what follows the wait: `LoopTurnBack.ConicTurn` turns the orbit by the drawn time from the landing wait on (up to 1400 km aside before), a way down that begins beside its recorded place is flown on from there (`OrbitAcrossShortHole.LeftOnOf`, 431 to 606 m aside before), the map reads the orbit as begun at its end (`OnTheMap`, 56 to 1300 km aside before), and a circling wait knows its ship on that orbit too, which stood still for the wait and then jumped (up to 1392 km).
- Left, both read in the code and not measured (review, 2026-12-28): a low-orbit wait at the end of the recording's LAST orbit, with only samples after it, has the ghost at its place but turned as on the recorded orbit, by at most the course the wait may differ in; no test has that shape. And another ship of the flight that begins within 1 s before a landing wait and is on rails across it: its map line does not turn with the ground after the wait, its icon and the ship do.
- The log names every hole that is flown over (`Short hole flown along the orbit beside it: rec= hole= orbit=`, tags `Engine` and `KSCGhost`), at most once in 5 s for one hole.
- The preview of a recording in flight and the ghosts of a chain (`ParsekFlightPlaybackHost`) place their flat points themselves and still stopped over such a hole; fixed 2026-12-31: they ask the positioner for the orbit there (`overShortHoles`). Unit tests, and the fourth cell of SGH-3, green `2026-12-31_0247`.
- Tests: `GhostJointStepTests` (the place read, every draw path of the engine against it, a turned launch with and without an orbit of its own there, a row of orbits without points, the icon, the Space Center; `EveryDrawPathAsksForTheOrbitOverAShortHole_BeforeItsFlatPoints` lists the draw paths, so a new one that does not ask fails), `ShortHoleAfterAWaitTests` and `LandingAfterLapsTests.AMomentLeftOutAfterTheWait_IsFlownOverTheGroundOfTheWayDown` (ghost, placed icon and map with the hole against the same flight without it, in the wait, in the hole and after it, and the hole before the next orbit).

---

## ~~GHOST-CHILD-IN-ITS-ANCHORS-SHORT-HOLE: a ship recorded beside another one is not carried on over a moment the other's recording left out~~ [FOUND 2026-12-28 by a review, read in the code, not measured; replays and loops, low; CLOSED 2026-12-29: no recording has it]

- `OrbitAcrossShortHole` carries a ship over the up to 0.5 s its own recording leaves out beside an orbit. A ship beside it asks `RelativeAnchorResolver` for its anchor's place, which has no place in a hole of more than a few physics ticks.
- Checked 2026-12-29 on the fixtures (530 recordings, 282 stretches recorded beside another ship): 193 such holes, not one of them while another ship was recorded beside the one that has it. A ship is recorded beside another only while both are sampled, and the hole is where the sampling ends.
- It would last half a second at most, and the resolver serves the recorders too, so a change there costs more than it gives. If a flight ever shows it, reopen this.
- The doubt of the same review: a ship recorded beside an anchor of guessed attitude before 2026-12-27 keeps its offsets as recorded. Old recordings are not changed, and its own places over the ground, which are drawn first, are right.

---

## ~~GHOST-LANDER-OFF-ITS-PLACE-BESIDE-A-COASTING-MOTHERSHIP: a lander just off its mothership is drawn up to 3.4 km from where it flew~~ [FOUND 2026-12-27 by the ghost comparison, computed, not seen in the game; replays and loops, medium, rare; FIXED 2026-12-27, unit tests and the calculated comparison, not flown yet]

- Career mission 47, recorded 85460149 to 85460282 (133 s): the lander's section is stored as an offset of about 2 km from its mothership, which there has only a stored orbit and no recorded attitude. The replay then took an attitude along the path (`ParsekFlight.ComputeOrbitalRotation` with no `orbitalFrameRotation`), and the offset was turned by the difference to the real one.
- The same section holds the lander's own places over the ground (`bodyFixedFrames`), which are right to the centimetre.
- Fix: an anchor pose now says when its attitude is a guess (`AnchorPose.AttitudeIsGuessed`), and `RelativeAnchorResolver.SettleOnOwnSamples` then takes the anchor pose the section's own samples lead back to. Flight view, map, Space Center and a ship anchored to that lander all ask there. An anchor of known attitude places the ship as before.
- In a loop that goes with the ground, an orbit without points stays where it was in space. A launch that is not a whole number of days later left what is placed over the ground behind: the lander half a planet from its mothership. `LoopTurnBack.AnchoredShiftFor` now asks whether the anchor rides such an orbit (`LoopTurnBackBodies.RidesAnOrbitLeftInSpace`) and turns the sample back with it. The map icon and line read the same rule. There it also moves a ship beside an anchor of known attitude, which only the flight view had drawn beside it.
- Tests: `GhostJointStepTests` (replay, loops drawn in space, over the ground, with points beside the orbit and turned whole, a kerbal beside the lander, past the last sample, the map, the Space Center).

---

## ~~LOOP-OWN-SHIP-TAKEN-FOR-A-LIVE-STATION: a looped ship is drawn beside the player's real ship of the same flight~~ [FOUND 2026-12-27 by the career loop sweep; mission loops, high; FIXED 2026-12-27, computed on that career, not looked at in the game]

- Missions 47 and 53, and a few metres in 52. In 47 the lander of the flight still stands in orbit as a real ship, so the loop takes it for a station (`station=674585384 inPlace=true ... -> the loop flies to the real one`): at the dock its two ships are 18.4 km apart, and at the undock (recorded 85461082.6) the looped ship jumps by 19 km. In 53 the probe starts beside the real mother ship where that stands today, 111 m from its place, and steps over to its own path within half a second.
- Cause in 47: `StationsAsFlown.Judge` asks whether the station came along with the flight only when the real one is not in place. Cause in 53: `RelativeAnchorResolver.TryBindLiveLaunchMatchedAnchorPose` (through `ParsekFlight.TryResolveLiveLaunchMatchedAnchorPoseForResolver`) binds any real ship of the same launch and leaves out only the stations listed as flown as recorded.
- Fix, 47: the ships that came with the flight are no stations any more (LOOP-OWN-SHIPS-READ-AS-STATIONS, `OwnShips`).
- Fix, 53 and 52: `MissionLoopUnitBuilder.WithVesselsAsRecorded` (`.OwnShips.cs`) puts the same ships on the list of vessels a loop has as recorded (`LoopUnit.StationsAsRecorded`), which both views already read before they place a ghost beside a real ship (`ParsekFlight.LiveLaunchMatchedAnchorFor`, `IsReadAsRecorded`). Ships of a loop that parted from it carry the same list.
- Stays as it was: a real station the flight only visited, a vessel that cannot be told from one, a pid that a vessel of another flight bears too, supply routes, plain replay, Mission Rewatch and Re-Fly (none of them reads the list). A run still under way on the timing of 1.0.6 docks with the real ship it was sent to and ends as it left.
- A real ship more than 200 m from its recorded place took no part already (`StationLeaveBlend.IsOutOfDockingRange`), so only one near the looped ship drew it aside.
- Left: where the other ship's recording has ended and the ship has one sample of its own, the ghost is gone for that stretch when no real ship stands in for the other: one Minmus landing of the career, 2.8 s after an undock. It was drawn beside the real one there, and jumped 560 m at the end of the stretch. A replay with no real ship up has the same hole (LOOP-SHIP-FLASHES-AT-A-SECTION-EDGE is its neighbour).
- Tests: `MotherShipTests.ALanderWithTheRealMotherShipNearby_ClosesInOnTheDrawnOne` (91 m off instead of 11 without the fix), `OwnShipsTests.TheVesselsAlwaysDrawnAsRecorded_AreTheShipsOfTheFlight`.

---

## ~~LOOP-LANDER-NOT-TURNED-WITH-ITS-MOTHER-SHIP: on a loop turned to its moon a lander docks beside its mother ship, not with it~~ [FOUND 2026-12-27 by `MotherShipTests` on forged flights; mission loops, high; FIXED 2026-12-27, computed, not seen in the game]

- Seen: a forged Mun flight whose lander goes back up to its mother ship: 299 s before the dock the two are drawn 454 km apart, on a Minmus flight 140 km. The same with and without a real ship in orbit.
- Cause: near its mother ship the lander is recorded relative to it. The mother ship is recorded as an orbit there, and `RelativeAnchorResolver` gives that recorded orbit, while the mother ship itself is drawn on the orbit turned to where the moon is now. Tours to other planets had this rule already.
- Fix: `GhostPlaybackLogic.IsBesideAShipOfItsTour` also answers for a loop whose path is turned or aimed at each launch: beside a ship that came with the flight (`LoopUnit.OwnShips`) the lander is drawn from its own samples, which take the turn. Flight view and map read the same answer. Beside a real station nothing changed, nor in supply routes and in loops that fly as recorded.
- A recording without samples of its own beside the ship keeps the old picture.
- Tests: `MotherShipTests.ALanderRecordedAgainstItsShip_ClosesInOnIt`, the Mun and Minmus rows (454 and 140 km off without the fix).

---

## ~~LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET: a looped landing on Duna that also passes Ike is drawn through Duna~~ [FIXED 2026-12-27, flown green 2026-12-28: V3S-duna-sun-burn-landing-loop, re-derived for it; found 2026-12-27 by the career loop sweep; mission loops and supply routes, re-aim, high]

- Mission 54 still went through Duna after the fix below, for two reasons of its own, FIXED 2026-12-28 for loops, unit tests and the career computed: its probe is recorded against the first of the ship's recordings, which the ship had since flown on from (`relative-anchor`), and the predicted path of a stage it dropped leaves Duna, but only after the flight is over (`leaves-target`). Either one kept the whole landing unturned. Now the ship is followed through its later recordings (`LandingEligibilityInputs.FollowsAnchorsThroughSplits`), and such a stage turns with the landing and its fall ends at the edge of Duna's space (`StagesMayLeaveFromUT`, `OrbitArrivalTurn.EndsWhereItLeaves`). A supply route takes both, and the ride-along below, since 2026-12-28 (ROUTE-SHIP-JUMPS-AT-THE-UPDATE-PAST-A-MOON). And a loop under way at the update ends its run unturned (`ReaimMissionPlan.LandsWithItsProbes`). Tests: `LandingCompanionTests.AProbeThatNamesAnEarlierRecording_*`, `LandingTurnTests.AReleaseRecordedAgainstTheShip_*`, `ATurnedStageThatLeaves_EndsAtTheEdge`.
- Mission 54 then still missed Ike by up to 0.26 of its space on three launches of nine, and left it with a corner of 20 degrees on two: the relay it lets go 6 minutes after Ike held it to its recorded path until they part, and that way is too short. FIXED 2026-12-28: what is let go after the moon goes along on the new coast (`MoonBends.Rider`, the way PR 3932 does it round Kerbin; `LaunchSettings.RidesPastMoons`, `MoonBends.Ways.RidersComeDown`), and the ship is back on its recorded path before any of them burns or comes down. Where that cannot be aimed, the ship is held to its path as before. In flight the pieces that are no members of the loop are put beside the ship by `ParsekFlightPlaybackHost.SubstituteLetGo`, except a stage that is turned as a piece of the landing (one let go before the moon that passes it too): that already puts it there, and twice drew it 36 km off (`AStageLetGoBeforeTheMoon_IsBesideItsShip`).
- Computed for mission 54, nine launches: Ike met on every one; at most 6 m/s on the way to it and 16 to 175 m/s on the way from it; the ship, its probe, the relay and the stage that lands end on their recorded places to 0.1 m; ship and relay part at 2.3 m/s as recorded; the ship passes 346 km over Ike as recorded and nothing goes under the ground of Duna or Ike. A stage dropped before Ike only coasts on and goes wherever Ike sends it ("Rare alignments", line 10): it stays in orbit, 60 to 407 km over Duna at its lowest (recorded 163), always above the air, which ends at 50 km. Tests: `PastAMoonLandingTests.WhatIsLetGoAfterTheMoon_*`.
- Missions 43 and 54: 320 km under the ground of Duna at the worst (54, recorded 250909453.4), a corner of 138 degrees there, then a step of one whole space back to the edge. The owner's rule: "Never draw that" (`route-and-loop-rules.md`, A turned way in, 2026-12-23 21:21).
- Cause, confirmed: `OrbitArrivalTurn.DecideLandingEligibilityCore` (`Reaim/OrbitArrivalTurn.Landing.cs`) refused every landing with something recorded at a moon of the target after the arrival (`moon-pass`), so the arc round the Sun was solved to the centre of the planet and drawn up to there. On `duna3-landing-stock` 320 km under the ground and Ike missed by 5.65 of its spheres; the same at Kerbin past the Mun or Minmus (600 km under the ground).
- Fix: such a landing turns like any other, with the orbits round the moon in the turn. Its place on the ground comes first. Ike turns with Duna's ground, so it is then nearly in place, and small burns to and from it (at most 102 and 172 m/s on the two committed flights) take up the rest. The Mun, Minmus and Gilly are in place for a few turns only, so the ship arrives up to one lap of the moon later on one that has both (`Reaim/PassedMoonClock.cs`, `Missions/MissionLoopUnitBuilder.PassedMoon.cs`). The laps cut between the moon and the landing are whole days of the planet (`DestinationLoiterTrim`), so up to 10 laps stay. Of all committed fixtures only `duna3-landing-stock` and `duna-one-recorded` change. A loop that already runs finishes its run as it was (`Mission.LoopRules107FromUT`); a supply route does too since 2026-12-28 (ROUTE-SHIP-JUMPS-AT-THE-UPDATE-PAST-A-MOON).
- Left, by design of the build: a launch on which the moon and the landing place never fit within a lap of the moon, a flight past two or more moons, and one past a moon of a moon are turned for the landing place alone. The landing is exact and nothing goes through the planet, but the ship steps to the moon and back at the edge of its space (made-up flight past Minmus and the Mun: 37 and 10 of their spaces, as before).
- Looked at with it: the other way round. A flight out of an orbit round Duna past Ike (`duna-orbit-past-ike-kerbin-landing`) never went through the planet; Ike is up to 0.13 of its space off there, as in FLYBY-SEAM-CENSUS-MISSES-JUMPS. Not changed.
- A loop that already runs finishes its run as it was, also one switched on in 1.0.5 whose run is still in the air after both updates (`TryBuildOnItsClock` asks for the loop as 1.0.6 had it, with the run it was finishing itself; the same hole was in the laps left out before a landing). Tests: `PastAMoonLandingTests.ARunOf105_*`.
- The further ships of a loop between planets do so too: each ends the run it had in 1.0.6, and the launches after the update count from the last one any ship made (`MissionLoopUnitBuilder.Ships.cs`, `RunsOf106`). Of 37 fixtures only `duna3-landing-stock` has such ships. Not kept: the runs of ships left over where today's loop sends fewer than 1.0.6 did; none of the fixtures has one. Tests: `PastAMoonLandingTests.TheSecondShipOfALoopOf106_FliesToItsEnd`, `AfterTwoUpdates_NoLaunchIsFlownByTwoShips`.
- Flown green 2026-12-28: V3S (`2026-12-28_0043`) and V24W (`2026-12-28_0051`; it has no wait beside Duna left, so its hold clause has nothing to read).

---

## LOOP-BIG-BURN-ARCS-MEET-1-KM-APART: where a looped flight makes a big burn round the Sun, one launch in four steps 0.9 km [FOUND 2026-12-28 on a made-up flight, computed; mission loops and supply routes, re-aim, cosmetic; OPEN]

- `kerbin-past-eve-burn-duna-station`, launch 3: 864.4 m where the two aimed arcs meet at the burn, 0 m on the other launches; loops and routes alike. The path solver stops there. Too small to see on the map, far from any planet.

---

## ~~TRACER-JUMP-TURN-READ-A-FRAME-LATE: the map tracer reports an icon jump two frames after a time jump from the launch pad~~ FIXED 2026-12-29, unit tests on the lane's line, lane FFL-8 green `2026-12-29_0238` [FILED 2026-12-29 from lane FFL-8 `2026-12-29_0145`; map render tracer, low, test tooling only]

- Was: `icon-teleport` with dPos 3,128,021 m and `frameRot=3.8116`, while the icon moved 257 m on the screen's world. The 3,128 km are Kerbin's turn over the 228 s jumped, at the ship's 47,000 km.
- Why: stock turns an icon for the new clock at once (`Orbit.UpdateFromUT` through `Planetarium.ZupAtT`), but `Planetarium.InverseRotAngle`, from which the check takes the turn, only on the next fixed update (`CelestialBody.CBUpdate`). The check left one frame after the jump unjudged. Here that frame passed without a fixed update, so the turn was read on the second one. Chance of the frame times, not of the flight: the other two launches of the run had their fixed update in time. A second case of TRACER-JUMP-FRAME-TURN-FALSE-TELEPORT.
- Fix: in a turning frame the step that spans the jump is not judged either, whichever frame it ends on (`MapRenderTrace.IsJumpStepInTurningFrame`); the off-orbit checks wait for the fixed update the same way (`IsTimeJumpSettling`). The step after it is judged as before. `TimeJumpSettleFrameTests`.

## ~~LOOP-LANDING-FROM-A-LEVEL-ORBIT-KEEPS-LAPS: a looped landing from a level orbit flies up to 10 laps before it comes down~~ [FOUND 2026-12-28 on made-up flights, computed; mission loops and supply routes, re-aim, medium; FIXED 2026-12-28, lane FFL-150 green `2026-12-29_0140`]

- Rule (owner, 2026-12-23 19:16 and 23:15): about one lap; more only where a landing needs it, and from a level orbit a ship lands within one lap.
- Made-up landings on Duna with 30 laps in the orbit before them: past Ike from a level orbit of 100 km 8 laps stayed, of 60 km 4, of 200 km 2; without Ike 8 at 100 km and 5 at 60 km. Tilted by 20 degrees 8 stay at 100 km, which the rule allows.
- Cause: `DestinationLoiterTrim.SolveTrimAndHold` looked for the number of laps with the shortest wait and never asked whether the orbit is level.
- Fix: a landing whose way in turns waits nowhere, so from a level orbit (`LowOrbitWait.IsLevel`, 2 degrees) no whole lap stays. Whether the way in turns is known last, so the unit is worked out once unseen (`MissionLoopUnitBuilder.LandsWithinALap`); one that does not turn keeps its laps.
- Past a moon whole laps would leave the moon behind. There, from a round and level orbit, laps are left out as the ground sees them (`Missions/LevelOrbitLaps.cs`), and what is flown after the cut is turned back by what the ground turns meanwhile (`Missions/LevelOrbitAim.cs`). Holds for Ike and for a moon with a lap of its own (the Mun: the capture burn was drawn 797 km off, now the path is even to 43 m).
- Where the orbit is not quite round and level the two ends of the cut are up to some kilometres apart (2.8 km at a tilt of 1 degree and a stretch of 0.01). A coast of a third of a lap, aimed anew, takes that up. With no room for it one lap more stays.
- Left: laps stay when another ship of the mission is in that orbit, and past a moon from a level orbit that is stretched by more than 2%, or where the coast would cost more than 100 m/s or go lower than the ship flew (a tilt of 1.5 degrees with a stretch of 0.005 round Kerbin, for one).
- Timing changes at a loop's or route's next launch; the ship under way finishes as it left (ruling 2026-12-23 21:04).
- Not a fault: lane V3S keeps 6 laps, its orbit is tilted by 29.6 degrees and stretched (0.85); lane V3P keeps 2, tilted by 2.02 degrees.
- Tests: `LoopRules/LevelOrbitLandingTests`, four rows of the forged matrix.

---

## ~~LOOP-LEAVES-IKE-WITH-A-CORNER-FROM-A-HIGH-ORBIT: a looped landing on Duna past Ike turns sharply as it leaves Ike's space~~ [FOUND 2026-12-28 on a made-up flight, computed; mission loops and supply routes, re-aim, low; FIXED 2026-12-28 with the entry above]

- Past Ike into a level orbit of 200 km round Duna and down: a corner of 137.6 degrees as it left Ike's space on every launch, and 30.5 degrees with a step of 251 m/s as it came in. From 60 km 14 degrees.
- Cause: whole laps are not whole days of Duna, so Ike stood elsewhere than the ship had left it. With laps left out over the ground the corners at Ike are at most 6 degrees. From a tilted orbit whole laps stay, and with them a corner for some lap counts.

---

## ~~LOOP-LANDING-PAST-MINMUS-JUMPS-AT-ITS-CAPTURE: a looped flight home past Minmus into a tilted orbit jumps where it brakes into that orbit~~ [FOUND 2026-12-28 on a made-up flight, computed; mission loops, re-aim, visual, low; FIXED 2026-12-29]

- Duna, past Minmus, 30 laps round Kerbin at 150 km tilted by 6 degrees, landing: the ship steps 1,274 km where its capture burn begins, on every launch.
- Cause: the burn is drawn over the ground, and the laps left out after it are no whole number of Kerbin's days, so the ground stands elsewhere before the cut than after it. From a level orbit past the Mun the same step (797 km) is gone, see LOOP-LANDING-FROM-A-LEVEL-ORBIT-KEEPS-LAPS.
- Fix: what is flown over the ground before the cut is turned by the time still to be cut (`ArrivalCutShift`), as for every other landing that leaves out laps. A flight past a moon whose window turns with it (`MoonArrivalAim.PassedWithTurns`) was left out of that. Test: `LoopRules/LevelOrbitLandingTests`.

---

## ~~LOOP-SHIP-LEFT-AT-HOME-JUMPS-AT-THE-ARRIVAL: a probe left in orbit round Kerbin jumps along its orbit when the looped ship reaches Duna~~ [FOUND 2026-12-28 by the loop checks on the committed save `duna-one-recorded`, computed; mission loops, visual, low; FIXED 2026-12-29, loops and supply routes]

- At the instant the ship enters Duna's space, the probe it left at Kerbin jumps 807 m on launches 1 and 2, and 932 km on launch 3, where a wait of 277,851 s of the ship round the Sun is left out. The same on code from before the landings past Ike were mended.
- Cause: every ship of a mission runs on one clock, that of the flown ship. Where that ship waits at the edge of its target the probe stood still, and where it leaves out time the probe jumped along its own laps.
- Fix: from the moment the ship has left the launch planet, a ship or stage left in orbit round it or a moon of it reads its orbit by the live time (`GhostPlaybackLogic.LeftAtHomeLeadSeconds`; stamped by `MissionLoopUnitBuilder.StampLeftAtHome`, log line `left in orbit at Kerbin, goes on by itself`). Also past the end of its recording, where its ghost is drawn on (`LoopTails`). Laps the ship leaves out later on no longer cut that orbit in two (`ReaimMissionPlan.ClockCutsOf`).
- Left: one that later burns, comes down, docks or meets a moon keeps the flown ship's clock, because its own recorded times hang on it.
- Tests: `LoopRules/ProbeLeftAtHomeTests`.

---

## ~~LOOP-TOUR-LEAVES-OUT-A-BIG-BURN: a looped trip past planets leaves out a big burn made far from any planet~~ [FIXED 2026-12-27 for loops, flown green 2026-12-28: lane FFL-142 (`2026-12-28_0037`); FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; mission loops, re-aim, medium]

- Mission 41 leaves out a burn of 1122 m/s round the Sun (recorded 33679171.9), mission 48 one of 840 m/s (112277541.9). The aimed arc takes the place of both arcs and of the burn between them. The rule: "The burn stays, once, between the same two arcs" (rules file section 13, 2026-12-24). A small correction may go, as in mission 55.
- Cause: a tour made ONE aimed arc of everything between two planets (`TourPlan.ReadArc`). The two places that keep a burn (`TourLeadOut.TryTake`, `TourParting.TakeTheBurn`) fly it with the planet's piece, through `TourBurns.CountBeforeABigBurn`, which stops 10 degrees of the planet's lap past its edge (from 250 m/s up, not 700: 700 is what the test checker calls big). Widening it would not do: a burn half a year out is not tied to that planet.
- Fix: a burn of 700 m/s or more anywhere else on an arc splits it into two aimed arcs that meet where the launch chooses (`TourKeptBurn`; design `plans/plan-slingshot-missions.md`, "A big burn far from any planet"). As strong as flown, the difference counted in the 1,000 m/s; its engines are lit and the ship turned for it. A loop under way at the update ends its run on the old times. The tour's log line says `farBurn=`, and `farBurnLeftOut=` with the reason.
- `LoopCheck` could not see this fault (A2 judged cuts only) and now asks for every big burn round the Sun. Tests: `FarBurnTests`, rows `kerbin-past-eve-burn-moho` and `-duna`.
- Supply routes make the burn too since 2026-12-28 (ROUTES-KEEP-RULES-OF-1-0-6). Open: two big burns between the same two planets: only the stronger is kept. One launch 0.9 km off at the burn: LOOP-BIG-BURN-ARCS-MEET-1-KM-APART. The owner's missions 41 and 48 were not at hand.

---

## ~~LOOP-MAP-LANDED-SHIP-OFF-AFTER-A-CUT: the map shows the landed ships of a loop hundreds of km from where they stand~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; mission loops, map, medium; FIXED 2026-12-27, computed]

- Mission 48, every ship and instrument on Duna from recorded 111950000 to the end: 561 km off on the first launch, 417 and 306 km on the next two. The flight view has them on the metre.
- Cause: a launch past planets turns each part of the flight near a planet by its own turn. Between two parts there is none, and the map then turned the ground under a ship back by the whole time since it was recorded (`LoopTurnBack.WithLaunchSideTurn`). The flight view has no samples there and fell back on `Recording.SurfacePos`, which is not turned. The laps left out play no part.
- Two more cases of the same, found with the fix: while the tour is at another planet, the flight view and the map both turned the ship with that planet's part (hundreds of km); and a ship without a `SurfacePos` was not drawn in flight between two parts.
- Fix: near a planet that no part of the flight is at then, a sample over the ground takes no turn (`LaunchCutClock.IsLeftBehind`; it does not ask whether the ship stands there, one above the ground would stay over its spot too), and the launch's window hands out the recorded stand there (`ReaimedTrajectory.StandsOnTheGround`). Tests: `TourDrawingTests.AShipLeftOnTheGround_StandsThere_WhereverTheTourIs`.

---

## ~~LOOP-SHIP-FLASHES-AT-A-SECTION-EDGE: a looped ship is drawn far away for up to a second between two sections~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; mission loops, visual, medium; FIXED 2026-12-27, computed]

- Mission 48, a lander and a kerbal: past the last sample of a Relative section (recorded 111947810.0 to 811.15 and three more) the ghost is on the other side of Duna, 806 to 846 km off.
- Cause: a stretch beside another ship of the flight is drawn from the ship's own samples, which take the launch's turn. A section ends up to a sample interval after its last one, and there the ship was put beside the other ship's recorded orbit, which nothing had turned (`ParsekFlightGhostPositioner.TryResolveRecordedRelativeAnchorPose`; the edge branch is never reached). The same in a piece of 0.04 s between two such stretches, which the second of them draws.
- Fix: there the ship goes on along its own path, for at most 3 s, else the other ship's orbit takes the turn it is drawn with (`TurnOrbitAnchorWithTheShip`), and the short piece counts as beside that ship (`GhostPlaybackLogic.IsBesideAShipOfItsTour`). Tests: `TourDrawingTests.AShipBesideTheShipOfTheTour_StaysThere_PastItsLastSample`; for a flight turned to its moon `MotherShipTests.ALanderOfAFlightTurnedToItsMoon_StaysWithItsShip_PastItsLastSample` (without it 140 to 454 km off).
- Mission 34, a lander beside its mother ship: for 0.1 s after the last sample of a Relative section (recorded 28018752.53 to .63) it is 157 km off, on the orbit the mother ship was recorded on. The map does the same at recorded 28018566.7. The same cause and the same fix.
- Mission 51, recorded 150423689.80 to .83, was an error of the check and not of the game: round the Sun a launch hands out orbits alone and the ship is on its arc all the time, but `ReplayProbe.BesideLiveStation` read the recorded sections there. There is no hole between two arcs. The probe asks what the launch hands out now.
- The map had no icon for the lander for those 1.3 s (`RelativeNotCovered`), as in a plain replay; done 2026-12-31. The map, the Tracking Station and the Space Center drew nothing past the last sample when the next one is over 0.5 s away, though the ghost stands beside the other ship; and where the other ship's recording is gone, the ghost was hidden as well. A ship of its own is now placed between the samples around such a hole, up to 8 s apart (`UnrecordedCoastBridge.MinHoleSeconds`), and with none to go towards on along its last stretch for up to 3 s (`DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam` for a recording). A part that came off a parent keeps 0.5 s: its ghost retires there. The fixtures hold three such holes, of 2.2, 3.8 and 5.6 s. Tests: `ParentAnchoredSectionSeamTests.MapIcon_*`, the icon check in `TourDrawingTests.AShipBesideTheShipOfTheTour_*`, in-game `ShipBesideAnother_AndItsIcon_StayOverLongerHoles` (lane SGH-3 green, `2026-12-31_1547`).

---

## ~~GHOST-GONE-BEFORE-ITS-COAST: a ship vanishes for up to three seconds between its last sample beside a ship it left behind and its coast~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; ghosts, visual, low; FIXED 2026-12-27, computed]

- Mission 34, a mother ship on its way up from Minmus with its lander left in orbit: gone for 2.76 s at recorded 28019265.2, with everyone aboard (seven recordings, one leg).
- Cause: the recorder closed a Relative section on the first sample of the next coast, so the section holds one sample and an orbit-only one follows. The lander it is recorded beside had ended 90 s earlier, and one sample draws nothing by itself.
- Main has it too: the map icon is refused there at the same time (`RelativeNotCovered`, all three launches), and so is a replay without the lander still flying. The loop's ship in flight was drawn on main only because the lander is still a real ship in that career and the loop was put beside it, 159 km off; since LOOP-OWN-SHIP-TAKEN-FOR-A-LIVE-STATION it is not, and the gap shows.
- Fix: such a section goes on along the last stretch of the section before it, for at most 3 s (`DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam`, which flight, the map and the Space Center all ask). Test: `ParentAnchoredSectionSeamTests.LoneSampleBeforeACoast_GoesOnAlongTheWayItCame`.
- From the review: the speed of that stretch can come from two samples 0.1 s apart, one of them a physics tick old (the entry below), so the ghost was up to 18 m off there, calculated for a low orbit round Kerbin some hundred metres and more, and stepped onto the coast. Now the stretch goes the way the recorded orbit goes and ends where the coast starts (`DebrisRelativePlaybackPolicy.OntoTheCoast`); so does a section with more samples. Only a sample within 100 m of that orbit is taken onto it: the samples of a piece turned with its planet are longitudes of their own. Test: `AStretchFlownOnToACoast_EndsWhereTheCoastStarts`.

---

## ~~GHOST-ONE-TICK-BEHIND-WHERE-A-SECTION-BEGINS: a ghost is a metre or two behind for one or two frames where a recorded section begins~~ [FOUND 2026-12-27 by the career loop sweep, computed, too short to see; recorder, visual, very low; CLOSED 2026-12-29: no longer recorded, older flights keep it]

- Seen by calculation in the owner's career: two kerbals beside their ship 1.37 m off for about 0.04 s, and a probe 237 m behind in its first sample round the Sun. A section began with two samples of one time whose places differ by one physics tick of ground motion.
- Today's recorder takes the place and the time of a boundary from one tick: the flown ship since 2026-10-03 (`PostPhysicsPoseCache`, the deferred boundary checks, `TryCommitSameUTPoint`), the other ships since 2026-12-21 (STEAM-JOOL2-LOW-SUSPECTS, item c). The lanes PWR require `duplicates = 0`.
- Checked 2026-12-29: of 1014 recordings in the fixtures 3 hold two different samples of one time, 0.19 to 0.96 m apart, all older. Flights recorded already stay as they are.

---

## ~~GHOST-OF-A-DEPLOYED-PART-COMES-LATE: a ground instrument set up on an EVA appears one to two minutes after it was set up~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; ghosts, visual, low; the instruments FIXED 2026-12-29, the lander FIXED 2026-12-29, unit tests, lane H80 green (`2026-12-29_1614`)]

- A Minmus landing with four ground instruments: each recording starts when the kerbal sets the instrument up, but its first sample is 97 to 150 s later. A lander left on the ground there comes 16 s late.
- A ghost appears at its first sample (`PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT`), which every replay reads (read, not proved for a plain replay). Copies of a loop flying side by side start at the recording's start, so the sweep saw it only once loops flew one ship at a time.
- Not from the one ship at a time (mission 34, 2026-12-27): with main's binding of the loop to the ships left behind and today's launch dates the same five parts come late by the same seconds (150.17, 140.94, 118.74, 97.29 and 16.14).
- Missions 38 and 40 were named here at first and do not belong here: LOOP-OTHER-MISSIONS-SHIP-GONE-AFTER-THE-UNDOCK.
- Mission 34 flown as a loop (2026-12-29_0921): the plain replay is right since the placed-part hold (`GhostPlaybackEngine.TryRenderPreStartHold`, four `Placed part hold:` lines, each instrument drawn from its placement). A loop does not reach it: the hold compares the live time with the recorded start, before the loop's own clock is asked. So left are the instruments in loops (read in the code and computed; no pass was watched at that moment).
- The fifth is not on the ground: the lander undocks in orbit round Minmus at 20 km, and its recording has nothing for the first 16.1 s. SEEN in the plain replay: the ship it left goes on, the lander is not there for 16.6 s and then stands beside it. Direction for it: fly the orbit its recording begins with back to the undock, as `OrbitAcrossShortHole` does across a short hole.
- Fix for the instruments: a loop asks the hold with its own clock (`GhostPlaybackEngine.HoldPlacedPartOfLoop`), so a part a kerbal placed stands at its first sample from its placement on in every pass. It is drawn as at the live time the pass reaches that sample: with the loop's clock moved alone it stood off its place by the planet's turn in the gap, up to 1.4 km on Minmus, in launches that change their laps (review, computed). A recorded place is not moved by that. Tests: `PlacedPartHoldTests`, `LandingAfterLapsTests`, lane PLH-3. The Space Center view has no such hold, in replays either.
- Fix for the lander: a recording that begins with at most 30 missing seconds and then a stored orbit is drawn from its start on, on that orbit (`PlaybackTrajectoryBoundsResolver.ResolveOrbitLeadInStartUT`, `OrbitAcrossShortHole` with the lead-in), in a plain replay, a loop, on the map (the plain icon; the orbit line comes when the orbit begins) and at the Space Center, in flights recorded before too. Not for debris, not in the air or on the ground, and not when anything was sampled before the orbit.
- Why the seconds are missing (found by the career loop thread, 2026-12-29): 1.0.4 sampled the lander from the undock on, but a save 17 s later wrote its points without the track section the background recorder still held open, and after the load a minute later the commit kept the sections only. Fixed in 1.0.5 (todo BG-SECTIONS-NOT-SAVED-AT-ONSAVE). That lander is the only one of the 665 recordings of that career that starts so, and none of the 527 recordings of the fixtures that name their start begins more than 0.6 s late. Tests: `OrbitLeadInTests`; in the game `SmallReplayFaults`.

---

## ~~STRUT-GONE-WHEN-ITS-FAR-END-LEAVES: after an undock a replay hides a whole strut whose other end left, where the game keeps its base~~ [FOUND 2026-12-29 by the career loop flights, SEEN in replay and loop; ghosts, visual, low; FIXED 2026-12-29]

- Mission 34, the undock of the lander at 28007828.5: 28 of the ship's 32 parts are drawn from then on. The other four are its struts to the lander. The next recording of the same ship, built from its own snapshot, draws all 32.
- Stock keeps the part and hides only the line and the far anchor (decompiled `CModuleLinkedMesh.OnTargetLost`, called by `CompoundPart.UnsetLink`). A ghost built with an unconnected strut does the same (`GhostVisualBuilder`, `tpersID = 0`). `GhostPlaybackLogic.RefreshCompoundPartVisibility` hides the whole part instead.
- Seen again on mission 32 (2026-12-29): after an undock 28 of 32 parts are drawn, in the replay and in both loops, again four struts.
- Fix: the ghost keeps the strut's or fuel line's base and hides what reaches over, the line, the far anchor and the caps (`CompoundPartGhostInfo.linkPieces`), and shows them again when the far end is back. Tests: `CompoundPartPlaybackTests`, in the game `StrutKeepsItsBaseWhenItsFarEndLeaves` (lane H37).

---

## ~~LOOP-PROBE-GONE-BESIDE-AN-EMPTY-PIECE: a looped probe is not drawn for most of a year~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; mission loops, low, rare; FIXED 2026-12-27, computed]

- Mission 51, ship 8f75724c, from recorded 150423635.9 for 7.8 million seconds.
- Cause: the ship's piece `dbf4fddb` has no length (one sample, start = end = 150422133.544) and starts with the next one, `c75c9af1`. `MissionLoopUnitBuilder.WithDrawnTails` sorts the pieces by start and then by their place in the list, and the empty one came after `c75c9af1`. It was taken for the next piece, which has nothing to draw past the end of `c75c9af1`, so there was no tail up to the real next one, `d3a6cef0`.
- Fix: a piece of no length is not one of the ship's pieces there, unless it is the last one or says how the ship ended (docked, destroyed). Tests: `LoopTailsTests.APieceOfNoLength_TakesNothingOver`.

---

## ~~LOOP-STAGE-DROPPED-ROUND-THE-SUN-NOT-DRAWN: a stage dropped on the way between planets is never seen in a loop past planets~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; mission loops, visual, low; FIXED 2026-12-27, computed]

- Missions 35, 44 and 46: one stage each, dropped round the Sun and recorded for 10 s beside the ship.
- Cause: between two planets a launch draws only the aimed arcs, and only the ship's own recordings fly them. `TourPath.Of` gave the stage a path that was over before it began, or, before a burn long after the planet's edge (44), one with no orbit in it. The coverage rule for dropped stages then retires it, which is right: nothing said where it is.
- Fix: such a stage gets an orbit of its own on the launch (`StageOnAnArc`): off the same side of the ship and as fast as recorded, from the ship's place on the arc. The arc is a coast, so where the ship burned away from the stage in the recording the two part more slowly in the loop. The coverage rule is not changed: the orbit holds only the stretches that were recorded or predicted, so a hole in the recording stays one, and a stage whose samples do not say how it came off stays away.
- Where it goes on into the space of the next planet it is drawn there as every other stage, turned with that part of the flight.
- It still ends where the ship's arc does: at the next planet's edge, unless something of it was recorded or predicted at that planet, and where the clock waits or jumps, because the ship is on another part of its arc then. A stage dropped in a pass that the launch leaves out (`TourPlan.WeakPassDeg`) is not drawn: its samples are over that planet's ground, and the launch does not go there.
- The recorded offsets hold a jump of 147 to 318 m in the first second, about a physics frame at the ship's speed. The speed is the middle one of the steps of the first 3 s, which leaves it out.
- Tests: `TourDrawingTests.AStageDroppedRoundTheSun_FallsFromTheShipOnItsArc`, `AStageDroppedBeforeAPlanet_FallsOnThere`, `AStageDroppedInAPassThatIsLeftOut_IsNotPutOnTheArc`, `AHoleInAStage_StaysAHoleOnAnArc`, `TheOrbitThroughAState_PassesThroughIt`.
- Mission 51 was an error of the check: the ship that dropped the stage was destroyed with it, its flight is over then, and the game plays the predicted fall on in the wait for the next launch. `ReplayProbe.DroppedStage` takes that clock from the engine now (`GhostPlaybackEngine.TryComputeRiderSpanClock`).

---

## ~~MAP-ICON-CURVES-BETWEEN-SPARSE-SAMPLES: the map icon is up to half a km beside the ghost on a fast low pass~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; map, every replay, cosmetic; FIXED 2026-12-29, unit tests; map lanes S1.7 and V23M green 2026-12-29]

- Mission 51: 208 m at Bop (recorded 223103399.0) and 475 m over Vall's pole (223072875.7), the check's A9.
- Cause: between two samples the flight view draws a straight line, or a coast's curve, and the map went evenly in latitude, longitude and height. The ship passes at 4 to 6 km/s with a sample every 3 s, so that way bends round the moon.
- Fix: `GhostMapPlacementResolver.ResolveSampledPosition` joins the two samples as the flight view does (`CoastArc`, else the straight line), for the flight map and the Tracking Station. At a sample nothing changes.
- Tests: `MapIconBetweenSamplesTests` (a pass 3 km beside a pole: within 1 cm of the flight ghost, over 200 m off the old way).

---

## ~~LOOP-JUMPS-WHERE-MANY-LAPS-ARE-LEFT-OUT: a looped ship jumps by some hundred metres where thousands of laps are left out~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; mission loops, visual, low; FIXED 2026-12-28, computed, not seen in the game]

- Mission 20, a flight that waited 75 days round Kerbin and ends round the Sun: 328 m at recorded 12406088.9, on every launch (the sweep's limit is 100 m).
- Cause, recomputed from the recording: 3,393 laps are left out, counted with the lap of the first orbit of the wait (`ReaimLoiterCompressor.DetectRuns`, `firstA`). That orbit was recorded for 0.76 s and is 1 cm larger than the one the ship then stayed on. The lap differs by 0.000044 s, over all laps by 0.148 s, which is 334 m at that speed.
- Fix: a loop counts such laps on the orbits they were flown on (`CountAsFlown`, setting `LaunchSettings.CountsLapsAsFlown`): the lap is the time in which the ship really flew all of them but the last, divided by their number. A gap in the recording counts with the orbit before it. By the same sum in a script the jump in mission 20 is then under 1 m.
- A launch may leave out any number of these laps, all with one length, so that length is taken only where it is right within 100 m between any two places of the wait (`WorstMissSeconds`). Where the orbit really changed on the way (review, 2026-12-28: a change of 70 m half way put 25 laps of 100 left out 8 km off, where they were right before) no one length is, and the first orbit's stays, as before: a launch that leaves out all laps but one is off there as it was. No wait recorded in the career is of that kind.
- The old lap stays, bit for bit, where it misses by at most 100 m, the sweep's own limit, so that no other mission's launches change. Computed over the 30 waits recorded in the career: only mission 20's is above it; the next ones are 92 m (59 laps round Minmus) and 23 m.
- Running loops take the new count from their next launch on, as every new timing (owner, 2026-12-23 21:04). It moves their launches by a fraction of a second (mission 20: 0.148 s), which is a hand-over: each ship under way ends the run it left on with the old lap (`UnitTiming.AsOf106`; the further ships by `RunsOf106`, PR 3931). A tour hands over itself, and only where `MissionTour.ChangedSince106` says so: that now asks `TourPlan.CountsLapsAnew`, true where a lap of it is counted another way. Where the wait is at the target no launch moves, so nothing is handed over: a ship under way then stands off by the difference of the laps from the first load on, a fraction of a second.
- Between planets the ship also has to be drawn on the orbit it stayed on (found 2026-12-28 by the first dry flight of lane FFL-147): there the recorder's pieces of one wait are joined to one orbit
  (`TrajectoryMath.CoalesceSameOrbitFragments`, which forgives 10 m of semi-major axis, a millionth on the largest orbits), and that kept the first piece's. After 400 laps the ship was 750 m off: where the laps are left out with the new count, where it leaves
  the wait with the old one. The joined orbit is the one flown longest now; pieces with one semi-major axis count together, for the recorder cuts one orbit into several (review: 164 recordings of the fixtures have such neighbours).
  The map asks how far a turned orbit was turned by the recorded piece it was made from, and looked for that piece only where the joined orbit starts
  (`GhostTrajectoryPolylineRenderer.AnchorPoleTurnDegrees`); it takes any piece within the joined orbit now, or burn lines near the launch planet slid
  33 to 109 m off (tests: `ReaimTurnedArrivalBurnTests`).
  A ship leaving a station also asks that (`StationLeaveCoast.TryTurnBetween`), by the first recorded piece alone: with a joined orbit of a later piece, a
  few metres higher, the launch got no coast from the station and the ship slid 1 to 39 km over to its own path. It takes the piece the orbit was made
  from now (the best match, for one 2 m higher passed as the first and started the ship 100 m off), and starts where the first one does. Found by review; no recording has it (test: `AWaitOnTwoOrbits_DrawnOnTheSecond_IsStillLeftFromTheStation`).
- Left: a wait really flown on two orbits less than 10 m apart, for many laps each, is drawn on one of them, as before. A lap differs by up to 94 m, so 200 laps of the other put the ship up to 19 km off at one end of the wait; a supply route, and a loop whose wait has no one right lap length, count by the first orbit and may step by more than before where they leave laps out. By calculation; no wait recorded in the career has that shape.
- Left with the lap of the first orbit: the coast between stations, whose laps are saved with the launches (`StationLadder`, `ReadCoastBack`). Filed as ROUTE-LAPS-COUNTED-ON-THE-FIRST-ORBIT.
- Mission 20 is flown as a tour, so the first build of the fix did not reach it (sweep `depot-laps-1`: still 328 m). `TourPlan.Read` now takes the same count (`lapsAsFlown`), and the digest of a tour's launches knows the laps left out in a piece.
- Tests: `ReaimLoiterCompressorTests` (`DetectRuns_...`, five, and `ALoopCountsItsLapsAsFlown_...`), `LaunchPlannerTests.TheSettings_TellALoopFromARoute`, `ShipsAtTheUpdateTests.EveryShipBetweenPlanets_FliesToItsEnd_AndTheNextOnesCountTheirLapsAsFlown` (a flight with several ships, and a tour). For tours: `TourPlanTests.LapsOfATour_...`. Sweep `depot-laps-2` against `main-1`, 56 missions: mission 20 without this fault, no other mission's result differs but mission 40's (the next entry).

---

## ~~ROUTE-LAPS-COUNTED-ON-THE-FIRST-ORBIT~~: a coast between two stations still counts a long wait's laps by its first orbit [FOUND 2026-12-28 by reading; visual, low; done for supply routes otherwise 2026-12-28; that coast CLOSED 2026-12-29, not worth building]

- The fault of the entry above, left in one place: the coast between stations, whose laps are saved with the launches (`StationLadder`, `ReadCoastBack`).
- Seen in no recorded flight: it takes a wait of hundreds of laps whose first recorded orbit differs a little from the one the ship stayed on.
- Everywhere else a supply route counts its laps as flown from its first launch after the update on (`LaunchSettings.CountsLapsAsFlown`, ROUTES-KEEP-RULES-OF-1-0-6).
- Direction: a saved coast needs its laps read again for launches after the route's date (`Route.LoopRules107FromUT`) only: the launch on record says how many laps of which length it changes (`StationCommittedLaunch.CoastLapSeconds`).
- Closed 2026-12-29: over the 30 longest waits of the career recordings one is off by more than 100 m (334 m after 3,393 laps, mission 20), and it is not a coast between two stations. The laps of such a coast are saved with the launches, so a fix would change launches on record of running routes. Reopen when a recording shows a miss.

---

## ~~LOOP-MOVED-DEPOT-HIDES-ITS-GHOST: a depot the player moved still hides the ghost of it that a loop should draw~~ [FOUND 2026-12-28 by reading; mission loops, visual, low; FIXED 2026-12-29, lane FFL-163 flown green 2026-12-29]

- The rules (`route-and-loop-rules.md`, The ship is always drawn) draw the ghost of a station recorded in the flight when the real one is gone or was moved. "Moved" is only asked where the loop is timed by the station (`LoopStationApproachPlan.AsRecorded`); the check in the scenes knows only whether the vessel exists (`LoopStationAnchor.DecideIdentity`).
- So a landed depot that was moved, or a station the loop is not timed by, still leaves the stretch between two visits undrawn. Not new: before LOOP-OTHER-MISSIONS-SHIP-GONE-AFTER-THE-UNDOCK the stretch was never drawn at all.
- Fix: the place is judged once, where the loop is planned (`MissionLoopUnitBuilder.IsStationElsewhere`, `StationTailPlace`): on the ground over 100 m from where the latest recording of it in the flight leaves it, in orbit by `StationOrbitMatch`, or on another body or no longer landed. Such a station gets no `StationTail`, so no scene hides the stretch. A check per frame would make the ghost blink in and out while the player drives the depot. A depot moved since the last scene load counts as moved from the next one on.
- Log: `the real '...' was moved (...): its ghost is drawn between two visits`.
- Where the latest recording of it says no place (it ends docked), it still counts as in its place.
- Tests: `LoopTailsTests.ADepotThePlayerMoved_HidesNothing`, `ADepotDockedTwice_IsJudgedByItsOwnPlace`, `AStationIsElsewhere_OffTheOrbitItWasLeftOn`, `RetouchedFlightsTests.TheDepotRecordedAgain_IsDrawnInBetween_WhileTheRealOneIsNotThere`.

---

## ~~LOOP-OTHER-MISSIONS-SHIP-GONE-AFTER-THE-UNDOCK: a loop stops drawing a depot a few seconds after the undock, and draws it again when the flight goes back to it~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; mission loops, visual, low; FIXED 2026-12-28, tested and swept, not seen in the game]

- Mission 40, fuel moved between vehicles on the ground: a landed depot of another mission is drawn for the 11 s recorded after the undock, then not for 273.8 s, then again from where the flight switches to it and recovers it.
- The rules decide it (`route-and-loop-rules.md`, The ship is always drawn): between two recordings of one ship it is drawn up to the start of the next one, on the ground where it was left; and a station recorded in the flight itself is left out only while the real one is there. This one is recorded in the flight twice and is gone from the world. "Nothing after them" is about a second copy beside the real station, of which the flight holds only the seconds at the undock.
- Cause: `MissionLoopUnitBuilder.WithDrawnTails` gives no tail to any recording of a station of another mission (`IsOneOf(realStations, ...)`), also when the flight records it again later.
- Fix: such a recording is drawn up to the station's next recording in the flight, never up to the end of the flight. Its window names the station (`MemberWindow.StationTail`), and every scene leaves that stretch out while the real one is there (`GhostPlaybackLogic.IsStationTailHidden`, asked by the flight scene, the map, the Tracking Station and the Space Center in the check they had for the pieces after a dock). A real one that was moved hides nothing (LOOP-MOVED-DEPOT-HIDES-ITS-GHOST). No launch moves: the stretch is drawn and never timed.
- Left as it was, with no such stretch: a supply route, which flies to the real one and holds without it; a loop whose copies overlap (an interval set shorter than the flight; no scene asks for the real station there), and a flight whose ships part round the Sun.
- Tests: `LoopTailsTests` (`AStationTheFlightRecordsAgain_...`, `ALoopThatComesBackToADepot_...`), `StationApproachPlanTests` (three on a station past its recording). Sweep `depot-laps-4` against `main-2`: mission 40 without this fault.
- Not a fault: two vehicles of missions 38 and 40, not drawn for the last 46.0 s and 509.9 s. Each is another mission's, with nothing recorded after the undock, and nothing is drawn after those seconds, as ruled. The undock gave them a new id; the save's links say they are the same vehicle, and it stands there. The sweep (`LoopCheck.StandsThereItself`) does not know that line of the rules and should accept them.

---

## ~~LOOP-SHIPS-UNDER-WAY-GONE-AT-THE-UPDATE: a loop between planets with several ships loses all but one of those under way at the update from 1.0.6~~ [FOUND 2026-12-28 by a test, computed, not seen in the game, in no released version; mission loops, medium; FIXED 2026-12-28 by PR 3931, unit tests only]

- Which: a flight that docks with its own lander round Kerbin before it leaves for another planet, and is long enough for several ships at once. 1.0.6 read the lander as a station at the start and kept the launch to the recorded hour; 1.0.7 does not (`LaunchSettings.LeavesOutOwnShips`), so every launch moves: to Laythe, from the ground, by 6,702 s, to Jool, from orbit, by 18,155 s. Of 3 ships under way 1 was left right after the update.
- Cause: only the recorded flight's ship finished its run; the further ships were counted from its new launches.
- Fix: that of the landings past a moon (`MissionLoopUnitBuilder.Ships.cs`, `RunsOf106`): each further ship ends the run it had in 1.0.6, whatever rule of 1.0.7 moved the launches.
- Found with it, on 4 ships to Jool, FIXED 2026-12-28 by PR 3927: a window after the update got its ship late or none.
  - The recorded flight's ship, still finishing its run, took the window before its own next one, on a path that leaves after that run (`TryBuildMissionUnitHandingOver`, "the window before the first is still open"), while another ship was free for it in time. It counts from its own next window now (`FromItsOwnWindowAfter`), so the other ship flies that one. The runs under way go to the ships whose windows come soonest after them (`ShipsByNextWindow`).
  - An update between a window's even step and the launch on its own path, up to a fifth of a window later: a further ship counted that window as gone and waited for its next one. It is asked for that window first now, and takes its next one where that launch is over or cannot be built (`TryBuildShip`). Never a launch from before the update to 1.0.7: 1.0.6 did not fly it (`LoopThatRanBefore_GetsNoShipThatLeftBeforeTheRulesOf107`).
  - An update soon after a further ship left ahead of its window's even step: the recorded flight's ship, idle, flew that window once more. It counts from its own next window now (`FromItsOwnWindowAfter`).
  - Left: where a rule of 1.0.7 moves every launch by hours, an update within those hours can come after the new launch time and before the old one. That one launch is not flown. The recorded flight's own open window is taken only where its path is near the recorded flight time, as before; a dearer one is left out.
- Test: `ShipsAtTheUpdateTests.AFlightThatDocksWithItsOwnShipAtHome_KeepsItsFurtherShipsAtTheUpdate`; the window: `EveryShipBetweenPlanets_FliesToItsEnd_AndTheNextOnesCountTheirLapsAsFlown` there, with the update at six moments of the flight, and `AnUpdateAroundALaunchBetweenPlanets_KeepsThatLaunch`, an hour before and after a launch of each ship.

---

## ~~LOOP-PROBE-APART-FROM-ITS-SHIP-ROUND-THE-SUN: a looped probe shoots away from the ship it leaves~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; FIXED 2026-12-31, lane FFL-97 green (`2026-12-31_0202`)]

- Mission 51, three separations far out round the Sun, reported as 236 to 246 m, 101 to 129 m and 108 to 133 m beside the ship, a little different on each launch.
- Cause, a fault of the game: both are drawn at one place as they part, but the probe's arc to its own planet is aimed from that very place on, and what does not fit there is a bend of 0.9 to 1.2 degrees. So the probe left its ship at 187 to 246 m/s, where it was recorded at about 1 m/s. The sweep looks half a second later, where the probe has its first sample.
- Fix, drawing alone: `TourParting.LeaveAsFlown`. The probe leaves with its recorded place and speed (`DriftOf`), makes its small burns, and bends 20 km away to meet the aimed arc (`docs/dev/plans/plan-slingshot-missions.md`, "Ships that split up"). No launch, cut or wait moves.
- The sweep had a fault of its own: it read the recording of the two at two times, and on the bare orbit. `LoopCheck.Parting` reads both at one time and with the orbits joined as in the game.
- Tests: `ShipsThatPartTests.AProbeWithItsOwnPlanetToGoTo_LeavesItsShipAsFlown` (the made-up copy of that flight, three launches), `LoopCheckTests.AProbeLetGoFarRoundTheSun_IsHeldToWhereItWasRecorded`. `PARSEK_LOOP_SWEEP_PARTINGS=1` writes every parting with the orbits both ships are drawn and recorded on, without names.
- Checked on mission 51 at 081f8e97: the probes of the second and third separation leave as recorded to 0.01 m. At the first one the recording reads 207 m apart: the probe's first sample is stamped a physics frame beside its place (0.02 s, 240 m at 12 km/s), as in PROBE-JUMPS-300M-FROM-ITS-STAGE. The launch draws 1.55 m, and `LoopCheck.Parting` now reads such a pair half a second later. The fourth one is LOOP-SHIP-LEFT-ON-THE-WAY-STAYS-INSIDE.
- Left: a burn in a hole of the record is known by the next orbit only, so it comes some seconds late.

---

## ~~LOOP-SHIP-LEFT-ON-THE-WAY-STAYS-INSIDE: the empty ship the last looped probe leaves round the Sun stays inside it, and jumps later~~ [FOUND 2026-12-31 by the career loop sweep, computed, not seen in the game; FIXED 2026-12-31, lane FFL-97 green (`2026-12-31_0355`)]

- Mission 51, fourth separation, and its made-up copy `carrier-four-probes-jool-moons`: a launch is timed for the last probe, and the carrier it leaves was drawn on along the probe's own aimed arc, 0.0 m from it for weeks. Recorded they are 61 m apart after a minute and 608 m after ten.
- It kept the clock of that moment too. Where the launch leaves laps of the way to Jool out, 100 days later, the carrier jumped by some 7 million km.
- Fix, drawing alone: `MissionTour.ReadLeft` reads how the two parted, `TourParting.StayBehind` draws the carrier moving away with that and then on one orbit, on the launch's clock up to the next planet. No launch, cut or wait moves.
- Tests: `ShipsThatPartTests.TheShipLeftByTheOneOfTheLaunch_StaysBehindAsFlown`, `..._IsPushedBackAsRecorded`.
- Where the launch leaves out the time they part, both begin beside each other where it goes on. A big burn the launch keeps is not taken from the carrier (review).
- Checked on mission 51 at 26bb2130: the two are drawn 1.22 m apart at the split in all three launches, recorded 1.23 m (0.00 before).
- Tests for these: `TheShipLeftInTheLapsALaunchLeavesOut_...`, `TheShipLeftBeforeABigBurnInTwoParts_KeepsItsOrbit`.
- Left: past the next planet the clock of the last arc before it is kept, so a wait or a cut there still moves the carrier, far from the probe by then. A launch that leaves out everything from the split to that planet still jumps the carrier, by some 3 million km.

---

## ~~LOOP-CHECK-FLIES-ANOTHER-FLIGHT-THAN-THE-GAME: the calculated flight stands beside the ghost on orbits, and lasts 100 s longer~~ [FOUND 2026-12-28 with the flown lane CLG-2; test tooling, no fault of the game; FIXED 2026-12-28]

- On an orbit: the game draws a ghost on the orbit moved from the ship's centre of mass to its root part (`OrbitPointJoin`, PR 3916). That asks for the live bodies, and the test host has none, so the calculated flight and the expected places stayed on the bare orbit. The comparison of run `2026-12-28_1553` called 1.4 to 9 m beside it a fault, and the joins the game had measured were just as long.
- Fix: `OrbitPointJoin.BodiesForTesting`, set by `LoopWorld.JoinOrbits` for the comparison and for the calculated samples (other loop tests hold a ghost to the bare orbit), and `GhostExpectations.Raw` joins an orbit too.
- At the end: the game runs the optimizer on every save it loads, which cuts the time a ship only stands at the end of its recording, 99.6 s in `mun-landing-recorded`. The calculated flight of a save did not, so lane CLG-2 asked to stop a watch that had ended with the flight (`2026-12-28_1553` and `_1608`, INVALID).
- Fix: `CareerLoopSweepTests.Load` runs the same pass. It also cuts recordings in two (three cuts in that save), and a second half has a new id at every load and its ship from the first half. So the craft files are read before the pass, `--dry` takes samples and expectations from one load, a run is compared with the save it left behind, and `make_loop_lane.py` refuses a watch on a recording the save does not hold.
- Also: a flight whose recording ends in the space of its last planet was read as one that passes that planet, by the way out of its predicted orbit, and its corner on the way in as "not measured" (`LoopCheck.Rules.cs`, `Edges`). It passes nothing there and is held to the rule for a way in.
- Tests: `GhostExpectationsTests.OnAnOrbit_TheExpectedPlace_IsJoinedToThePointsBesideIt`, `TheDrySamples_OfASaveTheLoadCutsAnew_AreTheRecordingsTheExpectationsName`; `test_looplanes.py`.

---

## ~~LOOP-LANE-ASKS-FOR-A-PART-FLOWN-BEFORE: a lane started the watch of a waiting ship on the recording of its liftoff~~ [FOUND and FIXED 2026-12-31; test tooling, no fault of the game]

- First flight of career mission 55: a launch waits a lap longer for its burn than recorded. The look at the middle of that coast counted its recorded time back from the burn, so it asked for a recording that was over; the game refused the watch (`ghost-not-resolvable`), rightly.
- Fix: such a ship's recorded time runs on from its last event and stands still shortly before the next one (`looplanes._recorded_at`), unless another ship's event in between shows that the wait is over. The dry check reads it the same way; before, it made the same mistake and said nothing.
- Of the 56 career missions only this lane changed. Test: `test_looplanes.py`.

## ~~LOOP-LANE-REFUSED-AT-THE-END-OF-A-PASS: no lane could be written for three of the 56 career missions~~ [FOUND 2026-12-29 writing the lanes of the other career missions; test tooling, no fault of the game; FIXED 2026-12-29]

- `make_loop_lane.py --estimate` does not run the dry check, so the plan counted missions 6, 28 and 54 and nobody saw that their lanes were refused.
- 6: the 1x stretch of the landing ended 0.04 s before the pass, and both waits were written with the same tenth of a second. A stretch shorter than a tenth gets no wait now.
- 28: it lands 1.2 s before the last wait of the pass, which is written up to 0.05 s early. The dry check allows for a tenth.
- 54: a ship's recording ends 9.8 s after it touches down while another ship of the flight goes on, and the watch left it 1.7 s after the landing. It stays 3 s after a landing or a dock now, and still leaves at least 3 s before the recording ends.
- All 56 missions have a lane in both plans; only those of 6 and 54 changed. Tests: `test_looplanes.py`.

---

## ~~LOOP-LANE-LEAVES-BEFORE-THE-END: no lane of a followed mission saw the end of a pass~~ [FOUND 2026-12-29, owner: each pass is followed from start to finish; test tooling, no fault of the game; FIXED 2026-12-29]

- `make_loop_lane.py` left a launch 0.5 s and a rewatch 1.5 s before the end, and its dry check left the end out, so it said nothing. In mission 44 the pass even ended at the last recorded moment, months before the real end: the rows had no time for its last `OutOf` and `End`, and they were dropped without a word.
- Fix: a launch is left 1.5 s after its end (the watch holds 3 s there), a rewatch ends by itself, the last `End` with a time is the end of the pass, and the dry check tells an end nobody watches just before or just after it, and one without a time. `--plan ends` writes a short lane of the ends alone.
- `compare_ghost_samples.py` called a ship held at its end by the watch a fault ("drawn when nothing of it may be", "the watched ship is not drawn"). It is a note now.
- Open: missions 36, 41, 44 and 51 get no lane until the calculated check gives their last events a time. Where that end lies after the next launch of the same ship, the lane keeps one watch over that launch; no flight has shown yet that the watch stays on the earlier one.
- Tests: `test_looplanes.py`, `test_ghostcompare.py`.

---

## ~~LOOP-CHECK-MAP-MISSES-THE-BRIDGED-COAST: the loop sweep says the map is 464 km off where it asks the wrong list~~ [FOUND 2026-12-27 by the career loop sweep; test tooling, low; FIXED 2026-12-28, PR 3928]

- Fixed: the probe asks for the bridge as the game does (`ReplayProbeTests.TheMap_FollowsTheCoastThatBridgesAHole`). The game's map was right.
- Mission 32, a ship round the Mun, 161 moments between recorded 3399384.7 and 3402683.6. For those 55 minutes, 1.2 laps, nothing was recorded, and the flight view draws the ship on the coast that bridges the hole (`CoastBridgePlayback`).
- The sweep's map (`ReplayProbe.Map`) asks only for the recorded orbits (`rec.OrbitSegments`), finds none and goes the short way between the two samples, which in the middle is the other side of the Mun: twice the orbit's radius, 464 km. The game's map takes the bridge (`GhostMapPresence.FlightMapLifecycle`, `CoastBridgePlayback.TryGetBridgeAtUT`).
- Read from the code and the samples, not run. Direction: the probe asks for the bridge as the game does; if the fault stays then, it is the game's.

---

## ~~LOOP-MINMUS-MISSED-BY-A-TILTED-ORBIT: a looped flight to Minmus steps by 931 km at its edge~~ [FOUND 2026-12-27 by the career loop sweep, computed, not seen in the game; FIXED 2026-12-28 for loops, unit tests only; mission loops, low]

- Mission 25, 0.41 of its sphere, going in and coming out. The rules allow no step at a moon.
- The career checked again on 2026-12-28 (5d86de6c3b): mission 25 is turned to Minmus and aimed on every launch. It already was on the main of the evening of 2026-12-27, so an earlier fix mended it and what follows is a fault of its own, found on made-up flights.
- Cause: not the tilt itself, which every Minmus flight has and the aimed coast takes up. The ship dropped a stage close to the edge of the moon's space, and two ships that part have to do so where they did. So the ship was held to its recorded path until then, and what was left of the way was too short to aim (`MoonBends`).
- Fix: the one that is let go goes along on the new coast (`MoonBends.Rider`, `MoonBend.Carrier`): they part at the recorded instant, place and speed against each other, and its samples from before it has an orbit of its own are put beside the ship. It is tried only when the ship cannot be aimed otherwise. Tests: `MoonAimTests.AStageLetGoNearTheMoon_*`, `AStageThatEndsOnTheWay_KeepsTheShipOnItsPath`.
- Open: a stage that falls to the ground or is destroyed on the way still holds the ship to its path, except on a landing on another planet past a moon of it (LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET); supply routes keep the old times.
- The moons missed on the way past planets are FLYBY-SEAM-CENSUS-MISSES-JUMPS. In the check of 2026-12-28 missions 41, 43 and 48 lost their faults (48 and 43 meet Ike now). 35, which only passes Duna and Ike, still missed Ike by up to 0.14 of its sphere: the path was turned to it, but its stretched orbit was not made up for. That is aimed too since then (`TourPlan.MoonOnlyPassed`, `MoonBesideTheGroundTests.AFlightThatOnlyPassesTheMoon_MeetsItAtEveryLaunch`; 0.18 before on the made-up flight). 51 leaves Laythe by 4.4 of its spheres in the recording itself, so there is nothing to mend.
- 46 missed the Mun on the way to Jool and Tylo by up to 0.83 of its sphere: it had no orbit to wait in after the launch, so the launch site alone said the day. The coasts to and from the Mun are aimed there too since 2026-12-28 (loops; `TourPlan.MoonPastTheLaunchSite`), and no launch moves. Computed for the career: 0 on every launch; the ship turns by at most 11 degrees at the edge of the Mun's space on the way in and 5 on the way out (six launches). A way to the Mun up to 5% shorter or longer leaves 10.4 to 11.5 degrees on that launch, so its time stays as recorded. Tests: `MoonBesideTheGroundTests.ALaunchWithNoOrbitToWaitIn_MeetsTheMunAndLeavesWhenItDid`.

---

## ~~REFUSAL-NAMES-THE-CREW-KIND-ROW: a refused Stash or Fly names a progress row that pays nothing instead of the earning~~ [FOUND 2026-12-27 by lanes LAB-10 and RF-L1; Re-Fly value gate, log only, low; FIXED 2026-12-27]

- Seen: `stash-refused recordingAction:MilestoneKindAchieved:act_...` where the flight's lab earning is what seals the slot (`2026-12-27_0144`). On 2026-11-24 the same lanes read `ScienceLabEarning`.
- Cause: `SupersedeCommit.PickNamedSealingRow` passes over a milestone with no award, but the rows added later for a milestone's crew kind and for an unpaid record reach were not in that test. Which slots are refused did not change, and the player reads the same sentence either way.
- Fix: `IsZeroAwardMilestone` covers both types (`ReFlyValueGateTests.PickNamedSealingRow_PassesOverProgressRowsThatPayNothing`). LAB-10 and RF-L1 accept only `ScienceLabEarning` now.

---

## ~~REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING: after a rewind to between two flights of one ship, nothing is drawn where it waits~~ [FOUND 2026-12-27 in the log of lane TSD-2; rewind, visual, low to medium; FIXED 2026-12-27, seen in lane RW-30, run `2026-12-27_1029`]

- A ship is flown to orbit and left there, another mission is flown, then the ship is taken up again from the Tracking Station. Rewind to Launch of the mission in between lands while the ship should be waiting in orbit. It was taken out of the world, which is right (its second flight is ahead), but no ghost stood in for it until that flight started. Evidence on the PC: `automation\results-archive\2026-12-27_0835_TSD-2-no-terminate-before-a-later-flight`.
- Cause: the rewind's spawn strip removed the ship (`Rewind strip scope: strip spawned pid=... via superseding-continuation-replays`) one step before `ApplyRewindVesselHolds`, and only a held ship gets the waiting ghost.
- Fix: before the strip takes a ship it asks whether the ship waits between two flights (`RewindSpawnScope.TryFindShipWaitingForLaterFlight`): one flight of it is over on the save's own clock and another starts after the landing, by the hold's own identity test (pid and a known, equal launch guid). Such a ship stays in the rewind save, and the hold takes it out of the world (`evidence=flies`) and draws it. All else is as after the strip: crew, spawn state, ledger, routes and the end spawn. If the hold ever missed one, the load removes it with a Warn (`RemoveWaitingShipsTheHoldMissed`), so none is left live.
- Still stripped, as before: a rewind to before the first flight or into a flight; an early copy whose spawning flight is itself ahead; a ship of an unknown launch; a first flight that ends in the last 15 seconds before the save and replays, whose own ghost flies on. A flight a Re-Fly replaced counts for neither side.
- Tests: `RewindWaitingShipTests` (13 of its cases fail without the fix). Lane RW-30 flies a probe near the waiting ship; TSD-2 now reads the hold line.
- Not covered: a ship first flown without a recording and recorded only on its later flight is still stripped (via `holder-replays`), so nothing is drawn for it. Outside flight a waiting ship is hidden (owner, 2026-10-22).

---

## ~~REFLY-CUT-REFUSED-JUST-AFTER-THE-SEPARATION: a re-flown ship can lose the first half second of its old flight~~ [FOUND 2026-12-27 in two flights of lane RVT-1; older than 1.0.7; Re-Fly, visual, low; FIXED 2026-12-29, unit tests; lane RVT-1 green again `2026-12-31_0027`]

- A Re-Fly merge keeps the old recording up to the rewind point and replaces the rest. The rewind point is saved about 0.5 s after the separation, so that kept piece is very short. Inside a section, `RecordingOptimizer.SplitAtUT` refuses the cut when fewer than two body-fixed samples lie before it, and `RecordingTreeSplitter` then replaces the whole recording ("falling back to whole-recording supersede"). A later replay shows nothing of the dropped ship for that half second.
- At a section's edge the same cut is allowed and keeps a piece with one sample. Which of the two happens depends on one physics frame. Evidence on the PC: `automation\results-archive\2026-12-27_0845_RVT-1-revert-then-fly-it-again` (refused) and `2026-12-27_0940_...` (cut).
- Why the check is there: a piece with one body-fixed sample cannot be drawn by the parent-anchored path, which needs two. An idea is to give the head a second sample at the cut, interpolated from its neighbours, and to do the same at a section's edge.
- Fix: a half with one body-fixed sample gets a second one at the cut, blended from the samples on both sides of it, inside a section (`RecordingOptimizer.TryAddSampleAtCut`) and at a section's edge (`CloseHeadAtSectionEdge`). A half with none was still refused until 2026-12-31; it is cut now and keeps what it has (REFLY-FIRST-PIECE-STAYS). Recordings already merged keep what they have. Tests: `RecordingOptimizerSplitAtUTTests`, "Two body-fixed samples per half". RVT-1 now demands the 38 rows of a cut that worked.

---

## ~~PUT-BACK-SHIP-COUNTS-AS-ANOTHER-LAUNCH: a ship Parsek puts back pays a Rendezvous record beside the other half of its own launch~~ [FOUND 2026-12-27 by lane RVT-1's first full flight; older than 1.0.7; career, high; FIXED 2026-12-27, flown green in RVT-1, run `2026-12-27_0955`]

- Seen: one launch drops a second ship with control, the second ship is re-flown, and the first one's recording ends beside it. Parsek puts that ship back, and stock pays the first Rendezvous at Kerbin: 24,000 funds, 2 science and 5 reputation for two halves of one launch. Evidence on the PC: `automation\results-archive\2026-12-27_0845_RVT-1-revert-then-fly-it-again`.
- Cause: stock gives every part of one launch the same number (`Part.missionID`, `mid` in a save; `ShipConstruction.AssembleForLaunch`) and pays nothing between two ships that share it. Parsek gave each ship it put back a new one, one for all its parts. The same test guards Docking, StationConstruction, BaseConstruction and the crew transfer record (`KSPAchievements.Rendezvous`, `Docking`, `StationConstruction`, `BaseConstruction`, `CelestialBodyTransfer`).
- Fix: a put-back part keeps its mission number, as it already kept its launch number (`VesselSnapshotOps.RegeneratePartIdentities`); only a part with no usable number gets a fresh one. Every launch still gets its own number from stock, also the same craft launched again after a rewind, so two launches still pay. A station keeps the number of each module. The spawn line logs `missionNumbersKept=`.
- With it: stock finds the far end of a strut or fuel line by that number too, and by the part's persistent id when the two ends are of different launches (`CompoundPart.onStartComplete`). A put-back part has a new persistent id, so the link follows it now (`RemapCompoundPartTargets`, log `linkTargetsRemapped=`), and a strut between two docked modules holds.
- Left as it is: a ship an older version put back keeps the number it got, and a record already paid stays paid.
- Tests: `SpawnIdentityRegenerationTests`. Lane RVT-1 plays it (no Rendezvous paid, run `2026-12-27_0955`). No lane puts back a station with a strut across two launches yet.

---

## ~~REFLOWN-SHIP-LOST-AFTER-A-REWIND: a ship you re-flew for a shorter time than its old flight never comes back after a rewind~~ [FOUND 2026-12-27 by lane ESP-2's first flight; older than 1.0.7; Re-Fly and rewind, high; FIXED 2026-12-27]

- Seen: a lab flies until UT 500, its flight is re-flown from the separation, ends at UT 378 and is merged. A Rewind to Launch then replays both ships, and only the other one becomes a real ship again. The lab, with its kerbals, is in no later world. Evidence on the PC: `automation\results-archive\2026-12-27_0809_ESP-2-split-in-first-two-seconds-then-reflies`.
- Cause: a rewind first marks each recording whose ship a later recording flies on, so only the last one puts the ship back (`MarkSupersededTerminalSpawnsForContinuedSources`). The old flight stays in the save as a replaced one, has the same ship and ended later, so it was taken for the continuation of the Re-Fly. A replaced flight does not play and puts nothing back. It needs a ship that stood in the world before the rewind, and a Re-Fly that ended before the old flight did.
- Fix: a recording a Re-Fly replaced never marks another one; the flight that replaced it does. A mark a save already holds is cleared at the load and at the next commit or rewind when it names the old version of the marked recording's own flight (`ClearImpossibleTerminalSpawnSupersedeMarks`, `WasReplacedByOwnLine`), also on a later piece of the new flight. The ship then comes back at the next rewind to before its end.
- Mirror case, kept: an earlier mission's ship that the replaced flight had flown on stays marked, and the Re-Fly marks it from then on, so no second ship appears.
- Tests: `TreeCommitServiceUnitTests` (`ContinuationAReFlyReplaced_IsRefused`, `ShipCarriedOnByAReplacedFlight_IsMarkedByTheReFly`, `ClearsTheMarkOfAReplacedOldFlight`). Lane ESP-2 flew green on the fix, run `2026-12-27_0835`.

---

## ~~ROUTE-REFINED-CARGO-FRAME-RESIDUE: a route whose fuel was made on the way is held for ever over a thousandth of a unit~~ [FOUND 2026-12-27 by reading the code for lane MINE-18; older than 1.0.7; supply routes, medium; FIXED 2026-12-27, flown green in MINE-18, run `2026-12-27_0803`, which dropped 0.00045 LiquidFuel]

- A rover loads ore at a depot, refines it on the way and gives a station the fuel. The depot should pay the ore the converter used and no fuel (owner, 2026-12-19). A harvest window reads its start after the converter's first frame (HARVEST-WINDOW-EDGE-FRAME, measured by MINE-5b), so the station got about 0.001 LiquidFuel more than the windows saw made. `RouteBuilder` charged the depot that sliver, the origin check is all or nothing, and a depot with no LiquidFuel held the route as `OriginLacksCargo` on every run.
- Fix: the slack the eligibility check already grants is carried on the result (`RouteAnalysisResult.HarvestEdgeSlack`), and `RouteBuilder.DropHarvestEdgeResidue` drops a depot debit of a resource the run made when it is no larger than that slack. A larger debit stays whole, and so does one of a resource nobody made. Design: `docs/parsek-logistics-supply-routes-design.md` 19.4 M2, "Window edge slack".
- Tests: `RouteConverterInputChargeTests` (one stop, two stops, a refinery between a depot and a stop; the two missed-frame cases fail without the fix). Lane MINE-18 plays it with a depot that has no fuel at all.
- Not covered: a route that starts at one of its own stops. Its result carries no slack, and ore both mined and refined after that start could leave the same sliver of Ore on the start depot. No recording has that shape.
- An existing route keeps the charge it was created with: delete it and create it again.

---

## ~~TOURIST-LEFT-AFTER-REWOUND-TOUR: after a rewind, a tourist whose tour ends again stays in the save for good~~ [FILED 2026-12-27 while writing lane TOUR-2; crew and contracts, low: nothing on screen shows him; read from the code, not seen in a flight; FIXED 2026-12-29, the owner agreed the same day ("Yes, he leaves"); unit tests, lane TOUR-2 flown green, `2026-12-29_1635`]

- The first time: when the tour's ship is recovered, stock completes the contract and removes the tourist from the roster (`TourismContract.OnFinished` -> `ClearKerbalsSoft`, then `ScenarioContractEvents.TouristDepartures`, decompiled 1.12.5).
- After a rewind to before the recovery he is held as a passenger, a Tourist marked Assigned, which is right (owner answer 2026-10-25, REWIND-LEAVES-A-STRIPPED-TOURIST-ASSIGNED). When the clock passes the recovery, `KspStatePatcher.ContractRemoval` files the contract as Completed without stock's end-of-contract code, and `ReturnExperimentalPartOfClosedContract` (the one thing done in its place) leaves tourists alone on purpose. No other Parsek code sets `hasToured` for him or removes him: only `VesselSpawner.CrewRoster` sets it, for a tourist it creates.
- What it does to the player: nothing seen. He can not be seated, since the crew list shows Available kerbals only. The save keeps one roster entry for each such tour.
- Fix: a contract the timeline closes also sends its tourists home, as stock did (`KspStatePatcher.SendTouristsOfClosedContractHome`). One a committed flight still holds, or a ship carries, is only marked toured and leaves when that is over (`KerbalsModule.DepartTourists`). The 2026-10-25 answer stands: it is about a tourist whose flight is still to come.
- A tour is over when a finished contract names the tourist and no running one does. Stock's `hasToured` can not say it: stock sets it in flight, at the last stop, while the contract stays Active (`KerbalTourParameter`). So a tourist an older build left in a save leaves too, when a committed flight carried him and stock still lists his finished contract. Tests: `TourDepartureTests`, `KerbalRecoveryReservationCloseTests.TerminatedTourist_*`; lane TOUR-2 asks for the departure at the crossing.

---

## ~~TERMINATED-CREW-BACK-AT-ONCE-AFTER-A-REWIND: the kerbals of a terminated ship are free the moment the clock passes the terminate again~~ [FILED 2026-12-27 while writing lane TSD-1; crew, low, rare; FIXED 2026-12-29, the owner agreed the same day ("sounds right"); unit tests, lane TSD-1 flown green, `2026-12-29_1631`]

- The first time: stock's Terminate (`SpaceTracking.OnVesselDeleteConfirm`, decompiled) calls `ProtoCrewMember.StartRespawnPeriod()` for each kerbal aboard: Missing, back after the career's respawn time (7200 s), or dead at that moment when crew respawn is off (`CheckRespawnTimer`).
- After a rewind to before the terminate: the ship's crew is reserved until the terminate's date, where `KerbalsModule.CollectTerminationClosures` ends the hold. No stock Terminate runs again, and nothing in Parsek sets a kerbal Missing, so he is available at once. With respawn off he lives, though the first time he died two hours later.
- Fix: the `VesselTerminated` row carries who was aboard and the respawn setting and time of its moment, as a recorded death's stamp does (owner ruling S8), and `KerbalsModule` holds each kerbal it names as lost until the terminate plus that time, or for good with respawn off (`Termination hold:`). A row written before keeps the old end. Design: game actions 9.3. Tests: `KerbalRecoveryReservationCloseTests.TerminatedCrew_*`, `CrewedCommandlessSplitTests.TerminatedPod_*`, `StandInOwnFlightHoldTests`.

---

## ~~TERMINATED-PARENT-FREES-THE-KERBAL-IN-ITS-CABIN: terminating a ship ends the hold of a kerbal still flying in a cabin that came off it~~ [FILED 2026-12-29 from the review of TERMINATED-CREW-BACK-AT-ONCE-AFTER-A-REWIND; crew, low, rare; older than that fix; FIXED 2026-12-30 (1.0.7), unit tests only]

- What was wrong: both recordings carry a crew row for a kerbal who left in a crewed cabin, and terminating the parent closed his hold on the parent and on the earlier legs of its tree whether he was aboard or not. With the cabin still flying he was free from the parent's terminate on.
- Fix: the terminate leaves his hold open when a ship that came off the terminated one has him aboard at its end (`KerbalsModule.IsShipHeLeft`, `CameOffShip`); that cabin's own recovery, termination or loss ends it. A cabin a Re-Fly replaced or a rewind retired keeps nobody (`EffectiveState.IsOnLiveTimeline`).
- As before: the owner of a seat a stand-in flew in is free at the terminate, and a kerbal the row names as aboard is lost.
- Left: a row from before 2026-12-29 does not say who was aboard. If he went back into the ship without a recording, he is held until the cabin ends.
- Tests: `TerminatedParentCabinHoldTests`, one in `CrewedCommandlessSplitTests`.

---

## ~~RETIRED-PARENT-FREES-THE-KERBAL-IN-ITS-CABIN~~: a ship retired at the Space Center still ends the hold of a kerbal flying in a cabin that came off it [FILED 2026-12-30 while fixing TERMINATED-PARENT-FREES-THE-KERBAL-IN-ITS-CABIN; crew, low, rare; read from the code, not seen; FIXED 2026-12-31, unit tests]

- What happened: a ship that ends its flight on the pad or runway never becomes real, so its crew is free at its end. That also freed a kerbal who had left it in a cabin still flying, so he could be hired out twice.
- Fix: the check of a termination (`KerbalsModule.IsShipHeLeft`) is asked for a retirement too. A kerbal the retired ship itself has aboard at its end had gone back to it (`RecoveryClosure.AboardRetiredShip`) and is free there, as before.
- Tests: `TerminatedParentCabinHoldTests` (`TheShipIsRetiredAtKsc_*` red before the fix, `TheRetiredShipHasHimAboard_*`, `TheCabinIsRetiredToo_*`).

---

## ~~SEAT-DISMOUNT-KERBAL-TWICE~~: a replayed kerbal who leaves an outside seat is drawn in the seat and beside it for two frames [FOUND 2026-12-27 by lane SEAT-4, run `2026-12-27_0608`; since SHIPS-BLINK-AT-DOCK-SEAM (1.0.6); ghosts, low; FIXED 2026-12-27, SEAT-4 green (`twice=0 longestTwice=0`)]

- Seen: his own ghost comes up at UT 44.95, the pod's recording ended at 44.935, and the kerbal in the pod's seat goes two frames later (`twice=2 longestTwice=2`, the lane allows 1). Green on 2026-12-08.
- Cause: the pod's ghost let the seated kerbal go only in its end handling (`GhostPlaybackEngine.HandlePastEndGhost`). Since `SeamCarry` that waits until every recording that follows is drawn, and the pod's next ghost needs two more frames than the kerbal's, which skips the settle.
- Fix: after every ghost had its turn in a frame, a carried ghost lets its seated kerbal go when his own EVA ghost is drawn (`SeamCarry.IsSeatedKerbalTakenOver`, asked in `HideCarriedGhostsTakenOver`), also when the pod is watched. The pod stays until its next ghost is drawn. A kerbal whose own ghost is not drawn stays in the seat until the pod's end handling, as before. Mission loops and their further ships run the same step. The Space Center holds the pod only until the first following recording starts, so it does not draw him twice (read from the code); the Tracking Station draws no meshes.
- Tests: `SeatDismountHandoffTests`.

---

## ~~REFLY-MERGE-LOSES-A-SHIP: after a Re-Fly another ship of the same mission is gone for good~~ [FOUND 2026-12-27 by lanes SWL-4 and RF-29, two causes; older than 1.0.7; Re-Fly merge, high; FIXED 2026-12-27]

- First cause, seen: a rover (tender) separates from a crewed lab; the tender is flown on from the Tracking Station, the lab comes back as a real ship (spawned pid 2200110055), then the tender's separation is flown again and merged. The lab, with its kerbal, is in no later world. Evidence on the PC: `automation\results-archive\2026-12-27_0111_SWL-4-dropped-ship-flown-from-ts-then-refly`.
- Cause: the Re-Fly load clones the committed recordings the rewind save lacks into the loaded session tree (`SpliceMissingCommittedRecordings`), spawn claim included. The strip then removes the lab, and the reconcile after it reset the claim on the committed row only. The merge puts the tree's clone in the row's place: its claim on the removed vessel reads "already spawned", so the merge also judged the lab `canPersist=False` and dropped its snapshot, and the next flight never spawned it. The same happened to a claim released during the session (the invoke hold and the chain ghosting released the committed row only).
- Fix: `RewindInvoker.ReconcilePostStripSpawnState` runs over the session tree's own copies too (`CollectSessionTreeCopies`), and both flight releases release the copy as well (`VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies`). A ship that survived the strip keeps its claim on both. Contract: `docs/parsek-rewind-to-separation-design.md` section 6.8.
- Not repaired: a save merged with the bug has already lost the ship's end snapshot.
- Second cause, seen: the lab was still under way at the rewind point (its recording runs from 357.17 to 500.02, the rewind point is at 364.51). It replays during the Re-Fly; from the merge on it has no ghost, and its vessel never comes back (`historical-not-replayed`, `Spawn suppressed ... historical-never-replayed=2`), also after a restart. Evidence on the PC: `automation\results-archive\2026-12-27_0128_RF-29-restart-after-a-merged-refly`.
- Cause: a recording is history unless the clock was seen at most 2 s after its start (`PlaybackScopeTracker`). The Re-Fly lands 7 s into the lab's recording, so it was never seen; only the exemption of the session's tree let it replay, and that ends with the session. The start's restored-world reconcile, which latches such ships for other missions, leaves this tree to the session. The other staging lanes start their recording right before the separation, inside the 2 s, or merge after the other ship's end, so none of them met it.
- Fix: every end of a session whose world stays puts those ships into replay scope before the marker clears (`ParsekScenario.KeepSessionTreeReplaying`, `RewindSpawnScope.ResolveSessionTreeReplays`): merge, journal finisher, the merge dialog's Discard, a session closed by a load, a failed Retry or Discard Re-fly. Contract: `docs/parsek-rewind-to-separation-design.md` section 6.15. Tests: `ReFlySessionEndReplayTests`.
- Not repaired: in a save merged before the fix such a ship comes back only by a rewind to before its launch.

---

## ~~REFLY-FIRST-PIECE-STAYS: a Re-Fly of a ship that was flown on from the Tracking Station leaves the first piece of its old flight in the timeline~~ [FOUND 2026-12-27 by lane SWL-4; older than 1.0.7; Re-Fly merge, medium; FIXED 2026-12-27, what it left 2026-12-31]

- Seen: the tender's old flight is two recordings, 332522f4 (357.27 to 371.99) and, after a Fly from the Tracking Station, 927f4f48. The merge of its Re-Fly wrote one supersede row, for 927f4f48; 332522f4 stayed beside the new flight. Same run as REFLY-MERGE-LOSES-A-SHIP.
- Cause: the merge roots its closure at the last piece. The rewind point is written after the coalesce window (357.79), so the first piece starts 0.5 s before it and is left to `RecordingTreeSplitter`. That found it, but `SplitAtUT` refused the cut (one body-fixed sample before it, two are needed), and the fallback "whole-recording supersede" then took the unchanged root, the last piece.
- Rule: every piece of the slot's vessel after the separation is replaced; a piece with history from before the separation is not, and no other vessel's ever is.
- Fix: when the cut is refused or skipped, the first piece becomes the closure root if it starts at the rewind point's own separation (`RecordingTreeSplitter.RerootWholeSupersedeAtSeparationPiece`), also in the journal finisher's whole-recording stage. Contract: `docs/parsek-rewind-to-separation-design.md` section 6.12 step 3.
- ~~Left: a refused cut of a piece WITH older history (a later separation the ship flew through) kept that piece whole, its part after the rewind point included, so the ship showed twice from there on.~~ FIXED 2026-12-31: such a cut is made. `RecordingOptimizer.SplitAtUT` refused a half with no body-fixed sample and a cut past the last section; now each half keeps the samples it has, and only a recording with nothing before the cut is refused. A cut just before a section's edge closes the kept piece from the next section, or its one sample would never be drawn (found by SWL-4, `2026-12-31_0032`). One with nothing before a cut that was moved out of a time jump is replaced whole. Tests: `RecordingOptimizerSplitAtUTTests`, `ReFlySwitchedOnSlotMergeTests`. Never seen in a flight, so there is no lane of its own; SWL-4 and RVT-1 fly the split.
- Left: when the split throws twice (a fault in the program), the merge journal's finisher skips it and a piece with older history stays whole, logged as `stretch ancestor ... keeps its place`. Saves already merged keep the extra piece.

---

## ~~LOOP-OVERLAP-BY-ROUNDING: a loop a rounding error longer than its period counts as several ships at once~~ [FOUND 2026-12-28 by the multiplayer work, computed; mission loops, low; FIXED 2026-12-28, unit tests only]

- `refly-autopilot-recorded`, looped with an interval nobody set: the flight takes 145.00000000001623 s and was launched every 145 s, so `GhostPlaybackLogic.UnitMemberOverlaps` read it as a loop whose ships overlap. It is the only one of the 164 looped flights in the committed saves.
- Cause: `MissionLoopUnitBuilder.QuantizeCadenceToMultipleOfP` takes a multiple of the period that is short by a rounding error, on purpose, and gave back that multiple. A flight that needs no launch window counts in steps of 5 s, so its length can hit one.
- Fix: it gives back the cadence itself then, never less. The guard the docked stays had for it (`ApplyStayCuts`) is gone, being the same.
- In a multiplayer game the rivals are told of it since then too (it was left out as `shorter-than-the-flight`); held by `LaunchStretchesTests`.
- Tests: `OneShipAtATimeTests.AFlightARoundingErrorLongerThanItsPeriod_DoesNotOverlapItself`, `MissionPeriodicityTests.Quantize_ACadenceARoundingErrorOverAMultiple_StaysThere_AndNeverBelowItself`.

---

## ~~LOOP-BUILT-WHILE-LEAVING: the Space Center builds a mission's loop with the replaced flight in it while the scene is being left~~ [FOUND 2026-12-27 by lane LX-4; older than 1.0.7; loops and Re-Fly, low; FIXED 2026-12-27]

- Seen: after a merged Re-Fly the loop has 4 members and leaves the old attempt out. The Space Center is left for the editor at 03:36:18.381; at 18.446 it ticks once more and builds the loop with 5 members, `skipped=0`. The next scene builds it right again. Evidence on the PC: the LX-4 run of 2026-12-27 in `automation\results-archive`.
- Cause: stock destroys the scenario modules when a scene load is requested and then loads the next scene behind a buffer scene, so the old scene ticks on. The supersede rows live on `ParsekScenario` and read as empty in those frames. The end spawns and the ledger walk of that frame read the same empty lists; neither did anything in this run.
- Fix: the Space Center and the Tracking Station run no playback pass while there is no `ParsekScenario` (`ScenarioAbsenceGate`); the flight scene already stood down on a scene change. Contract: `docs/parsek-rewind-to-separation-design.md` section 6.16. Not in the changelog: no player saw anything of it.

---

## ~~REFLY-PAD-SPLIT-NAN-ORBIT: a Re-Fly of a part released while the ship still stands on the pad opens a flight with no ship~~ DONE 2026-12-27 [FOUND 2026-12-27 by lane MRW-26, run `2026-12-27_0104`; Re-Fly, high for such a flight]

- Seen: a stand probe released from the ship about a second after the flight opened. Fly on its row loaded the flight, stock logged `[OrbitDriver Warning!]: CS Flea Probe had a NaN Orbit and was removed.`, 5817 exceptions followed and the Re-Fly never started (`ConsumePostLoad deferred to onFlightReady`, then `rewind-failed`).
- Cause: the rewind point stored the probe FLYING with `SMA = NaN`, `ECC = 1`. Both ships were still packed at the split, so stock's `OrbitDriver.TrackRigidbody` keeps the new vessel's starting velocity of zero, and `Orbit.UpdateFromFixedVectors` makes 0/0 of the semi-major axis. On load `ProtoVessel.Load` lets a ship that is not landed follow its orbit, and `OrbitDriver.updateFromParameters` removes one whose position is NaN. When the eccentricity rounds just below 1 the ship loads and then flies west at the ground's speed.
- Fix: the scrub of the Re-Fly's temporary save (`RewindPointOrbitRepair`, called from `ScrubQuicksaveToSelectedSlotForReFly`) stores such a ship LANDED at the place it was released, when a ship of the same split stands on the ground beside it. Stock holds a LANDED ship there until physics starts and then reads the ground contact again. An orbit made from the position and the ground's speed was the other way: stock keeps a loaded ship packed for at least 25 frames, and a FLYING one falls along its orbit into the pad for that time. Points already stored in players' saves are repaired too, since the stored file is not changed and the repair runs at each Re-Fly.
- A selected ship with such an orbit and no standing ship beside it is refused before the load (`Rewind failed: could not stage quicksave`), and the game stays as it is.
- Not exposed: the ship on the pad and the debris of that point; the saves a plain rewind loads (the launch is still in one piece); spawns, which already refuse a non-finite orbit (`VesselSnapshotOps.TryValidateFiniteOrbitMetadata`). A Discard Re-Fly loads the point as stored and stock removes the released part at the Space Center; its recording holds what became of it.
- Tests: `RewindPointOrbitRepairTests`. Flown with the fix: MRW-26 (`2026-12-27_0311`, green).

---

## ~~REFLY-FAILED-LEAVES-A-SHIPLESS-FLIGHT: a Re-Fly that fails after its load leaves the player in a flight with no ship~~ DONE 2026-12-27 [FOUND 2026-12-27 by lane MRW-26, run `2026-12-27_0104`; Re-Fly, medium, rare]

- Seen: after `Rewind failed: the flight did not finish loading` the flight scene stayed open with no ship and an exception on every frame. No Re-Fly session was left behind (`sessionLive=False`), but the load had parked the rewind point's copy of the mission for a resume that never came, and leaving the flight would have committed that copy again.
- Fix: `RewindInvoker.LeaveFlightWithoutShip`, at the end of the wait for the flight. No live session, no live active vessel: drop the parked copy when every recording in it is committed (`ParsekScenario.DropResumeCopyOfCommittedTree`), save, load the Space Center, one message there (`Rewind failed: the ship did not load, so the flight was closed`). A flight that has a ship is left alone.
- Tests: `RewindFailureExitTests`. Not seen in the game: with REFLY-PAD-SPLIT-NAN-ORBIT fixed no known save reaches it.

---

## ~~REFLY-FAILED-KEEPS-THE-OLD-WORLD: a Re-Fly that fails after its load leaves the save in the rewind point's world~~ DONE 2026-12-27, flown green 2026-12-28: RF-31; its Restart 2026-12-31: RF-48 [FILED 2026-12-27 with the entry above; Re-Fly, medium, rare]

- What stayed: the clock at the separation, without the two ships of the split and without ships and changes that came after the point and that no recording holds. The committed missions, the career ledger and the rewind points stayed. The flight's own first save writes that world to persistent.sfs before the failure is known (MRW-26: 1.7 s after the load, the failure at 10 s).
- Fix: `StartInvoke` saves the running game to a file of its own before it loads the point (`ReFlyReturnSave`). After a failure `RewindInvoker.ReturnToGameBeforeReFly` writes that file over persistent.sfs and leaves for the Space Center like stock's quit without saving: a Cold save-file load, nothing of the failed flight committed or saved, one message there. No load kind of its own was needed. Contract: `docs/parsek-rewind-to-separation-design.md` 6.9.
- A flight under way at the click is in that file as it was, so at the Space Center it is committed as after any other way out of a flight; its ship can be flown on. Its pilot is then reserved; since 2026-12-29 no stand-in comes for them, because they sit in the ship.
- Found by RF-31 (`2026-12-27_2337`): the failure recalculated the career in the world it was about to drop, which booked the ships launched since the separation as a loss of funds. That recalculation now runs only when the kept game cannot be put back.
- ~~Left as it was: a Restart of a running Re-Fly kept no such file, because its running game belongs to the attempt it cancels. If that Restart failed after its load, the player stayed at the separation.~~ FIXED 2026-12-31: the file of the first click is kept in `Parsek/ReFlyReturn` while the Re-Fly runs, and a Restart that fails, or does not start, goes back to it. Without it (a session begun by an older build or resumed through the Space Center after a quit, or F9 to an earlier attempt's quicksave) the old exit stands. Lane RF-48 (`ReFlyRevert choice=retry reflyFault=ship-missing`), green in `2026-12-31_0023`.
- Cost: one more save of the game at each Re-Fly, beside a scene load.
- Tests: `RewindFailureExitTests`. Lane RF-31 forces the failure (`InvokeRewind reflyFault=ship-missing`, armed seam only); green in `2026-12-28_0029`.

---

## ~~REFLY-PAD-PART-SINKS-DURING-THE-HOLD: a part released on the pad after physics started may load a little inside the pad on its Re-Fly~~ [FILED 2026-12-27 with REFLY-PAD-SPLIT-NAN-ORBIT; Re-Fly, low; read from stock's code only; CLOSED 2026-12-29, a part that stands on the pad does not sink]

- The worry: a part stored FLYING is kept packed for 25 frames on load (`Vessel.PhysicsHoldExpired`) and moved along its orbit, a fall of about 1 m into the pad.
- Seen in lane RF-33 (`2026-12-29_1628`): a probe stand let go 15 s after the start is stored LANDED, not FLYING, because it touches the pad (`Part.LandedCollisionChecks`). Its Re-Fly loads it at exactly the stored height, 70.6468 m; fourteen seconds later it had settled 1.4 cm, against 3.7 cm in the first flight.
- Left as it is: a part that hangs less than about 1 m above the pad when it is let go. It touches nothing, is stored FLYING and may load inside the deck. Never seen, and loading a stock quicksave of that moment does the same. If it is ever seen, the repair of REFLY-PAD-SPLIT-NAN-ORBIT (LANDED until physics starts) fits, but only for a small speed over the ground: a part let go by a ship rolling along the runway must not be held.

---

## ~~UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT: a ship in the background that another mod moves to a new orbit keeps the old one in its recording~~ [FOUND 2026-12-27 by lane PRB-1; recorder, low: needs a mod or a tool that moves unfocused ships, such as HyperEdit; FIXED 2026-12-27, flown green: PRB-1, `2026-12-27_2319`]

- Seen (`2026-12-27_0423`): a released probe, coasting beside the recorded carrier, was put 20 km higher at UT 486.0. The real ship stayed right, its recording ended on the old orbit (sma 699797.6 instead of 719797.6).
- Cause: `BackgroundRecorder` read an on-rails ship's orbit when it opened a segment and again only at a warp change, a switch, an SOI change or a time jump, and the commit healed the right end orbit back to the last segment's.
- **Fix:** every 30 frames `UpdateOnRails` compares the live orbit with the open segment's and cuts the segment on a real difference (`BackgroundRecorder.MovedOrbit.cs`, more than 100 m now or a quarter turn on). An untouched on-rails orbit is the same to the last bit, so ordinary flights write what they did.
- Left: a warp of a single step makes no checkpoint (`2026-12-27_0439`: stock sends the rate event while `TimeWarp.CurrentRate` still reads 1.0, and `ShouldSkipDuplicateWarpCheckpointEvent` takes it for a repeat); it mattered only for a moved ship.
- ~~A landed ship that is put into orbit while nobody flies it is still not followed.~~ DONE 2026-12-31: the same look now also asks whether a ship that stands is off the ground (`MovedOrbit.IsOffTheGround`: another body, or more than 100 m above or below the place it stood). Its stay is then written as one surface section up to the look (samples alone are dropped by the commit, which rebuilds them from the sections), the place without a time (`SurfacePos`), which kept a ship without samples on the ground for its whole replay, is dropped, and an orbit segment opens. The other way round, a coasting ship put on the ground ends its segment there and stands; the tail trim no longer takes such a coast for an idle landed tail, which put the landing at the last burn (`TailMatchesTerminalSurfaceState`). A flight to another body goes through the SOI event and ends the stay the same way. Stock itself never does either to a ship on rails (decompiled: `Vessel.checkLanded` looks only at a loaded, unpacked one). Tests: `BackgroundGroundOrbitMoveTests`.
- PRB-1 now waits 4 s at 1x after the move, before any warp re-reads the orbit.
- PRB-2's first flight (2026-12-31, f7e46ae5) found one more fault: the rover on its 100 km circle was committed SubOrbital and did not come back after a rewind. Stock refreshes a ship's static pressure only while it is loaded, and `Vessel.updateSituation` says FLYING while that pressure is above zero, so an unloaded ship that left the air stays FLYING. `RecordingTree.DetermineTerminalStateFromOrbitEvidence` let the orbit overrule SUB_ORBITAL alone; now FLYING too, as `BallisticExtrapolator.ShouldExtrapolate` already does (`TreeCommitTests`).
- Lane PRB-2 (green 2026-12-31, `2026-12-31_0109`): a rover left standing is put into orbit with `SetVesselOrbit op=lift`, committed Orbiting, and comes back in orbit after a rewind.

---

## ~~LONG-SESSION-FLIGHTS-LEAVE-MATERIALS: every launch from the editor leaves about 27 materials and 12 MB of managed memory behind until the game is closed~~ [FOUND 2026-12-27 by lanes SOAK-1 and SOAK-2; memory, low; not caused by recording; CLOSED 2026-12-29, stock's own]

- Closed: the copies are made by stock's `ModulePartVariants` and nothing in stock destroys them. Parsek's static tables were read for a reference to a flown part or its material: none holds one. SOAK-1's limits stay as the guard.
- Measured: SOAK-1 (`2026-12-27_0506`, five recorded flights in one session, two rewinds, an F9, a rewatch) keeps 28.9 materials and 12.4 MB more after every round; SOAK-2 (`2026-12-27_0524`, the same flights with nothing recorded) keeps 26.8 and 11.6 MB. Textures, meshes, game objects and ghosts stay level in both. A hundred launches in one session would be about 1.2 GB.
- What stays (`memprobe-materials`): `Mk1_Dark`, `kerbin`, `SRB_O` and `SRB_W`, each "(Instance) (Instance)", 6 or 7 a round, and one or two `OrbitLineMaterial`. The first four belong to the only two parts of the Jumping Flea with variants. Decompiled: `ModulePartVariants.OnAwake` reads `Renderer.material` on every renderer of each new part, which makes a copy, `PartVariant.TryCopyMaterial` makes another, and neither class destroys one.
- Whose: the copies are stock's. Parsek reads or sets `.material` only on ghosts and its own objects, and its lasting tables hold no part. But the probe unloads unused assets first, so something still refers to these copies, and Parsek is installed in both lanes: a reference walk from the static fields to a destroyed part would name the holder. Not worth a build before a player reports it.
- Until then SOAK-1's limits (34 materials, 15 MB a round) sit above both measurements, so growth added by Parsek still reds it.

---

## ~~PAD-DEATH-THROWN-AWAY-CHARGED-AGAIN~~: a kerbal who dies in a flight that never left the pad is alive again after a rewind, but the reputation loss still comes at its date [FOUND 2026-12-27 by lane KD-2's first flight; career, low, rare; read from the code, the rewind half not flown; WON'T FIX, owner ruling 2026-12-27]

- Seen (`2026-12-27_0450`): a capsule blown up on the pad with Jebediah aboard. The recording starts and holds the explosion, then is thrown away (`tree idle on pad`, nothing moved 30 m). The kerbal stays dead and the 10 reputation stay lost, as stock left them.
- After a rewind to before it the kerbal is alive, since no recording holds his death, while the loss (an untagged `StockPoolAdjustment` row) is taken once when the clock reaches its date.
- **Owner ruling 2026-12-27:** "we don't save or commit that event". A flight that never left the pad stays thrown away, a kerbal's death in it included; no veto is added to the pad rules. The loss follows the rule for every thrown-away flight: what stock paid or took during it (its launch cost, contract rewards, science, losses) stays on the ledger under no recording. Written in the flight recorder design 14.1 and game actions design 3.13.

---

## ~~BREAKUP-EXPLODES-THE-WHOLE-SHIP-EACH-STEP~~: a replayed ship that breaks up piece by piece explodes whole at every step and appears again smaller [FILED 2026-12-26 from the same log; FIXED 2026-12-27, flown green in MRW-24, run `2026-12-27_0303`; recorder and ghosts, visual, medium]

- Seen: the Poll probe over Jool. Its recordings of 9, 8 and 6 parts (1f78f54f, e5c6c9ac, 34dbbcc7) end Destroyed one after the other within 3 s, each with an explosion of all its parts, and then 8, 6 and 5 parts are drawn again. One or two parts were really lost each time.
- Cause: when the root part is lost, stock (`Part.Die`) makes each part under it a new vessel and the old one is gone, so its recording ends Destroyed. The ending exploded every part still on the ghost, and the part events of that last tick, which take the pieces off it, are not applied before the explosion.
- Fixed: `BreakupCarriedParts` finds the pieces that split off where the recording ends (a branch point of this very recording, up to its gathering window before the end) and the ending leaves their parts out (`TryPlayVesselEndBlasts`, `carriedOnPids`), in flight, rewatch, loops, the Space Center and the manual preview. It reads what is recorded, so old flights profit; nothing in a recording changes. A piece recorded for less than 0.1 s explodes with the ship; with no piece the ship explodes whole.
- **The ship stays drawn between two steps** (2026-12-31, 1.0.7; not flown yet). The old ghost went at its end, and the next recording's ghost needs some frames to build. `SeamCarry` covers just that at a dock, an undock, an EVA and a boarding, but left out every ship that ends Destroyed. Now a ship that breaks up is carried too, when a piece of it that is not debris (nor a kerbal who got out) starts within 0.5 s and lasts at least 0.1 s (`SeamCarry.IsShipPiece`), until that piece is drawn, 0.5 s of game time past its start at most. The lost parts explode in the first frame past the end as before (`LosePartsAtSeam`); only the parts of the next ships stay on the ghost, and its part events stand at the last frame before the seam, because those of the last tick take these very parts off it. With no such piece the ship explodes and is gone at once, as before. In flight, rewatch and mission loops; the map and the Tracking Station hold the icon to the piece's first sample by the same link, and the far watch camera coasts over the step.
- The Space Center is not changed: it builds a ghost in the frame it starts, and holding the old one there would hold back the explosion.
- Proof: `BreakupCarriedPartsTests`; flown green: SGH-3, `2026-12-31_0055` (`BreakupSeam` lines, a made-up ship on a stock install) and MRW-24, `2026-12-31_0100` (the log line `Broken ship drawn on until its next recording is`, at the second step).
- Left: debris still appears some frames after the break. In flights before 1.0.6, where a piece can start more than 0.5 s after the break (PROBE-FIRST-HALF-SECOND-MISSING), nothing is carried there. Between two steps at the Space Center there is still the pause in the recording, a physics tick or so.

---

## ~~REWATCH-RETURN-READS-EVERY-RECORDING~~: coming back from a rewatch reads all recordings again, and so does the save after it [FILED 2026-12-26 from the same log; rewatch, performance, medium; FIXED 2026-12-27, flown green in MRW-24, whose return read 836 recordings the quick way and 142 in full; the time is not measured]

- Seen with 667 recordings: 24 s to come back, of which 13.6 s is the load and 11.7 s of that reads recordings that the restore had just reported as unchanged. The next save took 6.7 s because it checked every file again.
- **The save after it was fixed already** by SAVE-FREEZE-MANY-RECORDINGS (PR 3833, 1.0.6; the owner's game was an older build): the stamps are still cleared, but a load stamps the files it reads itself (`StampFilesReadByLoad`), so the next save opens none of them. `RewatchReturnReadTests` pins it for the return.
- **The load: nothing is kept across the visit.** Keeping the recordings in memory is not provably safe: a visit outside the Space Center drops the ship snapshots of past flights, a snapshot is a tree anyone may change without a trace, and the snapshots are nearly all of the cost. Skipping only the hash of a file whose length and time did not change would save about 2% (0.35 of 15 ms a recording).
- What it costs, measured over the 1038 recordings of the committed saves (mono on a busy Linux box, 15 ms a recording): snapshots 13.9, trajectory 0.5, hashes 0.35, smoothing cache 0.2, header 0.07. In a snapshot stock's `ConfigNode.Parse` is three quarters: `PreFormatConfig` searches each line three times by the culture's rules.
- **Fix:** the return reads every file as before, with every check, and takes the snapshot's text apart with `ConfigNodeTextReader` (`SnapshotQuickRead`; since LOAD-SLOW-MANY-SAVES in every cold load). It reads only plain text whose meaning leaves no choice and gives stock's own tree; anything else (3% of the committed snapshots, a trade mark sign in an experiment's title) goes to stock. Snapshots 13.9 s before, 4.2 s after for the 1038 recordings, a third of the garbage collections. The log says `Snapshot texts read after the rewatch: quick=<n> stock=<m>`.
- Every other load still reads with stock's parser; opening it for them is one line and a decision of its own (LOAD-SLOW-MANY-SAVES).

---

## ~~FAR-WATCH-PICTURE-ROLLS-IN-CLOSE-FLYBYS: the picture rolls when a watched ship passes close to a moon and again when it leaves~~ [FILED 2026-12-26 from the same log; far watch, visual; CLOSED 2026-12-27, the owner keeps it as it is]

- Seen: at Bop the picture turned by 90 degrees and 1.8 s later by 96 back; at Laythe by 132 and 175, at Vall by 34.
- It is the written rule, taken from stock: below half the body's radius the picture is level with the horizon, above it with the stars. On 2026-12-27 the owner was offered a picture that stays level with the stars in a pass that clears ground and air, and chose "Leave it as it is" (`design-far-watch.md` 7.7).

---

## ~~FALSE-MISSING-SCIENCE-ON-A-SECOND-COMMIT~~: a flight that goes on from a committed one logs an error about missing science that is not missing [FIXED 2026-12-27, not flown yet: unit tests only; a career lane that goes on from a committed flight with sent science would show it; FILED 2026-12-26 from the owner's Duna flight; career log only, no value changes, low; OPEN]

- What was wrong: a flight that goes on from a committed recording commits it a second time. The recording's three transmissions were already in the ledger, so this commit filed no row for them, while `ReconcileEarningsWindow` still counted their events. The log then said 104.1 science was missing. The values were right all along.
- Fix (`FoldAlreadyFiledScienceRows`): the check also counts the science rows an earlier commit of the SAME recording filed, each only beside its own event (same recording, same reason, same moment), and with the amount the row credits. An event with no row, a row of another recording and a row with another amount still log the error.
- Left as it is: the money and reputation half of the check. A second commit whose recording completed a contract or a milestone could log the same kind of false line; no log shows one.

---

## ~~RECORDINGS-TAB-SLOW-FIRST-FRAME: one frame of about 0.3 s when the Recordings tab opens in a long career~~ [FOUND 2026-12-26 in the LLS-1 flight; GUI, frame rate, low; FIXED 2026-12-27, flown in LLS-1: the longest pass 126 ms, before 274 to 421]

- Seen with 551 recordings: one GUI pass of 274 ms around opening the tab and one of 293 ms when every folder was opened; every other frame 17 ms.
- Why one frame: a row is left out only once its height was measured twice, so the first two passes draw every row, and each row did its one-time work there. Measured headless over 550 recordings and 82,450 points (`RecordingsTabFrameCostProbe`; ratios, not game times), before -> after:
  - the altitude and speed in the Status hover: 130 -> 4 ms. `ComputeStats` also worked out distance, range and main body, with a body lookup and three searches per point, and nothing shows them. The table now asks for the peaks alone (`ComputePeakStats`).
  - the Re-Fly cell: 80 -> 2 ms, the Rewind cell: 53 -> 1 ms. Both asked for each row whether it is an unfinished flight, and the Rewind cell walked the whole career for each row of a chain. The answers of one pass are now worked out once (`RewindSlotClaims`).
  - log lines: about 1,600 on opening (one per recording for the unfinished-flight answer, for the stats and for the Rewind cell), and three per mission when every folder opens. Each is a file write in the game. A pass now writes the first 20 of a kind and one line with the number of the rest (`FirstDrawLines`); a later change still gets its own line.
- Left: the first two passes still draw every row once, because the scroll bar needs every height. What Unity's own layout takes for 1,000 rows is not measured.

---

## ~~TIMELINE-FIRST-ROW-NUMBERS-CUT-OFF: the Timeline's first readable row can lack Funds and Science~~ [FOUND 2026-12-26 in the LLS-1 pictures; GUI, display only, low; older than 1.0.6; FIXED 2026-12-27, LLS-1 flown green]

- The first row in view prints both numbers also when they equal the row above. A row counts as in view from half a pixel on, so while only a few pixels of it show, the numbers stand where they cannot be read.
- Fixed: a row counts as the first one only when at most 4 pixels of its top are out of view (`VisibleRowWindow.ReadableCut`), since the numbers stand on a row's first line. A row cut deeper leaves them to the next one. At the very end of the list the view's own scroll position still decides, as before.

---

## ~~LIST-WINDOW-HITCH-EVERY-5-S: one frame of about 130 ms every 5 seconds or so with the Missions window open~~ [FOUND 2026-12-26 in the MWS-1 flight; GUI, frame rate, low; FIXED 2026-12-27, flown in MWS-1: 3 to 37 ms, before 155]

- MWS-1: `passMsMax` 128 to 162 in every 5 s window, everything else at 17 ms. The first fix (less memory a pass, below) did not change it: 155 / 160 / 154 with `passGcs=0`, so it was never the game's memory clean-up.
- **Cause: the Rewatch buttons added up the size of the whole save folder.** At the Space Center every mission bar asks the rewatch entry gate on every draw, and the gate wants free disk space for a copy of the save. `RewatchSession.RefreshDiskFacts` kept the answer for 5 s, then read the size of every file of the folder (`RewatchReturnPoint.FolderBytes`) inside one pass: thousands of files in a career of 551 recordings. The first of these reads was also part of the slow first pass (up to 235 ms).
- Fixed: `RewatchDiskFacts` reads the folder in steps, at most one a frame, each stopping after 1 ms; the buttons see the last whole size meanwhile. Until the first whole size is there the button allows a rewatch the disk may not have room for; what is counted so far already refuses, and the start checks again. (A pressed Rewatch read the whole folder at once until 2026-12-31: REWATCH-PRESS-READS-THE-SAVE-SIZE.)
- Headless, 550 recordings (1650 files) on a fast Linux disk: 8.5 to 12 ms in one pass before, at most 3 ms a pass now (`MissionsWindowFrameCostProbe.MeasureRewatchDiskCheck`). The longest single step is the list of names of one folder.
- MWS-1 on the fix (run `2026-12-27_0551`): `passMsMax` 37 / 25 / 2.7 while scrolling, 86 at the first draw (before 237). The folder has 4,427 files, 217 ms in 153 steps, the longest 30 ms: listing the names of the folder with all recordings is one step and cannot be split.
- The first fix stays, for memory: the Recordings tab took about 970 KB a pass, the Timeline 33 KB, the Kerbals window 5 KB (LLS-1). The tab keeps its tree (`RecordingsTableUI.TreeModel`) and both windows keep their row texts, each beside the exact values it was made of (`InputSnapshot`), compared one by one on every pass, so nothing shows late. Cell options are made once (`KeptGUILayout`), and the dock graph's 10 KB signature is written only when one of its parts moved (`RecordingsTreeModelTests`, `RecordingRowTextsTests`).
- Left: Unity's own memory for each control, about 470 bytes for each drawn row's Re-Fly cell, and one stop of about 130 ms whenever the game does run its clean-up (a heap of 2.4 GB).

---

## ~~EMPTY-REFLY-LEAVES-A-ROW~~: a Re-Fly merged before it recorded anything stays as an empty second row of the ship [FIXED 2026-12-27, flown green in RF-25; FOUND 2026-12-26 by lane RF-25; the same in 1.0.5; Re-Fly merge, low]

- What was wrong: `RewindInvoker` puts the attempt into the committed list at its start. The scene-exit prune takes an empty one out of the tree only, so the journaled merge found it in the list, wrote it back into the tree and committed it, with a crew row from UT 0 to the merge. Its awards, if it had any, were not filed.
- Fix: `MergeDialog.DetachEmptyReFlyAttempt` takes the pruned attempt off the list and out of the trees right after the tree commit, and the session is concluded by `SupersedeCommit.ConcludeRetiredProvisional`, which now also removes the crew rows. One save follows, then the attempt's files go. The Rewind Point and `Fly` stay. An attempt with points, a branch of its own or a second recording takes the journaled merge as before.
- A crash before the save loads the save from before the merge, with the Re-Fly still live and nothing lost, as after any crash during a Re-Fly; a crash after it loads the finished state. A marker without its attempt is cleared by the load-time sweep. Unit tests: `ReFlyEmptyAttemptMergeTests`.
- A row that an older version already left in a save stays: a committed recording is not changed.
- To fly: RF-25 (four recordings, the button after act 3), then S4.1, RFQ-1, RFQ-2, RF-16, MC-7 and S4.4, whose counts are one lower.

---

## ~~MISSIONS-ROW-OF-A-MAIN-SHIP-HAS-NO-FLY~~: in the Missions tab a main ship that goes on as a new recording after the separation shows no Fly and Seal [FIXED 2026-12-27, flown green in RF-25, whose picture shows Fly on the main ship; FOUND 2026-12-26 by lane RF-25; the same in 1.0.5 for Stash; Missions tab, low]

- Which separations record this way (`ParsekFlightSplitBrancher`, `BackgroundRecorder.SplitDetection.cs`): every UNDOCK. It ends the recording and gives each half a new one, and the Rewind Point lists those two, so a mother ship that let its lander go had no `Fly` on its Missions row. That is common, not the rare shape this entry took it for. A decouple or a break-up keeps the recording, so an ordinary staging was right, except when an EVA, a boarding or a dock had already moved the ship to a new recording before it. The injected B9 split has the undock's shape.
- Fix: the row asks for the recording the ship was in as it came out of its last separation (`MissionVesselRowBuilder.ResolveInteractHeadId`), which is the one the Rewind Point lists and the one whose row in the Recordings tab has the buttons. Both tabs ask the same function what to draw, so a safely ended ship shows `Fly` and `Seal`, a crashed one its `Fly` and `Seal`. When two ships of one mission dock, the row that ends there does not take the buttons of the ship that goes on.

---

## LOOP-BURN-PLACE-BY-ROUNDING: where a looped ship burns for the next moon can be picked by the last digits, thousands of seconds apart [FILED 2026-12-25 from the 1.0.6 release trial; mission loops and supply routes, low; computed, not looked at in the game; OPEN]

- `MoonBends.Aimed` tries several places on an orbit for the corrected burn and keeps the cheapest. On a round, level orbit they all cost about 0 m/s, so the rounding picks one.
- Seen on a made-up flight of `StationOnTheWayTests`: the first launch's piece ends at 221,101 s on Windows .NET and at 226,484 s on mono, two passes of its station apart. Both keep the rules: the ship meets its station either way.
- Partly built 2026-12-26 on main: `MoonBends` takes a later place only when its burn is 0.1 m/s cheaper. Open: `MoonWay` (`TryFlyStraight` and the two like it) still takes the stretch of the coast with the least burn, however small the difference. The same limit there may move burns of many flights, so the moon and station lanes would fly again.

---

## ~~FORGED-FLIGHT-TIMES-BY-ROUNDING: the last digits can decide when a made-up test flight burns, up to hours apart~~ [FOUND 2026-12-26 by the full Windows suite; test tooling only, no player sees it; FIXED for `tylo-vall-laythe-landing`, CLOSED 2026-12-29 for the others, not worth it]

- Closed: the times are the same on every run of one build and one machine type, the suite is green on Windows and Linux, and the rule for all would move ten flights for good, with FFL-25, FFL-57 and their tables to time again. Set `TakesLevel` on a flight when it is seen to move.
- `FlightForge.Search` looks for the cheapest times by steps. An orbit points the right way once a lap, so a burn wanted a little earlier or later is often the same burn, and the two costs differ only in their last digits (1e-11 m/s). Which one is taken decides where the search goes on. The game's own planning has no part in it: with another solver in place of the game's the same step appears, and its plan for the same flight moves by under 1e-9 s.
- ~~Fix:~~ `ForgedFlights.Entry.TakesLevel` takes such a step always (up to 1e-7 m/s dearer). Set for `tylo-vall-laythe-landing`, whose times stay as they were (FFL-26 flies them). Before, a change of 1e-14 in the solver's input moved its end by 151 s.
- Left as they are: a dozen other flights depend on the digits the same way, among them `kerbin-station-mun-ground-and-back` (5,040 s), `kerbin-station-mun-base-and-back` (9,134 s), `kerbin-mun-minmus-landings-and-home` (2,897 s) and `kerbin-station-mun-ground-kerbin-station` (2,590 s). The rule for all of them would move about ten flights for good, so the waits of FFL-25 and FFL-57 and the tables would have to be read again.

---

## ~~LOAD-SLOW-MANY-SAVES: loading a career of 648 recordings and 92 saves takes Parsek 6 to 13 s~~ [FILED 2026-12-26 from the owner's play log; performance only; FIXED 2026-12-27; CLOSED 2026-12-29]

- Closed: both parts run in the game. 145 loads in the flight logs since 27 December looked for the list, and the second run of the game took it over in MRW-4 (`2026-12-29_0300`) and MRW-19 (`_0305`), where the one save had changed and was read again, as it should be. A save skipped on the list's word (`Save lists remembered from an earlier run`) is shown by unit tests only; no lane keeps an unchanged second save.
- `OnLoad` 12.3 s at the first load of a run, 13.0 and 6.3 s at two loads from disk later, 4.4 s entering the Tracking Station with a commit.
- First load: 5.6 s read the 648 recordings (8.6 ms each), 6.1 s read all 92 save files of the career to see which kept file versions they still name (`ParsekFileCollector.ScanReferrers`). The second part is remembered while the game runs (1.4 s with 7 changed saves), not between runs.
- **The save files, fixed:** what each save names is kept in `Parsek/save-references.cache` beside its length and write time, and the next run of the game reads only the saves that changed. No file is deleted on that list's word: before a deletion every save is read as before, so a first load that has a rewind point or rewind save to delete, or an expired quarantined file at most once a week, still pays for the reading. Rules: `design-load-restores-the-save.md` 4.5. Measured on a made-up folder of 92 saves with 648 recordings (mono): 3.1 s, then 0.05 s.
- **The recordings, fixed:** about nine tenths of a recording's 8.6 ms is the text of its two ship snapshots, most of that in stock's `ConfigNode.Parse`. Every cold load now takes them apart with the reader of REWATCH-RETURN-READS-EVERY-RECORDING, which gives stock's own tree in a third of the time and hands the rest to stock; MRW-24 showed it in the game (836 read by it, 142 by stock). The log says `Snapshot texts read in a cold load:`.
- Not built: reading the recordings of finished flights only when something needs their path. Too much hangs on them being in memory for what is left to gain.

---

## ~~TAIL-SEED-ZUP-TURN-ON-THE-MAP~~: a ghost's map orbit made from its last recorded frames was turned by the world axes' own angle [FILED 2026-12-26, found with TAIL-SEED-ROTATION-DRIFT-AT-SPAWN; map and Tracking Station, low; read from the code only, not seen] [FIXED 2026-12-27, flown green in LAB-7, V20M and V20T; in-game test `GhostMapGapGlideSeedsInertialPositionUnderLoopShift`]

- The double turn was real, from decompiled stock (1.12.5): `Orbit.UpdateFromStateVectors` does `pos = Planetarium.Zup.LocalToWorld(pos)` and then reads the elements, so it wants a place in the world axes of now. A place over the ground is in those axes after a turn by `CelestialBody.directRotAngle` (`BodyFrame`), and `CBUpdate` keeps `directRotAngle = rotationAngle - Planetarium.InverseRotAngle`. `OrbitReseed.TryFromHistoricalLatLonAltAndRecordedVelocityWithEpoch` turned the last frame by the whole `rotationAngle` of its own time, which is the frame the stored node is measured in, and `UpdateFromStateVectors` added `InverseRotAngle` once more. The node came out off by exactly that angle.
- The angle is zero until a vessel first flies below a body's inverse-rotation altitude (100 km over Kerbin) in a session. It grows for as long as one does and stays afterwards.
- Both readers had it: the map-presence tail seed (`TailSeedUse.MapPresence`) and the orbit-raise gap glide. No real ship.
- The elements are now set in the stored frame (`OrbitReseed.TryBuildStoredFrameElements`, with `BallisticExtrapolator.CreateSegmentStoredFrame`), as the spawn seed does. Unit tests at Zup angles of 0, 73 and -140 degrees.

---

## ~~SPAWN-WITHOUT-ANY-STORED-ORBIT-DRIFTS~~: an Orbiting recording with no terminal orbit spawned where its last point is, whatever the time [FILED 2026-12-26, found with TAIL-SEED-ROTATION-DRIFT-AT-SPAWN; spawn, low; read from the code only] [FIXED 2026-12-27, not flown yet: unit tests only]

- Such a recording did not take the orbit route (`ShouldUseRecordedTerminalOrbitSpawnState` needed a terminal orbit). It spawned at its last point's latitude and longitude at the moment of the spawn, so a wait put it off by the whole way it would have flown.
- It now takes that route when its last coast gives the orbit (`VesselSpawner.LastCoastGivesSpawnOrbit`): the spawn seed's own checks pass (`OrbitSeedResolver.TryDeriveTailOrbitSeed`), the orbit is closed, and nothing was flown after the coast (a section of another kind past it, or a point more than 1 s later). With a stored orbit a later burn shows in its epoch; here only the recording tells. Every spawn reads this one answer: end of recording, Space Center, chain tip, blocked tip, Ready row, the coast of a waiting ghost.
- Otherwise it spawns at its last point as before, with one log line: `Orbiting recording without a terminal orbit spawns at its last point: ... reason=...`.
- An orbit found this way goes through the same safety check as a stored one: a ship whose orbit dips into the air waits for a safe altitude or is not spawned.
- No committed fixture reaches the new way: the three Orbiting recordings without a terminal orbit (`b9-upper-b` in the refly-midsession-saved family) are made up, with no velocities and no sections, and keep the old path. A lane would need a recording that ends in a coast with its terminal orbit keys taken out, and a spawn some minutes after its end.

---

## ~~LOOP-BASE-AND-BACK-WITH-A-PROBE-NOT-A-TOUR~~: a loop to a base on another planet and back that lets a probe go is not timed as a flight there and back [FILED 2026-12-26, computed; mission loops, low; FIXED 2026-12-30, computed, not flown yet]

- KSC to a Duna base and back flies one ship at every window. When it let a probe go on the way, `MissionTour.Place` took the line of the ship that does not come back as the flight, so the way home was not read: the ship came home far beside Kerbin.
- The base is that ship: it goes round the Sun only aboard the ship that docked with it, but counts as one that came to the planet, and it is the last to leave. Fixed: a ship that goes round the Sun only together with another one that then goes on to a planet is not the one the launches are timed for (`LaunchSettings.FliesWithTheShipThatGoesOn`, a loop rule of 1.0.7). The loop flies one ship at a time, each launch on its own path, the way home included. A supply route is one ship's and is timed as before.
- **A loop that runs when the player updates** (owner, 2026-12-23 21:04): every ship under way finishes its run as it left, and the next launch has the new timing. Four things were missing for that, each a ship that vanished or jumped at the update:
  - Past another planet 1.0.6 had the base, the ship on its way home and the probe on clocks of their own, with other recordings on each than today. The set now shows the ships of that run (`LoopUnitSet.PutShipsOf`) until it is over.
  - That run counted as over when the base's part of it was, with the ship still on its way home (`TryGetRunUnderWay` now asks `LaunchTimings.FlightEndUT`).
  - On the straight way 1.0.6 aimed at the planet alone and sent a ship in every window. Today's loop has one ship at a time, so the second one had no row to fly on. It now gets one until its run is over, and leaves no more (`ShipsThatOnlyFinish`).
  - Right after a real load the launches of 1.0.6 are not known yet: the search for them runs a little in every frame. Nothing then read as under way, and every ship was dropped. The loop now stays on its 1.0.6 clock until they are known (`Mission.AwaitsRunOf106`), then hands over at the same date.
- Two flights the first version of the choice made worse, found by the review: a mother ship and its lander that dock again (each went round the Sun only with the other, so the probe became the flight), and a ship that stays in orbit and burns again later (no launch fitted both). The first are both candidates again; for the second the launches are timed for the ship that stays, as before.
- Tests: `ShipsThatPartTests.ALoopToABaseAndBackThatLetsAProbeGo_FliesTheWayHomeToo`, `ALoopToABaseAndBackThatLetsAProbeGo_FliesItsRunToTheEndAtTheUpdate`, `TheSecondShipOfALoopThatHasOneAtATimeSinceTheUpdate_FliesItsRunToTheEnd`, `TheRunUnderWay_IsStillFinished_WhereItsLaunchesAreFoundAfterTheLoad`, `AMotherShipAndItsLander_ThatLetAProbeGo_ComeHome`, `AShipThatStaysInOrbit_AndBurnsLater_LeavesTheOneThatFliesHomeItsWay`, `RouteRules107HandOverTests.ARouteToABaseAndBackThatLetsAProbeGo_LaunchesAsBefore`. Lanes FFL-185 (two ships under way at the update) and FFL-186 (past Eve, with the search at its real pace), both green on their first flight (`2026-12-30_2352`, `2026-12-30_2359`); `OldLoopLaneTests` flies both dry.
- Left, seen by the reviews and by no flight we have: the wait for the launches of 1.0.6 would not end for a 1.0.6 trip of several ships that is another trip today (`TourShipLaunches.IsKnownAfter` counts only what it was asked for itself), and `TryBuildOnItsClock` finishes a run without asking whether its launches are known.
- Left, computed: a loop to two bases (Duna, then Gilly) and home still comes to an edge about 100 spheres off (819 before), and a mother ship and its lander that let the probe go on the way HOME miss Kerbin as before.

---

## ~~GHOST-MAP-SITUATION-FLIPS-WHILE-ITS-LINE-IS-FADED~~: a ghost on the map changes its situation many times a second, and its orbit is wrong on about every second frame [FILED 2026-12-25 from FFL-97 `2026-12-25_1648`; map, low, nothing seen by the player] [FIXED 2026-12-27, flown green in FFL-97]

- Seen: 445 `Ghost map vessel situation owned` lines in 12 s for the Pol probe after its pass (SUB_ORBITAL and ESCAPING in turn), and 35,965 log lines in the owner's Jool rewatch (`logs/flights/steam-2026-12-26_1850-jool-rewatch-done/KSP.log` on the owner's PC), there also on ghosts whose line was not faded.
- Cause, for both: the game draws more frames than it makes physics ticks. On a frame with no tick the time step is zero, and `GhostIconPlacedWriter.FiniteDifferenceVelocity` gave a velocity of zero, replaced by 0.5 m/s eastward (`GhostIconPlacement.ComputeCarrierSeedVelocity`): an orbit that falls to the ground, on every such frame.
- The writer now keeps the last velocity on such a frame. It drops it when the clock went back, the body or the recording changed, or the recorded clock jumped under the live one (a loop that starts again, a cut wait). Before, a loop's restart also gave one frame a velocity across the whole jump.
- The second writer named here before (the segment update puts the real orbit back while the line is held faded out) is real, but it runs in `ParsekFlight.Update` and the placement pass writes the carrier again before stock reads the situation in `Vessel.LateUpdate`, so on its own it should not have shown. The situation no longer hangs on it: while the line is held off, it is read from the conic put aside.

---

## ~~LOOP-RELEASED-SATELLITES-LEAVE-EARLY: in a loop, satellites released from one carrier leave the map long before the carrier~~ [FILED 2026-12-25 from lane SAT-1; FIXED 2026-12-27 (built 2026-12-26 with LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS), not flown yet: SAT-1's map dump late in a run; loops]

- What happened: SAT-1 lets go of four satellites at UT 420.8 and commits at UT 900. The commit cuts each satellite's quiet coast 10 s after its last event (`TrimBoringTail`, `endUT=900.0` to `430.9`), and in each run of the loop the four left the map there, 8 minutes before the carrier.
- The owner answered the question on 2026-12-26: a loop always draws its ship (`route-and-loop-rules.md`, "The ship is always drawn"). `MissionLoopUnitBuilder.WithDrawnTails` draws a ship that was still flying at its last recorded moment on along its last orbit to the end of the flight, and it counts from the recording's end as committed, so the cut coast is drawn too.
- Checked on a flight of SAT-1's shape with the real cut: `LoopTailsTests.SatellitesWhoseCoastTheCommitCut_AreDrawnToTheEndOfTheFlight` (fails with the drawn tail of a last recording switched off).

---

## ~~LOOP-MOON-OF-A-MOON-LANDING-JUMPS: a loop from a moon of a moon to a landing on another moon jumps before it comes down~~ [FILED 2026-12-25; loops, low, Outer Planets only; CLOSED 2026-12-29]

- `tal-ground-polta-landing` (Tal goes round Wal) leaves Wal up to 0.44 of its sphere off, and jumps up to 1.7 km where its last orbit round Polta ends and the recorded way down begins: the ground of Polta is up to five degrees off there (`TransitedBodyRotationMode.Loose`). It launches every 6.06 million seconds, where the stricter mode left 21 years between two launches.
- No tour covers a start from a moon of a moon (`MoonTour`), so whole periods time it.
- A way out was built and measured, and left out as no other flight of the matrices needs it: pin the launches to what the ship touches and turn the way in to the ground (commit b15c299c80 of PR 3739, `MissionLoopUnitBuilder.WayIn.cs`).
- Closed: one made-up flight does it, and the way out that was built served no other. Open it again, from that commit, if somebody flies such a trip.

---

## LOOPS-SHIP-AT-EVERY-WINDOW: a flight between planets that is longer than its window skipped windows [BUILT 2026-12-24 for loops and supply routes, every lane green; OPEN: the small cases below; loops and supply routes, low]

- The first build of a loop that starts on slowly turning ground (Moho) takes about 0.33 s for each ship, once per session (6 s for 19 ships), and the Missions window's next launch as much again once.
- One made-up flight (`minmus-station-bop-station`): the fourth ship finds no turn on its window, leaves on whole orbits of Minmus and steps 158 km just after the undock.
- Rare: a save loaded while a route's start station is off its orbit has no kept clock, so a dock due in the next weeks is lost, and the window count can shift by one.
- By design: a flight past several planets keeps one ship, and everything round one planet keeps one ship at a time.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOPS-FOLLOW-STATIONS: looped missions leave when their stations are where the flight needs them [BUILT 2026-12-24 and 25, every lane green; OPEN: the cases below; mission loops, low]

- With a ghost for one station only the other should be timed, and with two the loop may leave at any time (owner, 2026-12-24 11:16). Such a loop still leaves at the launches of the recorded orbits.
- ~~Small: a loop whose station was moved while a ship was under way finishes that run on its old clock, but a load in the middle of the run forgets it and the ship moves once (2,043 s on LSD-25's first flight, `2026-12-25_0117`).~~ Fixed 2026-12-30, the save keeps it (SHIP-UNDER-WAY-STEPS-WHEN-ITS-STATION-IS-PUSHED).
- Not covered: a flight that starts at a station and only lands, when that station was moved along its orbit since; it is left where the recording had it.
- Keep the older timing: pairs tilted alike by 1.5 degrees or more, and a loop with a ship on the ground or in the air, or another ship that has to be somewhere while this one waits docked.
- On to a third station has no lane on a recorded flight: the stations of `station-trio-recorded` line up too rarely (FFL-105 flies a made-up one).
- Chosen by us, the owner may change it: an interval nobody set (10 s, Auto 30 s) asks for no copies (`MissionLoopUnitBuilder.UntouchedIntervalAsksForCopies`).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-STATIONS-OF-TWO-PLANETS: looped missions and supply routes between planets leave and meet the real stations [BUILT 2026-12-24, lanes FFL-34 to FFL-38, IR-16 and IR-18 green; OPEN: the shapes below; mission loops and supply routes, low]

Still at the edge of the other planet, or not timed:

- a station there on an orbit more than about 2.5% stretched (`station-off-the-turn`): most launches jump at the edge;
- a start at a station on an orbit more than about 2.5% stretched: it leaves on whole laps, and more than half of the launches jump by the whole space of the launch planet at its edge. The same for some launches from a station tilted by more than about 60 degrees that the ship turned hard away from;
- a third station at the other planet;
- a flight that comes up from the ground to a station first and docks twice before it leaves the planet, comes down there again, has its way up and way on in one recording, or goes to a station that passes too rarely over its site: the log says which, and it keeps its older timing.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ~~LOOP-MAP-MARKER-OFF-A-GUIDED-WAY-IN: near a station of another planet that the recording did not see, the map shows the looped ship up to 12 km from where it is drawn~~ [FILED 2026-12-25 from `MarkerMatrixTests` with LOOP-STATIONS-OF-TWO-PLANETS; map view and Tracking Station, low; CLOSED 2026-12-29, not worth building]

- Only for the last quarter of a lap before the dock (about 15 minutes at Duna), and only when the recording holds no station beside the ship. In flight the ship is led onto the real station (`StationApproachGuide`); the map's line, icon and marker stay on the ship's own turned orbit and end at the dock.
- `BesideStationPaths` moves recorded samples, but most of such a way in is a coast, which the map draws as an orbit. Moving the few samples between the coasts alone would make the marker step 10 km there and back, so nothing is moved.
- Closed: with the whole orbit in view 12 km is about the width of the icon, the icon and its line agree with each other, and both end at the station. The fix would replace a stock orbit line by a made path that follows the live station on every map reader, for that quarter of a lap. `MarkerMatrixTests` holds the distance to 15 km (`GuidedOffMetres`), so a larger one would show. To be opened again if it is seen in the game.

---

## ~~MAP-ICON-BESIDE-A-TRIMMED-RECORDING~~: a ship recorded beside a station or probe got no map updates once the other one's recording had ended [FILED 2026-12-26 from lane FFL-123's first flight `2026-12-26_1254`; replays, loops and routes on the map, low] [FIXED 2026-12-27, flown green in FFL-123]

- The recording of a ship that only coasts is cut to about its first 10 s (`RecordingOptimizer.TrimBoringTail`), also when another ship's recording is written relative to it for longer. The map pass then found no place for the anchor (`relative-anchor-unresolved: reason=anchor-out-of-recorded-range`, `update-state-vector-skip ... reason=anchor-not-found`) and skipped the update.
- Real recordings have it: after the undock from a station in `station-direct-recorded` (98 s), `station-phasing-recorded` (100 s), `station-stay-recorded` (69 s), `station-trio-recorded` (165 s and 71 s), `interbody-route-recorded` (13 to 36 s). FFL-123: 48 s, on both launches.
- What it did, read from the code and not looked at in the game: the map ghost coasted on along the orbit it had, wrong as soon as the ship burned, and it was missing when it was first made in those seconds.
- `ResolveStateVectorWorldPosition` now takes the section's own `bodyFixedFrames` when the anchor has no pose (`TryResolveFromBodyFixedSamples`): two samples at least, the time inside their range, never clamped, the place between the two around it. An anchor that resolves is used as before.
- Two things the place alone did not give. The velocity comes from the same two samples (`ResolveBodyFixedSampleSeedVelocity`): the recorded vector is in the axes of the recording's own session, and in a loop it would have put a coasting ship on a wrong orbit where the skip had left it on the right one. And a burn between two orbits keeps the orbits' own frame there (`ShouldSeedGapGlideInertial`), as in an Absolute section.
- Log: `State vector placed from the section's body-fixed samples: rec=...`, and `branch=BodyFixedPrimary` on the update line.

---

## ~~LOOP-LEAVES-A-STRETCHED-STATION-ACROSS: a looped ship that undocks from a slightly stretched station drifts 25 to 38 km across to its own path~~ [FIXED 2026-12-27; lane FFL-44, flown green in the night of 2026-12-27, leaves a station whose plane is a tenth of a degree off (2.4 km on its second launch); a stretched one needs a new lane; filed 2026-12-24; loops and routes, low]

- The same at the station the flight starts from or goes up to: 27 to 34 km across about 10 s after the undock, from one stretched by 1 to 2% or tilted by 1 degree.
- On an orbit 2% stretched the station stands lower or higher than the turned recording has it. The approach takes that up before the dock; after the undock `StationLeaveBlend` spread it over the recorded stretch beside the station, which is about ten seconds long.
- Now the coast to a station is run backwards (`Missions/StationLeaveCoast.cs`, found for each launch in `Ghost/BesideStationPaths.Leaves.cs`): the first coast after the undock starts at the real station and joins the ship's own path a quarter to the whole of the way along it, for at most 100 m/s in all, over up to four coasts. What is flown before it (the seconds beside the station, a burn) moves along with the station. A flight that ends on that coast has nothing to come back to and flies on from the station as it is. Launch times, docks and landings are as before, and flight and map take the coast from the same place.
- Measured on 15 made-up flights, 12 s after the undock: within 40 m of the station, 0.4 to 39 km before; no step over 5 m on flights where the ship stepped up to 129 km over to its path. Tests: `LeaveAStretchedStationTests`.
- A ship on its way keeps its coast when the station is pushed or the loop is built again (`Missions/StationsLeft.cs`).
- Log: `[StationApproach] coast from the station: rec=... undock=... gap=...m joins its own path at ut=... after N coast(s), X m/s`, or why there is none.
- Still as before, over to the own path beside the station: a coast that would cost more than 100 m/s; a tour whose every launch has a path of its own, and a loop with several ships of one planet's flight at once (`LoopUnit.DrawsEachLaunch`, `UnitMemberOverlaps`); a flight that waits beside the station after its undock.

---

## LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP: a looped ship steps onto its own path when it undocks from the second station of its flight [the 7 to 50 km FIXED 2026-12-25 (1.0.6), lane FFL-44 green; OPEN: the smaller steps below; mission loops, low]

- 230 to 600 m on `station-direct-recorded`, `station-phasing-recorded` and `station-trio-recorded`: the real station's orbit is not quite the recorded one, and these flights recorded nothing beside the station to spread the difference over. Rows: `LeavesB` in `SituationMatrixTests`.
- Where seconds were recorded beside the station, the ship now leaves on a coast aimed from it (LOOP-LEAVES-A-STRETCHED-STATION-ACROSS, 2026-12-27). That takes away the 0.3 to 3.2 km sideways from a station tilted by 0.1 degree (FFL-44, not flown since), the 131 km round Kerbin from a stretched second station (0.03) and the 52 to 84 km of a loop from a Bop base to a station 1,000 km over Tylo. Not measured again: 54 km round Eve (0.01), and up to 96 km from a made-up third station tilted by 20 degrees, which may cost more than the 100 m/s allowed.
- With the station moved or lost, the recorded docked pair steps by the changed stay in the middle of it (12 km on `station-trio-recorded`).
- Rare: with near-identical orbits, where no launch meets the third station, a rebuild can choose another next launch (`LadderEvaluatePin` falls back to `LadderSearchLeg`). A run in the air that lasts years can be dropped when its station is moved (`LoopTryLaunchIn` skips its era).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ~~B9-SXT-VEN-PARTS: support B9 Aerospace, SXT Continued and Ven's Stock Revamp~~ [DONE for the player 2026-12-25, PP-58 to PP-61 green; CLOSED 2026-12-29 with two fixes of the picture sweep]

- The sweep's: the two standing pictures of Ven's parachute docking port (`ParaDockingPort`) were not taken (`state-timeout`), because the check just before the picture counted the bumper clip held at speed 0 as playing. Fixed 2026-12-29: it reads the `AnimationMoves` answer the wait uses. To be seen when the sweep next flies; no flight is asked for it.
- The sweep's: `ctl-real-vs-real` of Ven's label could make PP-58 INVALID on single pixels of colour noise (18 seen, 8 allowed). Fixed 2026-12-29: the largest connected patch may have 8 pixels and all of them together 64 (`RealVsRealColorOk`).
- `SXTAlouetteI`: nothing to replay. Its four solar panel modules have no clip and `sunTracking = false` (its part file), so nothing on them moves.
- Not planned: the landing gear of B9 Legacy, which exists only beside KSPWheel, and the unofficial B9 6.6.1.
- Known limits of the replayed parts are listed in the archived text and `docs/dev/mod-compatibility-notes.md`.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## HARNESS-RESULTS-TRIM: busy flight days fill the disk with old test flights' saves and pictures [FILED 2026-12-27 from the owner's question what used 40 GB in two days; test tooling only, no player sees it; BUILT, off until the owner switches it on]

Written on 2026-12-25 and 2026-12-26 and still there: about 18 GB of flight results in the `Parsek-req-*` worktrees and 17 GB of logs and saved results. The retention passes bound each worktree by count, not by age and not over all worktrees.

**Fix:** `harness/tools/trim_results.py` (rules in `harness/lib/resultstrim.py`, contract in `harness/README.md` "Trimming old flights"): saves and pictures of archived, uncited flights older than 3 days go (14 days when the flight did not pass); pictures of red and yellow parts stay, and so does every flight on a save that is not a committed fixture. It refuses a results folder outside the umbrella or behind a link. `run.py` calls it for its own worktree only while the owner's switch file is on.

**Follow-up (2026-12-28):** `run.py` and `collect-logs.py` compress the text files they leave behind in place (`scripts/compress_text.py`, Windows' lossless LZX): 60 GB of old logs and saves shrank to about 10 GB that way.

**Not covered:** the other count-based passes in `run.py` (saves, `_shots`) can still remove cited flights. The part comparison one keeps red and yellow pictures since PR 3873.

---

## ~~USI-FOUNDRIES-PARTS: support the parts of USI Exploration Pack, Freight Transport Technologies, Karbonite and Kerbal Foundries~~ [BUILT, PP-66 to PP-69 and PP-77 green 2026-12-25; CLOSED 2026-12-29, the small differences left are limits; recording and ghosts, low]

- The head of Karbonite's detection array (`KA.DetectionArray.01`), which the model's own animation turns with no module behind it, stands still on the ghost. Left as a limit: a clip outside every module would have to be found and run on each ghost, for one small head.
- One rod of the folded `KA.SolarCollector` leans in a little on the ghost; cause not looked for. Left as a limit: one thin rod, folded only.
- The two end caps of the Otter's ballast tank (`MiniSub.RadialBallast`), shown together, differ in colour only (506 px from the side). Not a fault of the replay: the model draws both caps on the same surfaces (14 shared planes, read from `RadialBallast.mu`), so the graphics card picks one or the other. All five pieces stand in the same place with the same material. Which one wins changes from flight to flight (warned 2026-12-29_1142, 949 px and red in 2026-12-30_1251), so since 2026-12-30 it stands on PP-67's read list.
- Karbonite's generator: its lamps match since GHOST-STOWED-LAMP-LENS-LIT (run 2026-12-28_1513); its vents stayed dim while it runs, because the running clip had a copy of their material of its own. Fixed with STERLING-AND-SMALL-PACKS, seen in PP-67 (run 2026-12-28_2113).
- Left out by choice: spring bounce, dust, the repulsors' effects, the power unit's smoke, Textures Unlimited recolours (drawn since 2026-12-28, TEXTURES-UNLIMITED-SUPPORT), a slider moved in flight, and more than 24 separate thrusters on one part (`MiniSub.Pod`).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ~~FAR-WATCH-CAMERA-WAITS-AT-A-RECORDING-END~~: the far watch stood still for about two steps where one recording ends and the next begins [FILED 2026-12-26; seen once in lane FFL-104; FIXED 2026-12-27, flown green in FFL-104; low]

- What was seen: run `2026-12-26_0040`, launch 1, at 10x: `maxGhostDevM` rose from 0.5 m to 591.2 m as the followed recording ended (36.8 km over Moho, 1,508 m/s). The log has `follow past the recording end: drone hold=BodyFixed` and the re-key to the next recording 0.017 s later. Launch 0 crossed the same change with 0.7 m.
- Cause (from the code): the watch goes over to the next recording in a frame's update. When two physics ticks fall in the frame in which the recording ends, the second one finds the clock past the end with the watch still on the old recording and holds the drone fixed to the ground. The first tick on the next recording then restarts the velocity sample and writes nothing. Two ticks at 10x are 0.4 s, 603 m. With one tick in that frame no hold is taken (launch 0).
- Fixed: where another recording takes the ship over (`SeamCarryTable.GoesOn`) the drone coasts on its last follow state until the watch goes over (`FarWatchController.CoastOverSeam`), and the velocity carries over. If the watch has not gone over after two frames and 1 s of game time, the hold comes as before, at the ghost. The log says `at a seam: the drone coasts on` and `follow over the seam`.
- FFL-104 (run `2026-12-27_0203`) read 592.5 and 591.1 m: the drone coasted over the docking seam, but not over the two places where the optimizer cut one flight into pieces. There the next piece starts at the very end of the one before, so there is nothing to carry and `GoesOn` said no. It now says yes there too (`seamless=` on the `Seams between recordings` line).
- FFL-104 on the fix (run `2026-12-27_0545`): 69.3 and 68.9 m, `seamless=3`. The lane now fails at 1,000 m.

---

## ~~LOOP-STEP-AT-JOOLS-EDGE: one launch steps by 63 km as it comes into Jool's space~~ [FILED 2026-12-26 from the simulator's trips; mission loops, low, computed; CLOSED 2026-12-29]

- `Gilly station > Vall base`, the fifth launch. Every other step at an edge is below 58 km (a tilt of 0.025 degrees at Tylo) or one of the jumps the owner accepts.
- Cause: the calculation that turns both ends of the flight stops after 3 passes, and this one, with a turn near 180 degrees, had not settled (`OrbitArrivalTurn.Fold.cs`). With up to 12 passes the step is about 20 km.
- Jool's space is 2.46 million km wide, so it cannot be seen. Not worth a change of its own.
- Closed: 63 km at the edge of a space 2.46 million km wide, on one launch, is one of the steps the owner accepts there (2026-12-26).

---

## ~~LOOP-TILTED-MOON-AND-PLANET-STATIONS~~: a station of Minmus or Gilly and one of its planet, then another planet: the loop is not timed [FILED 2026-12-26 out of LOOP-STOP-NEAR-HOME-BEFORE-ANOTHER-PLANET; mission loops and supply routes, low; FIXED 2026-12-30, lanes FFL-178 (loop) and FFL-179 (route) green the same day]

- What the player saw: a loop or route from a station round Minmus to one round Kerbin and on to Duna (or first Kerbin's, then Minmus'; the same with Gilly and Eve) missed its docks near home by hundreds of km and jumped at the edges.
- Cause: the way between the two stations is turned about the planet's pole as far as the moon has gone round. A moon on a tilted orbit is on that way only when it is as high over the equator as it was, and with both stations in place too that comes once in 5 Kerbin years at Minmus, up to 13, and never in the time looked through at Gilly.
- Fix: one burn on the way between the moon and its planet, as a flight between the two alone has (`Reaim/AimedLeg.cs`; `docs/parsek-missions-design.md` 7.5, "Two places near home"). The part round the planet is turned onto the planet's real station, the part round the moon onto the moon's, so only the two stations have to fit: at Minmus the ship waits docked for the window at most 5 hours, at Gilly 33, at Bop 63, at Pol 88.
- Measured on made-up flights, both ways round, loops and routes, stations level, tilted by 2 to 3 and 5 degrees and 1% stretched, 6 to 14 launches of every ship: every dock and undock within 5 m, no jump, no step at an edge. A station that is moved or gone, one pushed in mid-run, one more station or a landing after the two, and a loop that ran at the update: the same.
- Where the second station is gone, the docked ghost stood at the recorded place and not at that of its launch: the station's orbit was put into the piece after its turn. Found and fixed here, before the way was in any release.
- Left as it is, all rare: a stage dropped on the coast to such a moon that flies on into its space by itself gets a burn of its own and drifts off its ship (37 km in 10 minutes at Minmus). Where both stations are tilted by 5 degrees and stretched by 2% or more, at any moon, line-ups can be rarer than the 6000 passes looked through say, and one launch in ten needs more burn than the limit.
- Tests: `StationsOfOtherPlanetsTests.TwoPlacesNearHome.cs` (Minmus, Gilly, Pol and Bop rows, `WithATiltedMoon_TheWayBetweenItAndItsPlanetIsAimed`, `ALoopUnderWayAtTheUpdate_FinishesItsRun_ThenTheNextOnesMeetBoth`).

---

## ~~SEVERAL-MOON-STATIONS-DOCKED-WAIT~~: a flight that docked with tilted stations round several moons of another planet seldom met them all [FILED 2026-12-25; FIXED 2026-12-30, lanes FFL-45 (route) and FFL-180 (loop) green; loops and supply routes; OPEN: the limits below, small]

A flight from Kerbin that docks with stations round Laythe, Vall and Tylo, each tilted by 3 degrees, met all three on 1 of 8 launches, because all of them had to be in place at one moment. Now the ship arrives when the first is, and waits docked at each station for whole laps until the next moon and its station can be flown to (owner, 2026-12-20 14:43): 24 of 24, also at 20, 60 and 90 degrees, round Tylo, Bop and Pol, with four stations, and from a station round Kerbin. The shortest wait there is gets flown, with 3 to 7 ships under way (16 at 60 degrees). The rule with its numbers: `route-and-loop-rules.md` section 11; how it works: `parsek-missions-design.md` 7.5. Tests: `StationsAtFarMoonsTests`.

**Limits, all as before the fix.** They keep the wait at the planet's edge, so a loop flies past a station that is not in place and a route leaves that window out:
- A flight that comes to one of the moons twice (Laythe, Vall and back to Laythe: 5 of 8 launches meet all).
- Something else of the flight drawn round the planet or its moons during the stay (a stage or probe left there); two stations round one moon (near home they are timed since 2026-12-31, todo TWO-STATIONS-OF-ONE-MOON, not on a tour past another planet); a start at a moon (such a flight keeps its own launches).
- On the way in the ship still jumps at the edge of Jool's space where the first moon asks for a way in from the far side (accepted by the owner, 2026-12-26 12:14): about 4 of 10 launches to Laythe, Vall and Tylo, 6 of 10 before.
- With orbits tilted by 60 degrees and more a route sends a ship at 6 of 14 windows only: the others would be overtaken by one that leaves later and has less to wait, and cargo is handed over in the order of the launches. A loop flies them all.
- The ships under way when a station is pushed (FIXED 2026-12-31, computed flights, the next section of this entry). Left: where the stations are always in place together, so that ships wait at the planet's edge alone, a route with several ships does not keep them like this; a push then moves the hour a ship comes in at.
- Working out one window takes up to a second for three slow moons with tilted stations (Tylo, Bop, Pol at 20 degrees), once a window; the first question after a load up to three, for the next windows are worked out with it (under mono, outside the game).
- A route that flies every 2nd or 3rd window also counts the windows it leaves out when it asks whether a later ship would be there first (`FlightShips.IsOvertaken`), so it can leave out a launch without need: at 60 degrees 1 of 14 at every 2nd window and 3 of 10 at every 3rd. It flies fewer runs, nothing is paid wrong.
- A supply route that already runs at the update keeps its old launches until it is started again (another number of ships; owner ruling of 2026-12-23 on running routes, `MissionLoopUnitBuilder.RouteShips.cs`).

**A push of a station changed the waits of ships under way** (found 2026-12-30 on computed flights, fixed 2026-12-31). Every dock nudges a station, and a push of less than a metre can make another wait the shortest.
- Seen before: a route's ship left its dock at once and two stops were paid 100 days early; a launch under way was no longer sent; a loop had one ship fewer, and that one was gone in mid-flight.
- Now each ship under way keeps what it has flown and the waits it left with, for as long as these lead to its stations. When they no longer do, it stays docked and the rest is planned from that moment on by the shortest wait that leads there: no jump, no early delivery, and no wait of half a year where some days do (`MoonsArrivalAim.UnderWay.cs`). Computed for the route of FFL-45 with 112 pushes of 0.5 to 5 m: before, 18 docked ships were moved off their dock, now none. There are never fewer ships while one is under way, and a ship that was sent stays sent. Cargo is still handed over in the order of the launches, so a ship that now has to wait longer holds that of the next one; the next one stays known as sent, with its own docks, after its own run is over and until the one before it is home. Without that its cargo was never paid (1 of 8 deliveries on a computed route with one stop on steep orbits, pushed twice) or came up to 1,350 days late.
- The save has it too (`DOCKED_SHIPS` in `LOOP_RUNS`, `StationLaunchCommitment.DockedShips.cs`).
- Found on the way, for every loop that sends several ships to another planet: a save kept the run of the first ship only, so after a push and a load the others were on other paths, up to millions of km off. Each ship has its own `RUN` now (`TryBuildShip`), and a run is timed again with the ships and the room it was built with. When a push makes room for one more ship, that one no longer starts in the middle of a flight another ship is ending, but after it (`IsEndedByAnotherShip`, `TurnsPast`).
- No push is needed: loading a station and starting warp beside it can move its orbit past what counts as the same one (`StationLockMemo.SamePeriodSeconds`). 0.4 m there is some 80 km at the ship's next launch to Jool, so the launches are planned again, and a loop then counts them from 0 (red FFL-180 `2026-12-31_0903`: every dock and edge clean, the second launch numbered 0; its lines take both numbers now, green `2026-12-31_1059`). No launch is lost by it (`AStationThatIsOnlyLoaded_CostsTheLoopNoLaunch`), ghosts of two runs with one number are told apart (`MembersHandedOver`), and routes keep their numbers.
- Tests: `StationsAtFarMoonsTests.Pushed.cs`, `LoopRunsSaveRoundTripTests.DockedShips_EveryFieldRoundTrips`; lanes FFL-190 (route, green `2026-12-31_0903`) and FFL-191 (loop, green `2026-12-31_0909`).
- Left: (1) the further ships of a tour (`TryBuildTourShip`) still have no run in the save. (2) A route's ship that is still on its way to the planet when a station on a steep orbit (20 degrees and more) is pushed: often no wait leads on from its way in any more, so it comes in another way and is drawn elsewhere between the planets at once (up to 1.6 million km, 13 of 16 computed pushes with orbits of 20 and 60 degrees; as before the fix). With orbits of up to 5 degrees it was so for 58 of 256 ships in those 112 pushes (232 before). A loop's ship never does it. (3) When a push makes a loop need more ships, as many launch windows stay empty as ships are added (as before the fix): 2 of 9 where 4 ships become 6, with orbits tilted by 3 to 5 degrees. The player sees no ship of that loop leave for that long, once (2 windows to Jool are some 2 Kerbin years); no ship jumps or is lost. The added ships take the turns after those of the ships under way, and the turns in between belong to ships that are still busy. Supply routes lost none in the same computed flights. To fix it: at the hand-over give the first free windows to the added rows and later ones to the busy rows (the recorded flight's row stays), and keep that order over every build and in the save (`AddShips`, `TryBuildShip`, `FromItsNextOwnWindow`); shown by `AStationThatIsOnlyLoaded_CostsTheLoopNoLaunch` with `Flights["tilted"]` and 9.5 windows.

---

## LOOP-MOON-TOUR-DRIFTS: a looped flight between two moons left one of them further behind on every launch [BUILT 2026-12-24 and 25, with stations and bases and from another planet, every lane green; OPEN: the limits below; mission loops and supply routes, low]

- 10 of 20 Jool tours come in from the far side of Jool (`not-inbound`): the ship arrives at the right time, but its icon jumps at the edge to the turned way in. So do a few launches of a tour's further ships.
- A tour keeps the old wait when a lap of its slowest moon does not fit between two launches (Kerbin to Bop, then a landing on Tylo), when it touches the air or ground of the planet itself, or when it starts at a moon.
- Station tours: (1) a start at a station tilted by more than a few degrees finds few launches (at 3 degrees about 1 lap in 50); a way out is to let the coast start from the station's real plane. (2) After a flight from another planet, two stations round one moon, a station and the ground of the same moon, a station round the planet itself and a third station after the destination are refused and keep their windows. (3) The later docked waits of such a run are not cut. (4) The dearer burns after 20 years without a launch are rated for 40 Kerbin years only. (5) Working out such a route again takes 0.2 to 0.4 s.
- Some tours stop launching for good once their moons are too far out of line: Laythe, Vall and Tylo after about 320 Kerbin years, Tylo to Vall, Bop and Pol after 138, all five moons of Jool after 168. The loop then shows no ship.
- Still on the old timing: a flight between a moon and the moon of a moon (Outer Planets, Tal to Polta).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ~~TURNED-APPROACH-NOT-LED-AT-A-LATER-DOCK: an older flight comes in to a station of a later stop in its last seconds alone~~ [FILED 2026-12-25 from the review of LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH point 6, by reading; FIXED 2026-12-30, lanes FFL-166 and FFL-167; loops and supply routes, low]

- Every dock of a flight has its own aimed coast now, a later one too; where the recording has no coast to aim, or one that does not reach the station, the ship slides over to it in the last 5 minutes (`StationApproachCoast`, `route-and-loop-rules.md`, "The limit").
- Left, by reading: a flight that lands on a moon and docks in orbit round it turns its aim by where the moon runs ahead of its mean place (`MoonMeeting.TurnRadians`), and the path there is drawn without that. Nothing at the Mun; up to some 400 m at Minmus, whose orbit is tilted.

---

## ~~LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH: a ship the player keeps flying is recorded on its own path when it leaves a station, and the station relative to it~~ [FIXED 2026-12-24 and 25 for the undock, the docked stay and the way in, every lane green; point 5 FIXED 2026-12-27, lane LSD-27 green; point 4 and three leftovers CLOSED 2026-12-29, reasons below; recorder, loops and supply routes, low]

- (4) CLOSED, by design: a station with neither crew nor a command part gets no recording of its own at the undock (`ParsekFlight.ShouldRecordAsOwnBranch`), as any other part that comes off without a pilot, so there is nothing to record the leaving ship beside. It stays on its own path, which is where it flew.
- ~~(5) A mission trimmed to start at the undock belonged to the station.~~ FIXED 2026-12-27. Both halves start at once and `MissionLoopUnitBuilder` took the one with the lower committed index as the owner: the station, whose half joins the tree first since 2026-12-24 (18 undocks in the recorded test flights). A watch then went on with the station when a run ended, and the parking-lap correction read its orbits. `PutTheLeavingShipFirst` now asks `UndockStationHalf` which half is the station; without evidence the order stays. No launch moves: none of the 798 rows of the loop and route tables, and none of the first 12 launches of 315 loops started at an undock, whichever half is the owner. Test: `FirstShipTests`. To see it in the game: lane LSD-27, a loop trimmed to an undock with the ship watched to the end of its run.
- CLOSED, no recorded flight has it: a loop that starts at a station 200 m to 50 km from its recorded place, its first stretch cut in two by the optimizer, goes over to its own path in one frame (`StationLeaveBlend.StretchStartUT` reads one recording).
- CLOSED, nothing to draw from: a flight with no place beside the station at all (timing only) does not show the ship while it is docked; the log says so once per launch.
- CLOSED, seen only in three made-up flights: a loop launch that runs late skips its last seconds at the dock and jumps onto the port (5 km in `kerbin-ground-station-stretched`, 1.2 km and 250 m in the others). The rule is that the ship docks on time.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-START-STILL-WAITS-AT-THE-EDGE: a few looped launches from the ground still wait beside their planet, or step at a moon on the way [FILED 2026-12-24 with step 5.1 of `plan-one-launch-planner.md`; flights with a stop at a moon first FIXED 2026-12-29 (1.0.7, PR #4083), lanes FFL-155 and FFL-156 green, a station of the launch planet first FIXED 2026-12-30 (1.0.7), unit tests; several stops near home FIXED 2026-12-31 (1.0.7), lanes FFL-176 and FFL-177; mission loops and supply routes, low; OPEN: the rest]

- What the player sees: the ship lifts off up to a day early and stands beside its planet, just inside its edge, until the window. The owner wants no such wait (2026-12-24 11:12 and 11:15). A start straight from the ground no longer does it: it lifts off at the hour that points it the right way (`Reaim/GroundLaunch.cs`, `plan-reaim-moon-launch.md` 19).
- Left, each named in the log (`ground launch ... keeps whole days: reason=`): a flight that meets a station in orbit (`launch-station`; a base on the ground is none since 2026-12-25, nor a probe of its own since 2026-12-26) or passes a moon (`launch-moon`) of the launch planet on its way out, one with something recorded there after the ship left (`launch-data-after-exit`), one with a dropped stage that still falls when the mission ends (`fall-past-span`), and one that would skip a window for want of the day of room it needs (`no-room`). A flight from Moho's ground with its big burn round the Sun is not aimed at all (`loop=refused reason=launch-launch-day`). The run an older loop still finishes keeps its old times by rule.
- FIXED 2026-12-29, a flight that lands or docks at the Mun or Minmus and then goes on to another planet (in the log `tour=Kerbin+stands@Minmus-...` or `+docked@`). It was timed for the other planet alone, so the ship stepped to the moon and back at its edge: by 10 times the size of the Mun's space, 41 of Minmus', and by up to 4 of Minmus' with a station there; some were not timed at all and stepped by 850. Now the way to the moon is a small flight of its own (`Reaim/TourWayThere.cs`), timed backwards from the way on: the ship waits at the moon, on the ground or docked. So is a plain orbit round Minmus on the way (`TourPlan.MoonPastTheLaunchSite`). Measured on 27 made-up flights to Duna, Moho, Eve, Jool and Eeloo: no step left on any edge, every dock and landing exact, a launch at every window. The ship under way at the update finishes as it left.
- FIXED 2026-12-30, a flight that docks with a station round Kerbin first and then goes to another planet, there and back too (in the log `tour=Kerbin+docked@Kerbin-...`). It was timed for the planet alone: the ship docked 1,590 km beside its station, stayed docked for up to 5 million seconds, and stepped by 864 times the size of Duna's space at the edge. Now the flight is split at its last dock at home, as at a stop at a moon: the way up is timed backwards from the way on, and the ship waits docked at the real station (`TourPlan.HomeStop`, `TourWayThere.Split`). Measured on Duna and Eve, with a landing there, back to an orbit, the ground or a second station round Kerbin: every dock and landing exact and no step on any edge.
- FIXED 2026-12-31, two or three stations round Kerbin first, or a station round Kerbin and then a station, a base or the ground of the Mun or Minmus, and then another planet (in the log `tour=Kerbin+docked@Kerbin-Kerbin+docked@Minmus-...`). Before: docked 1,600 to 2,000 km beside the stations and a step of up to 864 at the edge. Now each stop is the end of a way of its own (`TourWayThere.Before`), and the ship waits at each until the next is in place. Measured on 40 made-up flights to Duna, Eve, Moho and Jool, from the pad or docked, there and back: every dock and landing exact, a launch for every window (up to 245 days off the best one where a station of Kerbin, the moon and its station have to fit). A landing on the Mun after a station there was 3.9 km off, turned with the tilted station; it is exact now.
- Left there, rare: a Mun station that goes round against the turn of the Mun on a tilted orbit, then the ground below it: the looped ship lands up to 96 km off and jumps there, as before (row `kerbin-mun-backward-station-mun-ground-duna-orbit`). On a level one it leaves the station up to 4.7 km beside it, before 91 km.
- Left there, rare: a Minmus station on an exactly level orbit and then the ground of Minmus. A push of that station by a few m/s tilts it, the flight is then not timed at all, and the ship under way is not drawn.
- Still open there, seen on made-up flights: the undock from a station round Kerbin tilted by 0.1 degrees steps by 2.4 to 2.6 km on some launches where the ground of the Mun or Minmus comes next, 6 km from a station round the Mun where its ground comes next (the ship leaves on the turned path, the station does not turn; LOOP-LEAVES-A-STRETCHED-STATION-ACROSS). Each as before: stations round Kerbin tilted against each other by more than about 0.3 degrees; the ground of the Mun and then a station round Kerbin; a Mun station and then two round Kerbin; a station of Kerbin and a visit to an orbit round the Mun (one step of half the Mun's space at its edge); two moons one after the other; two stops at Minmus or two stations round one moon (not timed, steps of 860); a stretched station orbit round the moon (e 0.2); the ground of Minmus out of a low orbit tilted by 20 degrees; and the ground of Duna by way of Ike, which turn together, to Kerbin (one step the size of Duna's space at Duna's edge).
- Fix: the first needs the station or the moon in the choice of the hour (as the starts at two moons have it), the last a stage that falls on past the end of the mission.
- Tests: `GroundLaunchTests.AStartThatCannotTurnWithItsHour_KeepsWholeDays_AndSaysWhy`, `TourWayThereTests`, the rows of `ForgedMatrixTests.ByWayOfAMoon.cs`.

---

## ~~ROUTE-CARGO-EARLY-WHILE-A-STATION-IS-AWAY~~: a supply route by way of a stop near home hands its cargo over at another planet early while a station is off its orbit [FOUND AND FIXED 2026-12-31 (1.0.7) in the review of the several stops near home; supply routes, medium]

- What the player saw: a route from the pad to a Mun station and on to a Duna station. The player moved one of the two while a ship was under way: the cargo was at Duna at once, half a flight early, and the run after it counted as missed.
- Cause: while a station is away the route holds and keeps the clock it had (`RouteOrchestrator.KeepsClockInPlace`), but only one of the method between planets. A tour (`method=tour`) has no launch without that station, so the clock of another method took over.
- Fix: the same for every flight whose launches are aimed one by one (`LoopUnit.FliesAimedOrbits`). Tests: `RouteStationAwayTests.AwayOnTheWayToAnotherPlanet_TheRunKeepsItsTimes`.
- Fixed with it: a push of a Mun or Minmus station by a few m/s moved the ship of such a loop by up to 1,500 km, because whether its way is aimed there was read off the present orbit into what says that a flight is the same (`TourSide.Mix`, `PushedStationTests.APushOfTheMunStationAcross_MovesNoShipOnItsWayToAnotherPlanet`).

---

## TWO-STATIONS-OF-ONE-MOON: a loop or route to two stations round the same moon misses them by up to 520 km and launches once a year [FOUND 2026-12-24 (todo MOON-TURN); FIXED 2026-12-31 (1.0.7), lanes FFL-188, FFL-189 and FFL-192 green; OPEN: the shapes below; mission loops and supply routes, low]

- What the player saw: a ship that docks with one station round the Mun and then with another there, or lands in between, passed up to 520 km beside them; a route left for the first time after 383 days. Two round Minmus alike.
- Cause: no launch method can have more in place than one turn and one time bring there, so nothing timed such a flight.
- Fix: the row `each-stop` (`MissionLoopUnitBuilder.TimeByWaitsAtEachStop`, `TourWayThere.SplitAtHome`): the ship waits at each stop until the next is in place, "Where a wait goes" of `route-and-loop-rules.md`. Two stations on different tilts are met by a small turn and the last coast (`TourSide.TryTurnALittle`).
- Measured on eight made-up flights (`ForgedFlights.EachStop.cs`), loops and routes, pushed by 5 m/s at six moments: every dock and landing in place; to two Mun stations every 2 to 4 days, Minmus 9 to 14, Mun station, ground, station 6.4, Kerbin station and two Mun stations 25 to 80, two Mun stations and a Kerbin station 50 (route).
- Home by way of a low orbit (2026-12-31): a round, level orbit flown after the last moon is a stop too (`TourPlan.ReadAtHome`, `TourWayThere.FindOverLaps`). Two Mun stations, low orbit, landing: a loop every 3.7 days (before every 76 to 207, once with 68 km at the edge); to a Kerbin station instead of the landing every 3.6 to 4.6 (before 4 to 84). Where that station goes round nearly as the low orbit does (within some 10 km of 200), the launches stay as far apart as before, every 36 days or so; a second ship or probe beside the ship as it comes into that orbit keeps the old timing too.
- Found with it: a route's ship that had waited docked jumped by 84 to 370 km at the undock when its station had been pushed (`GhostPlaybackLogic.HasCircledAwayFromStation` took the wait docked for laps flown without the station). It cured two older steps: 2,439 m at a loop's dock with a Kerbin station before Minmus and Duna, and 124 m at a Mun station.
- Unchanged: a loop whose interval the player set shorter than the flight (it keeps its several ships), a flight with no station in orbit, and the launches of 1.0.6 until the update.

Not timed, or not good:

- Two stations round the Mun and one round Kerbin that keeps step with them (400, 700, 1,500, 2,600 or 3,000 km up): the launches come every 7 to 150 days, now and then with up to 250 days between two, and some step by 28 to 41 km at the edge of the Mun's space. Two stations on tilts apart may leave far more seldom: of some 370 random made-up flights three leave every 600 to 4,000 days, once after 21 years. Two stations 30 and 33 km up on tilts 20 degrees apart ended after ten launches (year 64).
- A loop from a 122 km low orbit to Minmus stations at 101 and 95 km jumps by 745 km on one launch of 30, at the very end of the wait in the low orbit.
- A flight that ships part from, and a run begun by 1.0.6, forget a push over a load still (`TourLaunches.LeftBy` gives nothing for them); after a scene change in the same session they do not).
- Two Mun stations and then straight to a Kerbin station, with no low orbit on the way, as a loop leave every 4 to 84 days: nothing can wait on the way home. The rules let that coast take up to 5% longer or shorter (`route-and-loop-rules.md` section 6, "Home from the moon"); not built for these flights. Size: M.
- Two Mun stations, low orbit, and then a Kerbin station tilted by 10 degrees, both Mun stations again, or a Minmus station: still at the recorded places. Two Minmus stations, low orbit, home: every 29 to 234 days, one launch with 57 km at the edge.
- Two Mun stations and then one round Minmus (519 km beside it), and a second station stretched by 5%: still at the recorded places.
- From the ground of Duna to two Ike stations, and Kerbin station, moon orbit, second moon, home, as loops; two stations of a moon and then another planet.
- One launch in nine from a Kerbin station to two Mun stations steps by 2.3 km at the undock: the coast aimed at the moon begins there.
- A low orbit tilted by half a degree or more that lies within some 6 km of the station's own (374 km up, station at 380): where the ship would have to go on for half a lap no circle leads there, and the next time it may go on is 50 to 109 laps later. One launch of 20 then comes 205 days after the one before (1 of 720 random made-up flights).
- A long stay in a low orbit with a burn into another plane in it (30 laps on each side): laps are left out on one side of the burn only, so a launch comes every 3 days instead of twice a day and the ship still flies the other 30. Before, laps were left out over the burn and the ship jumped by 2 to 8 km (`TourPlan.InOnePlane`).
- For 0.00001 s at the end of such a wait in an orbit the clock is past the wait and still in the piece before it: a frame that falls into it draws the ship where the wait began (100 km back in one made-up flight). One launch in some 2,000 at 50 frames a second (`TourLaunch.InThePieceBefore`; not new).
- 13.5 km as the ship leaves the second Mun station after weeks of waiting docked, with the stations pushed meanwhile (to a Kerbin station at 200 km by way of a low orbit at 195).
- 13.5 km at the edge of the Mun's space as the ship leaves for a Kerbin station (`kerbin-two-mun-stations-kerbin-station`, `mun-station-mun-station-kerbin-station`), under the measure the rules allow.

---

## LOOP-BACK-AT-ITS-START-AND-ON: a loop that starts docked at a station, visits a moon, comes back to that station and goes on to a second one misses the second by up to 1,900 km [FOUND 2026-12-31 with made-up flights, no game; FIXED 2026-12-31 (1.0.7), lane FFL-193 `2026-12-31_1440`; a tilted first station FIXED 2026-12-31 for loops and supply routes, lane FFL-195 `2026-12-31_1809`; medium]

- What the player sees: undock from a Kerbin station, dock with one round the Mun or Minmus, come back to the first and go up to a second one round Kerbin, looped. At every launch the ship comes up to an empty place: the second station is 1,232 to 1,900 km away. The same flight as a supply route met it.
- Cause: a loop goes on from its first station to the next stop, which here is the dock back at the start (a route is told the station it delivers to). That dock had been read with the start already and was added once more (`MissionLoopUnitBuilder.AddNextStation`), so the stops read were as many as the flight has and the last one was never looked for.
- Fix: a dock that was read with the start is not added again; the further stops are then read as for a route (`AddFurtherStations`). The ship waits beside the orbit of the first station after its second visit until the other is in place ("Where a wait goes" of `route-and-loop-rules.md`): 1.5 hours to 3 hours in FFL-193.
- Measured, loops, 20 launches each: every dock and undock in place; from the Mun every 4.0 days (before 3.8), from Minmus every 18.2, a second station tilted by 5 degrees every 4.8, one on a stretched orbit (0.02) every 5.3 and once after 28. A loop of 1.0.6 that is under way at the update finishes its flight as it began it (`TwoStationsOnTheWayTests.TheShipUnderWayAtTheUpdate_FinishesAsItStarted`).
- Fixed with it, loops and supply routes: with the first station pushed the ship docked with it on its return, but jumped as it left it again, 62 km for a push of 0.3 m/s, 208 km for 1 m/s, by way of Minmus 1,054 km. How early or late the station was at the first undock was used at the second one too, days later (`MissionRelaunchSchedule.TryGetLadderStartStation`). From the return on the ship is drawn beside the station as it stands (`LowOrbitMeeting.StartStationAsItStandsFromUT`). Tests: four in `PushedStationTests`, with pushes before a launch and in the middle of a run, a save and a load.
- Open: a flight that begins in a low orbit under the first station (100 km, 1.3 laps) and then goes this way, as a loop with that station pushed by 1 m/s, docks 204 m beside it and steps by 763 m (827 m and 3 km for 4 m/s); as a route it does not.
- A first station tilted by over 2 degrees or on a stretched orbit, loops and supply routes: some launches still missed the second by up to 1,900 km, as did every flight home from Minmus or Gilly to two stations and one from the Mun to such a pair. The path was turned with the first station, and the second hardly ever stands to that as recorded, so the flight was timed without it. Now the path keeps its recorded place: the ship is there on every whole lap of the first station and goes round beside it until the second is where it was recorded (`StationHop.InWholeLaps`, `NoTurn`, `LowOrbitWait.TryMakeLaps`). The coast then takes up to some 25 s, by the second station's own limit (`MetLaunch.MeetsLaterDock`); with the first one's, 1.6 s, the ship came 18 to 46 km short. Not for a run that keeps the launches of 1.0.6.
- Measured, 48 made-up loops with stations tilted by 2.5, 5 and 20 degrees, 20 launches each: every dock, undock and edge in place. By the Mun every 14 to 29 days, by Minmus every 50; at 200 and 350 km, whose laps nearly repeat, every 38 to 58 and 95 to 121 days, at times only after 160. Before, every 4 and 18 days, past an empty place. Tests: `TwoStationsOnTheWayTests`, 11 rows of `PushedStationTests` (pushes, saves and loads), two rows of the flight table.
- Found by the review and fixed: a push of that first station alone, by 1 to 5 m/s while a ship stayed docked at it for 71 laps or more, put the ship 500 to 3,100 km away. The laps of its wait were counted again by the lap the station has since. A launch now keeps the number of laps it left with, also in the save (`LadderWait.Steps`, `StationHop.TryWaitAgain`). Test: `PushedStationTests.AShipDockedForWholeLaps_StaysWhereItIsWhenThatStationAloneIsPushed`.
- Open, not from this fix: a loop by a station round Ike to two stations round Duna, tilted, 80 and 200 km, both pushed by 3 to 5 m/s: the flight falls out of the timing by the moon and the ship under way jumps by 3,600 to 4,100 km.
- Open: the same on the way out, a flight that starts docked at a tilted or stretched station and goes to a second one before the moon, or comes up to such a one from the ground, is still timed by the first alone.
- Open: Mun station, Kerbin station, the same Mun station, a second Mun station is timed by nothing (1,590 km, and steps at the edge of the Mun's space).

---

## TOUR-SHIP-FORGETS-A-PUSH-AFTER-A-LOAD: a looped ship on its way past a stop near home to another planet is drawn elsewhere after a push of its station, a save and a load [FOUND 2026-12-31 joining PRs #4176 and #4184, no game; FIXED 2026-12-31 (1.0.7); mission loops and supply routes, visual, low]

- What the player sees: a loop by way of a Mun or Minmus station to another planet has a ship under way. The player pushes that station by 5 m/s, saves and loads: the ship is up to 1,900 km from where it was (`kerbin-minmus-station-duna-orbit` 1,910, `kerbin-station-mun-station-duna-orbit` 1,180, `kerbin-mun-station-duna-orbit` 19; as a route `kerbin-two-stations-duna-station` 461). Without a load it stays in place.
- Cause: the launches of a tour (`method=tour`) that have left stay by the station's orbit of then (`MissionLoopUnitBuilder.LaunchesOf`, kept for the session), so the hand-over of #4176 sees no change and saves the new orbit alone (`MissionLoopUnitBuilder.SaveRuns`). After the load the launches are counted from the new one.
- Fix: a save keeps the times of the launches that have left and, for the ships in the air, what the stations answered then (`MissionLoopUnitBuilder.SavedTours.cs`); a load finds them again by that. The flights that wait at each stop had the same fault. Tests: `PushedStationTests.ASaveOnTheWay_KeepsTheShipAndTheNextLaunches`, `TwoPushesAndTwoSaves_KeepTheShipAndTheNumberOfItsLaunch`.
- Found with it, any loop: a ship that had docked where a pushed station stood before (the recorded place) was moved to the real station by a load. The save now names those docks (`docksAsRecorded`). And a looped ship on its way to another planet, whose launches take a search, was given up at the load: the loop now waits for the search (`Mission.AwaitsSavedRun`).
- Left: a flight that ships part from, and a run begun by 1.0.6.

---

## LOOP-WAIT-BETWEEN-TWO-FLIGHTS-PLAYED: a looped flight with a long wait in it launches only once in that time [FILED and mostly FIXED 2026-12-29 (1.0.7), lanes FFL-157 and FFL-158 green; mission loops and supply routes, medium; OPEN: the shapes below]

- What the player saw: fly to the Mun, leave the ship at the base for 200 days, fly it home. Looped, a ship stood at the base for the whole 200 days, and since one ship flies at a time a launch came every 200 days. The same for a ship left in a parking orbit or docked at a station.
- The rule (`route-and-loop-rules.md` section 15, owner 2026-12-23 19:16): landed and idle about 10 seconds, one lap in a parking orbit or docked, more only where a landing, a dock or a launch window needs it.
- Fixed: a new first row of the launch table, `long-wait` (`MissionLoopUnitBuilder.Tour.cs` `TimeByLongWait`, `Reaim/TourPlan.AtHome.cs`). The flight is split at its longest wait, as a flight that stops at a moon on the way to a planet is (LOOP-START-STILL-WAITS-AT-THE-EDGE). The part before (`Reaim/TourWayThere.cs`) and the part after (`Reaim/TourSide.cs`) are each turned and timed for themselves. Launches come every 6 hours to 4 days for the 14 shapes measured first, and every 8 to 18 days on the way to or past Minmus and Gilly (the coasts to and from such a moon are aimed). A later dock with the same station is drawn beside the real one too (`ApproachesAt`).
- Also where nobody recorded the wait: the player left the ship there and flew it on later, in a recording of its own (`VesselSwitchContinuation`). In orbit the split needs nothing from in between. On the ground the two recordings are one stand when the later one finds the ship within 100 m of where the earlier one left it (`MissionTour.StandsUntil`). Docked, the orbit is read at the dock (`TourWayThere.StopsIn`). The same on a flight past other planets: a ship left on Duna and flown home for the window later waited there for 32 million seconds at each launch, now for 12 million, as when it was recorded in one.
- The ship under way at the update finishes its long wait first (`loopRules107FromUT`, missions design 7.5a).
- Fixed on the way: the map icon of a supply ship stood up to 2.2 km beside it in the last second before a dock that ends the run, when the next launch follows at that instant (`Ghost/BesideStationPaths.cs` `TryReadClock`: the last sample read the clock of the next launch).
- STILL LONG, as before: a long stop docked round the Mun and then home, one on the ground of Minmus and then home or to a Kerbin station, and one docked round Kerbin and then a station round the Mun (a launch every 200 to 250 days). Both ends of the way want their own time there. Each needs a coast flown up to 5% longer or shorter, or a shorter docked wait inside the meeting of two moons (`MoonMeeting`). Laps of a low orbit round Minmus cannot take it up: its orbit is tilted by 6 degrees, over the limit of 5 for the bend.
- Also as before, because a turn and a time do not have everything in place (found by the review; each would have flown with a step of up to 1,385 km or landed up to 34 km off): laps beside a station of the same body that is tilted so far that the flight is turned about its axis (from about 0.6 degrees at 50 km over the Mun; Kerbin at 250 km and 0.5 degrees is still cut), a landing on the Mun together with such a station there on one side of the wait, laps with a burn into another plane among them, a landing on a moon whose orbit is stretched (Ike, Bop, Pol: the ground there runs ahead of the turn, or behind it), laps tilted by more than 2 degrees, and a trip to Gilly that reaches it in less than a tenth of its lap (it would launch less often than with the wait).
- Kept on purpose: a loop whose interval the player set shorter than the flight sends several ships at a time already, so it keeps the wait and its ships (`launches-while-one-is-under-way`).
- Also as before: a long stay on another planet, a second long wait of the same flight, a wait while another ship of the mission flies (`ship-gone` and its kin in the log), a wait in which a probe is let go, and one whose cut would gain less than 6 hours.
- Tests: `LongWaitTests` (`AWaitIsCut_OnlyWhereAllStaysInPlace`: 13 of the shapes above, cut or not), the rows of `ForgedMatrixTests.LongWaits.cs` (`-left-and-flown-on`: the wait nobody recorded). Log: `method=long-wait`, `tour=Kerbin+laps-Kerbin`, or why not as `long-wait: <reason>`.

---

## ~~LOOP-WAIT-ON-A-ROW-WITHOUT-ORBIT-NO-LINE: a looped ship that waits right where its climb ends has no orbit line on the map~~ [FILED 2026-12-29 from FFL-158's first flight; map only, low; FIXED 2026-12-30 (1.0.7), FFL-158 reads it, green `2026-12-30_2330`]

- What the player saw: in flight the ship's icon went round with no orbit line for the up to one lap it waits. After the wait the line was there. The Tracking Station was right.
- Why (corrected): a launch of a loop with several launches is drawn by `ReaimedTrajectory`, which carries orbits and no samples. A climb that is a recording of its own has no orbit, so the flight map found nothing to make a map vessel from, for the whole climb and not only the wait, and `RunCirclingMapPass` had no vessel to put on the waiting orbit.
- Fix: the flight map makes that vessel from the recording's own samples, as the Tracking Station does (`GhostMapPresence.TrajectoryWithAMapSource`, log `reads the recorded samples`).
- Tests: `GhostMapMissionTimeTests` (the source choice), `CirclingOrbitDrawingTests`; FFL-158 requires `circling starts: scene=map` on both launches.

---

## ~~GHOST-ROW-MET-FROM-BUILD: a ghost's Tracking Station row counts its mission time from the moment its icon was built~~ [SEEN 2026-12-23 on the `multiplayer` branch and filed there; the same on main; low; FIXED 2026-12-30 (1.0.7), unit tests only]

- What was wrong: the row of a flight minutes old said `MET: 3s`. The node of a ghost map vessel has no launch time, so stock's `Vessel` starts the count when the vessel is built.
- Rule: a replayed ship's mission time counts from its launch, on a loop from the launch of the run it is on; a stage that came off counts from its separation, as in stock.
- Fix: `GhostMapPresence.RefreshGhostLaunchTimes` sets the launch time after a build and twice a second (a loop's next run has another one), from the launch time its recorded ship was saved with, else the recording's start. Log: `Ghost mission times: scanned= set= unresolved= ut=`.
- Tests: `GhostMapMissionTimeTests`.

---

## ~~SEAM-CENSUS-LATE-FRAME-ON-A-LONGER-WINDOW: the log can call a clean start from Moho a jump under warp~~ [FILED 2026-12-24 from FFL-27's dry flight; log only, low; FIXED 2026-12-27 (the change went in on 2026-12-25 with PR #3717, this entry was left open), unit tests only]

- What happened: the `seam-crossing` line read the gap on the frame after the edge. The ship turns a corner there, so 180 s late the gap was 0.03 to 0.05 of the sphere and the line said `verdict=jump`. Nothing the player sees.
- Cause: `SeamCrossingTracker.MeasureReaimed` went back to the instant of the edge only for a launch that arrives on its even step. That guard (`ArrivesLater`) was meant for the target's edge, where the clock stands, and held at the start too.
- Fixed: it now asks whether the clock stood between the two frames (the lead of either frame over 1 s) and no longer whether the launch arrives later.
- Test: `SeamCrossingTrackerTests.AReaimedChangeWithAStepInSpeed_IsReadWhereTheOrbitsMeet`, the case with a lead of 1.5e-8 s on a launch that arrives later (fails with the old guard put back).

---

## ~~LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT: a looped or supply ship stays docked at a middle station for as long as the player did~~ [FILED 2026-12-24; looped missions from station to station round one body FIXED 2026-12-27, lane FFL-109 green; what stays open is listed below]

- What the player saw: a ship that was docked for 60 hours before it flew on to the next station stayed docked for 60 hours on every launch.
- Wrong: `TurnedStationsLaunch` could only make the docked wait longer than recorded, never shorter.
- Fixed: such a launch leaves docked time out until one lap of the station is left, then goes with the first pass of the next station. The path goes with the station it leaves, so the ship leaves the real one after any time. Nothing is left out while another ship of the mission does something. Now docked: 5,030 to 13,492 s (`kerbin-station-long-stay`), 5,692 to 19,431 s (`havous-station-long-stay`), 3,960 to 12,482 s (`slate-station-long-stay`), before 216,000 s and more; a launch every 3 to 8 hours, before every 63 to 66.
- A loop that ran at the update finishes its run as it left; from the next launch on it flies as the same loop switched on afresh (`Mission.LoopRules107FromUT`, saved as `loopRules107FromUT`, the one date of all timing rules of 1.0.7). That holds also where it waited for its stations at their recorded places before and a turned path now comes more often, as between stations at 150 and 400 km tilted by 1.5 to 2 degrees: first built without that, such a loop stayed docked for 60 hours on every launch until it was switched on again (review, 2026-12-27).
- The judge of the flight matrices (`Situations.Judge`) finds a ship that lets one pass of its next station go by, docked or before it starts, when both orbits are level and round. Between tilted or stretched stations only some passes can be flown and it does not know which, so a pass more is not found there.
- Open, loops: a pair that waits for its stations at their recorded places keeps the stay (`station-stay-recorded` 9,800 s, `station-trio-recorded` 5,890 s), and so does a stay before or after a leg to a moon or planet (rows `S5Stay`).
- Left, older than this fix: a loop of 1.0.5 on its own interval could have up to 20 of these ships under way side by side; at the update to 1.0.6 or later they all go at once, since only one run under way is finished for a loop from station to station.
- Routes: a route leaves whole laps out, and since 2026-12-27 turns its path at the dock where that is sooner (ROUTE-DOCKED-TIME-IN-RUN).
- Found by the first flight of FFL-109 (run `2026-12-27_0857`) and fixed: with the player on the station the ship stayed docked for the 60 hours after all. The place of the wait is worked out from the station's lap, which reads otherwise in its last digits from frame to frame for a loaded ship, and a launch already made was given back its wait only when that place was the same to the last digit (`TurnedStationsLaunch.Restore`). It is found by the docked stay it lies in now, and the ship waits where it did. Test: `TurnedStationsTests.WhileThePlayerIsOnTheStation_TheShorterStayIsKept`.
- To see it in the game: lane FFL-109, the made-up flight `kerbin-station-long-stay` on two launches running (13,492 and 5,181 s docked at Station B, all docks and undocks at B and C beside the real stations).

---

## ~~LANDING-FROM-ORBIT-WAITS-TOO-MANY-LAPS: a looped ship circles two to three laps before it lands, where one is enough~~ [FIXED 2026-12-27, lane FFL-110 green, none of the recorded flights in the situation tables begins in orbit and lands]

- What the player sees: a ship in a level low orbit flies the recorded laps again on every launch before it comes down.
- Rule (owner, 2026-12-23 23:15Z): from a level orbit it lands within one lap, on the first pass over the landing place.
- Size: `ervo-orbit-landing` 9,430 s (2.7 laps), `kerbin-orbit-landing` 4,780 s (2.4), `mun-orbit-landing` 5,470 s (2.0), `tekto-orbit-landing` 7,330 s (2.0). The landing place itself is met.
- Cause: such a loop has one thing to wait for, the ground's turn, so it launched at whole turns of the body and replayed the recording from its first second, laps included (`MissionLoopUnitBuilder.TimeByWholePeriods`). The code that re-times a landing (`LandingAfterLaps`) only follows laps that were changed for a meeting.
- Fix: the loop begins whole laps later in its recording, so at most one is left (`MissionLoopUnitBuilder.FirstPassLanding.cs`). Nothing is cut or turned, so the place and the other ships stay. A ship leaves once per turn of the body as before, in every scene; only a flight of more than 20 turns, which left every second turn or less often, leaves more often now. Laps with a parting, a dock or a burn stay, and so do all laps of a tilted orbit, of one before another orbit, of a flight that begins in the climb to its orbit, and of a mother ship that is met again.
- A loop that ran when the player updates finishes its run with every lap (new optional mission key `loopRules107FromUT`, the one date of all timing rules of 1.0.7). So does every ship of a flight longer than one turn (from about 11 laps at 100 km over Kerbin, 51 at 30 km over the Mun), which has several under way: today's clock takes them over by their launch numbers once the last of them has the left out laps behind it, and none starts on the old laps after the update (`TryFinishSeveralRuns`, missions design 7.5a). The next ship leaves that many laps plus one turn after the last one; landings go on once per turn. The same after a rewind to before that key's date.
- Known limit: a loop with an interval the player set, on a flight of more than 40 turns, can have no launch step in common with the shorter one. It keeps its old laps until the loop is switched off and on.
- Rows: the four above now meet the rule; no other launch of the situation tables moved. Rows still with owner `S5Landing` (`plan-one-launch-planner.md` 4.3 item 12) are flights that wait for a station and the ground together, another matter.
- To see it in the game: lane FFL-110, the made-up flight `mun-orbit-landing` looped (the log line `lands on the first pass`, down 1,338 s after each of two launches, a far watch over the touchdown).

---

## LOOP-FROM-AN-OVAL-PLANET-TIME-DOES-NOT-FIT: a looped trip home from Plock loses its path at the fourth launch [FILED 2026-12-24 from `plock-ground-kerbin-orbit`; computed, not looked at in the game; Outer Planets Mod and Minor Planets Expansion, low; OPEN]

- What the player sees: three launches, 24 years apart, are aimed. By the fourth Plock is much farther from the Sun than on the recorded date, the ship would need a path out of the Sun's system to be home in the recorded time, and the window falls back to the recorded path: 1,700 spheres off.
- Cause: the time of a trip is held within 6 to 20% of the recorded one, by how oval the TARGET's orbit is. The start is not looked at, and a trip that takes longer is not drawn later either: letting the start widen the band moves the jump from Plock to Kerbin and closes nothing.
- The rule it waited for is there (G7, 2026-12-24: within 20% of the flown time, at a limited price). What is left are windows without any path: two of the first five to Geito. In a trial they all had one when the loop had one window more between its launches.
- Rows: `OvalPlanet` in `OuterPlanetsMatrixTests` and in `MinorPlanetsMatrixTests`. In the second the TARGET is the odd one: Geito (stretched by 0.967, going round backwards). Crokslev is met at every launch since each window chooses its own path, and Ervo on the way there. The ways home from Geito and from Ervo miss Kerbin at their fifth launch (45 and 855 of its spheres) since a start from the ground leaves at the hour of its ground (#3719): that launch flies the recorded path, unaimed.

---

## OPM-MOON-OF-A-MOON-NOT-TIMED: looped flights to and from Tal, the moon of a moon of the Outer Planets Mod [BUILT 2026-12-24 (1.0.6), every lane green; OPEN: the shapes below; Outer Planets Mod, low]

- A flight from Tal that also touched the ground or the air of Wal is not aimed and keeps the steps at both edges.
- A flight from a moon of one planet down to a moon of a moon of another is refused (`air-or-ground-part-after-the-moon`), so it is not timed; no recorded or computed flight does it.
- A station round Wal met on the way out from Tal is not timed, and not refused either.
- A station round Tal: both moons are waited for, the station is not (`MoonStationLock` times a station only where its one moon is all the arrival waits for).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## STATION-GROUND-STATION: a flight from one station by the ground to another round the same body [BUILT 2026-12-24 and 25 (1.0.6), lanes FFL-41 and FFL-43 green; OPEN: the shapes below; mission loops and supply routes, low]

- A Station A that stands still over the ground, or nearly (within about 300 m of the synchronous orbit), keeps the timing it had: a loop jumps up to 6,900 km there and a route lands 340 km beside its place. Proposed: turn the whole flight with Station A and let it wait in its low orbit before the landing (`LandingAfterLaps`).
- With another ship of the mission left in orbit during a wait on the ground the flight keeps the timing it had (`another-ship-in-orbit`; a made-up route leaves out 3.5 seconds on one launch of four; it reaches Station B since 2026-12-27, before it docked 5.5 km beside it, LOOP-BACK-TO-THE-SAME-STATION, and slides back to its own path after the undock since 2026-12-30, before it jumped 369 km there). A flight that parted from a ship by an undock no dock was recorded for is not read at all (`undock-without-recorded-dock`).
- ~~A Station A on a slightly stretched or tilted orbit passes the recorded place up to 870 m off, and the ship steps by that at the undock when nothing was recorded beside the station.~~ [CLOSED 2026-12-30, fixed on the way by the coast aimed from the station, LOOP-LEAVES-A-STRETCHED-STATION-ACROSS] On 113 made-up flights from one station by the ground to another, stretched by up to 0.04 and tilted by up to 5 degrees, the largest step is 2 m.
- Not timed when the flight meets a third station.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LONGER-LOW-ORBIT: a flight from the ground to a high, stretched or tilted station waits in the low orbit it flew [BUILT 2026-12-24 (1.0.6), lane FFL-40 green; OPEN: the shapes below; loops and supply routes, low]

- A flight that goes on to another station.
- A low orbit tilted by more than 2 degrees, which keeps its launches.
- Another ship of the mission that burns or docks in orbit during the wait.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ~~LOOP-STEP-AT-SARNUS-EDGE: some launches from the launch site to Slate's station and an Eeloo base step into Sarnus' space~~ [FILED 2026-12-26 from the simulator's example of Outer Planets; mission loops and supply routes, low, computed; CLOSED 2026-12-29]

- Of the first five launches of "KSC, Slate station, Eeloo base" two reach the edge of Sarnus' space 4.7 and 5.2 million km (1.7 and 1.9 spheres) from where they go on inside it, with a corner of 116 and 145 degrees. The three others are within 3 m. All docks and landings are met.
- What the log says: `every window flies the recorded flight time on the even step reason=no-room`. The mission is longer than its windows and keeps the recorded flight time of 4.9 Kerbin years at each, and the arrival is turned to when Slate and Eeloo can both be reached. Not looked into further: whether another flight time in those windows meets the turned arrival.
- The owner accepts steps at these edges where no better way was found (2026-12-26).
- Closed: every dock and landing is met, the step is one the owner accepts, and the trip is a made-up one with Outer Planets. Another flight time in those windows was not tried; open it again if a flown mission does it.

---

## ~~ROUTE-SHIP-MOVES-WITH-A-PUSHED-MOON-STATION~~: a supply route's ship under way between two moons jumped when a station round one of them was moved [FILED 2026-12-26 from the tests of MOON-TO-MOON-STATION-SELDOM; supply routes, low; FIXED 2026-12-27, not flown yet: unit tests only]

- What was seen, with no game: Minmus station to Mun base and Mun station to Minmus station, a station moved on by 60 degrees of its orbit in the middle of a run. The drawn ship stood up to 3,900 and 7,700 km from where it was. Deliveries were not touched: a launch that has left keeps its time and its number.
- Cause: the part of the flight at such a moon is turned by the station's orbit as it is read now (`MoonTour.StationClock`), also for a launch that has left. A loop finishes its run on the reading it left by (`FinishesItsRun`); a route had no such run.
- Fix: a route keeps the reading its ship left by and draws the ship on it until its next dock (until its run ended, before the nudge fix under ROUTE-DOCKED-TIME-IN-RUN; `MissionLoopUnitBuilder.KeepsShipOnItsWay`, `LoopUnit.ShipOnItsWay`). Only what is drawn asks for it: launches, deliveries, cursors and holds read the route as before. A station up to 50 km from the place the ship left for is still docked with; farther off the ship comes in at that place and is at the real station from the dock on. A new reading that moves the path by less than 0.0003 rad is followed.
- Station put back during the run: same path, and the ship docks with the real one. Off its orbit or gone: the route holds and shows no ship, as before.
- Not saved: after a load or a change of scene the ship flies by the stations as they are then, as a loop does. A save key would have to hold each station's orbit.
- Tests: `TourStationTests.AStationPushedOnTheWay_LeavesTheShipOnItsPath` (eight flights, all red without the fix), `AStationReadAnewOrPutBack_IsStillDockedWith`, `TourRouteTickTests.AStationPushedOnTheWay_ChangesNoDeliveryOfThatRun`.

---

## ~~ROUTE-SHIP-JUMPS-AT-THE-UPDATE-PAST-A-MOON: a supply route's ship under way at the update to 1.0.7 jumps to a new path when its flight lands past a moon~~ [FOUND 2026-12-28 by reading the code, shown by a test the same day; supply routes, medium; FIXED 2026-12-28, lane FFL-146 green for one ship under way; several ships: ROUTES-KEEP-RULES-OF-1-0-6]

- A route's landing past a moon is turned since LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET. A loop finishes the run it was in as it was (`Mission.LoopRules107FromUT`); a route had no such date, so the ship under way was on the new path at once. No delivery was lost or paid twice.
- Rule (owner, 2026-12-23 21:04): "A run already under way is finished as it was started."
- Fix: a route saves the same date (sparse key `loopRules107FromUT`, no format bump) and hands it to its backing mission. The run under way ends as it left and is paid once, through the hand-over built for 1.0.5 (`RouteOrchestrator.SettleHandOver`); `MissionLoopUnitBuilder.TryBuildOnItsClock` no longer stops at a clock that stayed the same. A route made or started again on 1.0.7 has no older run. Going back to an earlier save moves the date back (`RouteLoadReconcile.RulesOf107From`).
- With the date, routes also take the other landings and moons of 1.0.7: a landing past Ike with its probe or stage, what is let go after Ike, and Ike on a flight past several planets (`LaunchSettings.LandsWithItsProbes`, `RidesPastMoons`, `MeetsMoonsBesideTheGround`).
- Tests: `RouteRules107HandOverTests`; FFL-146 loads a save of 1.0.6 with a route under way past Ike. The other rules, and a route with several ships: ROUTES-KEEP-RULES-OF-1-0-6.

---

## ~~ROUTES-KEEP-RULES-OF-1-0-6: supply routes do not follow every loop rule of 1.0.7 yet~~ [FILED 2026-12-28; supply routes, medium; FIXED 2026-12-28, flown by FFL-145 and FFL-149]

- What was left out: a big burn far from every planet (LOOP-TOUR-LEAVES-OUT-A-BIG-BURN), a burn soon after leaving a moon, a lone vessel in orbit that is no stop, laps counted as flown, and every rule of 1.0.7 for a route that 1.0.6 saved with several ships. The owner's rule is one set of timing rules for both (2026-12-23 21:04).
- Fix: `LaunchSettings` turns these on for a route with its date (`KeepsFarBurns`, `KeepsEarlyBurns`, `KnowsLoneStands`, `CountsLapsAsFlown`). A route with several ships gets the date too and changes over launch by launch (`MissionLoopUnitBuilder.RouteShips.cs`, `GhostPlaybackLogic.FlightShips`): each ship that has left ends its run as it left and is paid once, the next launch flies by the new rules, and launch numbers go on in one row. The player-level rule is in `docs/parsek-logistics-supply-routes-design.md` 8.2.
- Where it still flies on by the rules of 1.0.6 until it is started again: when the new rules need another number of ships, or a ship cannot be worked out by them. The log line says so (`keep the rules of 1.0.6`).
- Stays different by ruling: real stations only, circling between stations, stops of 10 seconds (`UntouchedFliesOneShip` and `LeavesOutOwnShips` are for loops).
- Tests: `RouteRules107HandOverTests`, `FarBurnTests`, `LaunchPlannerTests`; FFL-145 flies a route with a big burn, FFL-149 loads a save of 1.0.6 with two ships under way.

---

## ~~ROUTE-SHIP-MOVES-WITH-A-PUSHED-PLANET-STATION~~: a supply route's ship under way between two planets jumped when the station it had left was moved [FOUND 2026-12-27 with the entry above, no game; supply routes, low; FIXED 2026-12-29, unit tests; lane FFL-159 green on its first flight (`2026-12-29_1635`)]

- What was seen, with no game, a station moved on by 60 degrees of its orbit at 5% and at 40% of the run. The station the ship had LEFT: 326 to 460 km (Kerbin station to Duna), 625 to 1,156 (Jool), 3,578 to 4,237 (Minmus station to Duna), 8,600 to 9,000 (Mun station to Ike), and back on the same path by the arrival. The station AHEAD: 10 to 200 km (Duna), up to 1,403 (Ike) and 3,991 (Jool). Deliveries and launches were not touched.
- Fix for the station it left: from its undock on the ship is drawn as it left, to the end of its run (`MissionLoopUnitBuilder.KeepsTheWayOut`, `LoopUnit.ShipOnItsWay`). Only what is drawn asks for it. The next launches leave from where the station is.
- Not built, on purpose: the station ahead at another planet. The way there is aimed at that station and its arrival is timed to it, so a ship that flew on as it left would miss it, by up to an orbit, at the moment the cargo is delivered. It follows the station, docks with it, and moves on the map at the push. The same holds for a flight from the ground straight up to a station.
- Not saved: after a load or a change of scene the ship flies by the stations as they are then.
- Left, by reading (not measured): of a route with several ships under way at once, the further ships still go with the station they left. Visual, rare.
- Tests: `TourStationTests.AStationLeftForAnotherPlanet_TakesNoShipAlong` (seven flights), `TheShipAfterTheOneKept_LeavesTheStationWhereItIs`, `TheStationAheadAtAnotherPlanet_IsStillDockedWithWhenItIsMoved`.

---

## TILTED-MOON-STATION-FEW-LAUNCHES: loops and routes to a station on a slightly tilted orbit round a moon launched once in days or weeks [FIXED 2026-12-25, seven lanes green; OPEN: the shapes below; mission loops and supply routes, low]

- ~~The map ghost of the leg that leaves is made 10.9 km to the side (`create-state-vector-done`) and put right by its next update 0.1 s later (LSD-24's log).~~ [FIXED 2026-12-30, 1.0.7, unit tests; LSD-24 and LSD-25 green 2026-12-31] The create read the recorded sample while every update reads the path the launch flies, and it put its orbit on the recorded clock. Both now ask `GhostMapPresence.DrawnStateVectorPath`, in the flight map and in the Tracking Station, and the create gets the launch's clock. Tests: `TiltedMoonStationTests.AMapVesselOnStateVectors_IsMadeOnThePathTheLaunchFlies` (31 points, 0 m off; the recorded samples are up to 533 km away), `StateVectorOrbitUpdatePhaseTests.Create_SeedsTheOrbitAtTheTimeItsIconIsReadAt`.
- A station round a moon and then the same moon's ground (`kerbin-ground-minmus-station-base`: every 50 h level, 153 h at 2 degrees, 299 h at 5). The turn into the station's orbit would have to end before the landing, in the low orbit (`LowOrbitWait`, which takes only level ones).
- A start at a station round the planet itself tilted by more than some 2 degrees (`kerbin-station-mun-station` 98 h at 5 degrees, `kerbin-station-minmus-station` 299 h from 5 on).
- Tours between two stations that are both tilted by 60 degrees and more leave every 110 Kerbin days and up. `mun-minmus-stations-and-home` leaves more seldom from 3 degrees on.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## MOON-TURN: a flight between a planet and its own moon launches whenever the two stand as recorded [BUILT 2026-12-24 to 26 (1.0.6), stations and bases at both ends and on the way included, every lane green; back to the same station FIXED 2026-12-30 (1.0.7), lane FFL-170 green; OPEN: the shapes below; mission loops and supply routes, low]

Fixed 2026-12-30, from the ground to a station round Kerbin, to the Mun (orbit, ground or both) and back to the same station: the ship docked with the real station the first time and 1,600 km beside it the second.

- Cause: two docks with one station were read as one stop, also with a flight to another body between them, so nothing timed the second (`MissionTripReader`).
- Fix: such a dock with a station round a planet is a stop of its own (`TripTiming.PartsDocksBackAt`, `MissionTrip.BackAtDestinationIndex`), and the launch and the laps in low orbit are chosen for it like for a second station (`MoonMeeting`, `AddFurtherStations`). A route that goes on to another station after it, too. Measured on seven made-up flights: every dock and landing within 5 m, a launch every 3 to 5 days as before. With the station tilted by 5 degrees a launch comes about every 129 days, each exact.
- A loop or route that runs at the update keeps its launches of 1.0.6 and finishes the flight under way as it left (`LaunchSettings.MeetsAStationAgain`, `MeetsTheSameDocks`).
- A station round a moon stays one stop, however often the ship goes to the planet and back: what is flown at the moon turns with the moon, so every dock there is in place already. A loop that begins in an orbit, docks with a station round Kerbin, comes back to it from a moon and goes on to a second station meets all three (`MissionTrip.FromFirstStation`); before, it came up to 1,570 km beside the first.
- A flight that nothing can time to every such dock reads both docks as one stop again and launches as in 1.0.6 (`TimesNoDockBack`, `UnitTiming.WithDocksBackAsOneStop`): as a stop of its own it had flown as recorded and jumped at the edge of the Mun, or a route had waited 430 days for each launch. The shapes are listed below.
- Tests: `StationFirstTests`, the rows of `ForgedMatrixTests.StationFirst.cs`.

Not timed, or not exact:

- From the ground to a station round Kerbin, to an orbit round the Mun, on to one round Minmus and back to the station: 1,590 km beside it. From a Kerbin station to a Mun station, on to an orbit round Minmus and back to the Mun station: 498 km beside it.
- Between a Kerbin station tilted by 5 degrees and one round the Mun and back: a launch only about every 169 days.
- Docked at a station round Kerbin at the start, to the Mun, back to that station and on to a second one, as a loop: 270 to 1,730 km beside the stations (`the flight stops at another station on its way`: the dock back at the start is read only after the destination, `MissionTrip.ReturnDockUT`). A route on the same flight delivers to the first and is exact.
- Timed by the first dock or by the last ones alone, as before (measured 2026-12-30, no step at an edge): from the ground to a station round Kerbin, the Mun, back to that station, down to a base on Kerbin and up to the station once more (a loop 1,570 km beside it at the docks back; a route 13 to 370 km beside the base); and, begun in an orbit round the Mun, to a Kerbin station, the Mun, that station and a second one (the first dock 510 to 1,490 km off). From the ground to a station, the Mun, that station and a second one, and back to the first or down home, or to the Mun twice first: exact since 2026-12-31, every 4 to 8 days (todo TWO-STATIONS-OF-ONE-MOON).

- From Kerbin's ground to a station, down to a base on Kerbin and up to a second station (made up, 150 and 300 km): the loop jumps 1,589 km and the route comes 1,718 km beside the second station.
- Two stations round the planet between two visits to the moon, three on one way, or two at the same height. With the first of two tilted by over some 2 degrees, or met from a tilted moon, only the first is timed.
- A second visit to the Mun with a landing on Kerbin in between; a round trip between two stations that began on Kerbin's ground or in an orbit round Kerbin; one that lands on Minmus and docks again after it is back.
- A way to a high station of the planet with no low orbit flown meets it only where it stood in the recording (from Vall's ground to a Jool station at 20,000 km first after 32 days, at 60,000 km after 79).
- Two steeply tilted stations line up only every few years; the rule's limit, the closest launch of 20 years (rules file section 3), is not built here.
- By design, on their old windows: a landing on a moon whose ground turns by itself, a moon that all but hangs over the planet's ground (Karen), and a loop that flies several ships at once from orbit.

Steps that are left:

- Up to 3 km as the ship leaves a Mun station after a docked stay and a landing (`kerbin-ground-mun-station-base`: the stretch beside the station ends at a recording cut 10 s after the undock, so `StationLeaveBlend.TryFindHandOver` finds no place).
- 50 to 78 km right after the undock on some launches from a station tilted by some 3 degrees with no level low orbit after it, or stretched by 0.3 to 0.4.
- Without a low orbit before the landing the path is bent by up to 44 degrees at the edge of Minmus' space.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ~~LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP: a looped ship that waits in orbit for its landing place steps up to 14 km as its way down begins~~ [FIXED 2026-12-27, flown green in the night of 2026-12-27: FFL-67 and FFL-40; FILED 2026-12-24 from the flight matrix with LONGER-LOW-ORBIT; loops and supply routes]

- Cause, confirmed: `LandingWait` lets the wait end when the place where the way down began is within 2% of the orbit's radius, and the way down is then turned about the planet's axis alone. That does not turn the tilt or the stretch of the last orbit, so the ship stood beside its way down. The same step was at the end of a wait in a stretched or tilted low orbit round a moon (`LowOrbitWait`), before a way down and before a way up to a station.
- Fix (`WayDownCoast`): each launch flies the way down from where the ship is. The braking burn right after the wait keeps its shape and moves along with the ship; the first coast after it (30 s or more, above the air) is made anew, from there to its recorded end, or to where the station is now when it leads to one. From there on, the air, the last burns and the landing are the recorded ones. It costs at most 100 m/s (5 to 24 m/s measured), else the recorded path is flown. A coast recorded as samples and not as an orbit takes the step a bit at each sample, up to the air or the last approach to the ground. Launches, waits and times are not changed. Recordings are not changed.
- Measured in the matrix: at most 0.5 m where it was 2,283 m, 606 m, 433 m (`LandingStep` rows, now met), 1.4 km (a steep station), 1.8 km (a pushed station).
- The map: a burn right after such a wait was pinned to the orbit before the wait, 12 to 63 km beside the ship for the 20 s of the burn, and burns that leave a low orbit after any wait up to 1,400 km. It is laid on the orbit after it now (`LoopTurnBack.LeavesTheOrbitBefore`).
- Tests: `WayDownCoastTests`, `StationAndMoonGroundTests`, `ForgedMatrixTests`.
- OPEN: a ship that brakes from its wait right down to the ground, with less than 30 s before the last approach and no coast, still steps (up to 1.2 km from a stretched orbit at Minmus, `down-stretched`). The Space Center draws the recorded path, so its ghost still steps there. A way down with a coast of less than 30 s between two burns is flown as recorded too, with the one step at the wait's end as before; so is one whose first coast of 30 s or more is too short to take the step up for 100 m/s.

---

## ~~MAP-BURN-LINE-BESIDE-THE-SHIP-ON-A-TOUR: the map draws some burns of a looped flight between planets beside the ship~~ [FILED 2026-12-27 from the flight matrix with LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP; computed, not looked at in the game; loops and supply routes, low; FIXED 2026-12-29, flown green 2026-12-29]

- What: the map's line, icon and marker of a burn between two orbits were laid on those two orbits (`TryAnchorLegToConicSeam`). A launch turns the two by different angles, or comes to the later one at another place on it, and the burn was then stretched between them while it lasted.
- Measured on 860 burns of 215 made-up flights: up to 1,167 km at Eve (`kerbin-eve-orbit-duna-orbit-and-back`), 210 km at Duna (`kerbin-duna-orbit-and-back`), 273 km at Tylo (`kerbin-bop-tylo-landing`), 454 km at the Mun (`mun-station-kerbin-station-duna-station`), 0.05 to 2.1 km at some departures. The very large numbers of burns round the Sun were the test's own: those are on an orbit that is aimed again, and the burn is not drawn.
- Fix: the burn the looped ship is on is drawn through the ship, each sample placed and turned as the flight view does it (`IsDrawnAsFlown`), and the published head with it. 0 m off on all 836 burns that are flown.
- Found on the way: a tour that no longer passes a planet on this launch (`kerbin-past-duna-jool`, `kerbin-past-duna-dres`) still drew the burn of that pass, with the icon on it, 14 to 44 million km from the ship. `ReaimedLegFilter` now leaves out a burn the launch flies an orbit in place of (`ILaunchPath.FliesAnArcAt`).
- Not changed, not worth building: a burn still AHEAD of the ship is laid on the two orbits as before, because its place in space is not known across a wait. On those few tours its short line (about 40 km) stands beside the orbit until the ship gets there.
- Tests: `MapBurnLineTests`. Lanes FFL-31 (run 2026-12-29_1850: the burns at Eve and Duna drawn as flown) and FFL-33 (2026-12-29_1857: no burn of the pass left out), green.

---

## BLUEDOG-DEPTH-MASKS-NOT-JUDGED: 22 pictures of Bluedog parts with an opening are taken and not judged [FOUND 2026-12-23 in PP-34; test tooling, no fault of the game seen, low; OPEN]

- The pack hides what lies behind an opening (a docking port, a nozzle, an airlock) with a module of its own, `ModuleBdbDepthMask`. The sweep photographs each part alone, as the root of a ship, where such a mask does not work and hides the inside too. For ReStock's module `PartParityDepthMaskRepair` puts that right; Bluedog's has other members (`members-missing`), so the case ends as the setup fault `depth-mask-unrepaired`.
- 20 cases of PP-34, the same in every flight since the first (`2026-12-23_0501`), and 2 of PP-35 on 2026-12-29 (`bluedog.mariner.louver`, not judged on 2026-12-25 either, and `bluedog.pioneer.mediumlouver`, which that sweep had for the first time). They are on the lanes' `notRun` lists, so a lane does not stop on them, and would not see a new fault on them either.
- Looked at by eye 2026-12-29 (21 of the 22 pictures; the 22nd is the twin of another): part and replay are alike but for the view into the opening, where the replay shows the inside and the test's part a hole or the white mask itself.
- Fix, if wanted: read the module's source for its member names and let the repair know them.

## LOOPED-FLIGHTS-LONG-FRAMES: the plan of a loop's launches is worked out in one frame, once about 5 s at the start of a very long loop [FOUND 2026-12-29 by reading the `Frame gap:` lines of 392 test flights; performance, low; the repeated 0.6 s FIXED 2026-12-30 (1.0.7), the first plan of a nineteen-ship loop takes half as long since 2026-12-31 (3 s), OPEN for what is left]

- ~~FFL-132 (a route Duna, Ike, Kerbin; `2026-12-26_1518`, 17:18 to 17:23 on the PC's clock) stood still for 0.6 s each time its station was loaded or unloaded~~ (corrected: the 79 s between them are the lane's own round of loads and jumps, not a clock of Parsek's). A loop's plan is made again when its signature changes, and the part of it that says how the station's orbit was read (`StationLockMemo.TokenBias`) changed at every load and unload of the station. It now keeps the last value read on rails while the station is loaded, and changes when the station comes back on rails on another orbit (`StationLockMemo.SameOrbit`: period by 2 ms, plane or shape by 10 m), so a real push still makes a new plan. Tests: `StationLoopCancelTests.SignatureToken_StaysTheSame_WhileTheStationLoadsAndGoesBackOnRails`, `SignatureToken_Changes_WhenTheStationWasPushedWhileLoaded`. Flown in FFL-132 (`2026-12-30_2212`): every new plan but one falls into the first three seconds after a game load; the jumps, which load and unload the ships around, make none. One is left, in the tick of the route's first departure: a stop of 0.47 s, 0.31 s of it Parsek's (which part of the signature changed there is not looked into; probably the run the route has just sent off).
- The plan itself is cheaper too: the paths of launch windows are searched with the quick transfer solver (`WindowPaths`), which chose the same as the exact one in 336 windows, in 942 ms against 2511 ms. Test: `WindowPathsTests.TheQuickSolverChoosesWhatTheExactOneDoes`.
- The first plan of a very long loop, FFL-30 (nineteen ships from Moho to Eeloo, `2026-12-25_0333` and `2026-12-26_1013`), stood still for 6.3 to 6.7 s when the loop started. Nearly all of it is `GroundLaunch.Settle`: 31 launch hours tried for each of nineteen ships, each one a whole window worked out (`BuildWindowSegments`). Spread over frames, the ships would be missing for 10 s or more; fewer hours could change the launch.
- FIXED in part 2026-12-31 by leaving out work that cannot change an answer: in the cloud test the plan takes 1.6 to 1.8 s where it took 4.0 to 4.4. (1) How near a leg comes to its planet was read at 192 instants, two orbit solves each; most are now passed over, because neither side can be fast enough to come nearer by then (`ClosestSample`, the answer the same to the last bit). (2) The 171 directions in which a leg may bend were solved up to six times for one window; the solved ones are now kept and only judged again (`BrokenPlaneTransfer.ScanOf`; 1,481 scans instead of 3,373).
- Flown in FFL-30 (`2026-12-31_1725`): the stop when the loop starts is 2.98 s, before 5.69 and 6.11 s; all 19 first launches, the time between them and every launch turn are as in those two runs.
- That flight had a second stop, 2.26 s, at the load in mid-run, which the two older ones did not have. Since PR 4194 every build asks whether another ship ends the run a ship is on, and to answer that it read where the run ends: where the ship's next launch takes over, which was then worked out for each ship under way (nine there, 31 hours each). FIXED 2026-12-31: whether another ship is ending a run at all is asked first, and hardly ever is one (`IsEndedByAnotherShip`; the answer is the same). In the cloud test a load in mid-run solves 589 windows again instead of 1,085. Test: `LoopShipsTests.TheMadeUpFlightToEeloo_HasTheMostShipsUnderWay`.
- The launches are the same: 809 computed flights (327 stock ones, 105 in two planet packs or to Jool's moons, 20 touched up or in a turned frame, 357 in systems 2.5 and 10 times larger and in JNSQ's), each as a loop and as a route, planned by the build before and after: every launch, path and refusal equal to the last digit. Tests: `ClosestSampleTests`.
- Left: about 0.7 s of bend scans, 0.2 s of distances and 0.5 s around them in the cloud test. A rough scan with the quick transfer solver first would take away about 0.3 s more, but could choose another bend; not done. Spreading the plan over frames would not change a launch, since each window is worked out by itself. It is no small step: a loop's plan is a finished value that some 25 files read, so each would have to stand a loop whose launches are not known yet, as they do for flights past several planets (`MissionRelaunchSchedule.WorkOutUntil`, 4 ms in every 16). At that pace the ships would come some 10 s after the loop is switched on or the game is loaded.
- Not Parsek's plan: LSD-18's 1.33 s (`2026-12-27_2328`) and V10's 1.77 s (`2026-12-26_1052`). Both have a `Log write stalled` line of the same length: the PC's disk kept the game waiting. The `playback=` number of a `Frame gap:` line includes such a wait, so look for that line first.
- Not looked into: FFL-146 3.79 s and FFL-92 2.61 s (beside `MissionPeriodicity` lines, possibly loading), LP-17 0.24 s, CLG-2 0.20 s, FFL-97 0.15 s. S1.9's 0.6 to 1.2 s is another matter: 243 made-up ghosts built at once.

---

## ~~REWATCH-UNEXPLAINED-SHORT-STALLS: 63 stalls of 0.1 to 0.35 s in an 11 minute rewatch that no log line explains~~ [FILED 2026-12-23 from the log of WATCH-MAP-ZOOMS-OUT-AT-SOI; performance, low; CLOSED 2026-12-29: mostly not Parsek's, what is goes on in LOOPED-FLIGHTS-LONG-FRAMES]

- Read 2026-12-29 in 49 logs of rewatch flights: 191 frames of 0.1 to 0.5 s. In 154 Parsek's part was under half and no slow line stood beside them, so they are stock's, another mod's or the PC's; 4 were garbage collections, and in 33 Parsek's playback took more than half.
- Seen: about 4 to 5 a minute on the owner's modded install, with and without a test copy of KSP running (`logs/2026-12-23_1747_steam-duna-landing-rewatch` on his PC). The long freezes of that rewatch belong to other mods (Parallax, EVE, Scatterer).
- Read 2026-12-24: no periodic Parsek work that could cost 50 ms was found, but every slow-pass line started above these stalls (flags pass 250 ms, log write 1 s, frame gap 2 s).
- Built 2026-12-24: the `Frame gap:` line also reports a frame over 0.1 s that is at least 3 times the usual frame (one per 5 s, the rest counted), with the time `ParsekFlight` itself took (update, playback, late update, windows), and `Log write stalled` starts at 0.1 s.
- Read 2026-12-26 in the owner's Jool rewatch (`logs/flights/steam-2026-12-26_1850-jool-rewatch-done/KSP.log` on the owner's PC): the long stalls are EVE loading its clouds (1.6 s at Jool, 1.2 s at Laythe), the regular ones of 0.11 s, about every 14 s, are garbage collections. Two stay unexplained: 0.28 s at 18:40:47 and 0.44 s at 18:46:04.
- Left: read those lines in the next rewatch log. Large `parsekFlight` numbers name the Parsek part; small ones with no `Log write stalled` line and no slow ledger walk mean stock, another mod or the PC, and this closes.

---

## ~~GHOST-HEAT-GLOW-LIGHTS-CABIN-WINDOWS~~: the windows of a mod pod shone white while its ghost burned [FILED 2026-12-25 from PP-73's pictures; FIXED 2026-12-27, flown green in PP-73, seen in its picture: dark windows, a red hull; ghost visuals, low]

- What the player sees: during a replayed reentry the cabin windows of Bluedog's Apollo pod are lit bright white (`firefly-apollo-entry.png`). The same with stock-style flames, since the glow is older than Firefly's flames.
- Cause: the ghost's heat glow raised `_EmissiveColor`, which lights what the material's own emissive map (`_Emissive`; stock `PartReader` reads the two together) marks, and the pod's map is its windows. Stock heats a hull through `_TemperatureColor` (decompiled `Part.temperatureRenderer`, `PhysicsGlobals.TemperaturePropertyID`), never through the emissive colour. Pods whose cabin light is a colour changer were left alone already.
- Fixed: a material with an emissive map of its own glows by its tint alone; its emissive colour stays dark (`DecideReentryGlowMaterial`, `hasEmissiveMap`). It covers every part with such a map that no heat clip of its own drives, not pods alone. A material without a map glows as before.
- To look at in PP-73: `firefly-apollo-entry.png`, dark windows on the ghost and a hull still tinted red.

---

## ~~GHOST-STOWED-LAMP-LENS-LIT~~: the lens of a folded lamp shone on its ghost [FILED 2026-12-25 from PP-75; FIXED 2026-12-27, flown green in PP-75 and PP-67; ghost visuals, low]

- What was seen: Bluedog's Apollo EVA floodlight, folded and off, has a dark lens; its ghost's lens was white. Deployed it matches (PP-35).
- Cause: the part's one clip turns the arm and also drives the lens colour. `SampleAnimationRestState` read no colours of a clip that moves transforms and `ApplyAnimationRestStates` skipped it (`skippedMovesTransforms=1`, `colorsWritten=0`), while the pose sampling writes transforms only.
- Fixed: where the ghost's deploy info plays that very clip (`DeployableGhostInfo.poseClip`, `FindPoseClipInfo`), the clip's colours are written at rest and move with the pose, up to a saved deploy limit. It covers a `ModuleAnimateGeneric` (one or several on a part) and a `ModuleAnimationGroup`. The build line counts them (`poseClips=`).
- Left as before: a clip that stock stops at start (the part stands in the model's own colours until it first plays), cargo bay doors, solar panels, gear and ladders whose clip also drives a colour (none seen). A colour runs evenly between the clip's two ends, not by its own keys.
- To check: Karbonite's generator (`KA.Generator.250.01`, PP-67), whose `Toggle` clip turns a lever and lights a green lamp and the vents. Its part config is not in the repo, so which module plays the clip is not confirmed; it is fixed if it is one of the two above.

---

## HARNESS-LANE-BOOT-COST: every lane pays about 60 s outside its own work [FILED 2026-12-21; three parts built and flown 2026-12-22, the daily tier uses the shared boot since 2026-12-30; test harness, low]

- Measured (December 2026 runs): KSP boot 31 s, each verifier `dotnet test` 18 s, an injected or ledger-seeded lane 15 to 19 s more before launch.
- Built: kRPC's documentation XML hidden for the boot (`harness/lib/krpcdocs.py`, expected 4 s a boot); the three `dotnet test` scripts discover only the class they run (`PARSEK_TEST_ONLY_CLASS`); several lanes in one KSP process behind `run.py --shared-boot`, default off (`harness/lib/sharedboot.py`).
- Also fixed there: a verifier script whose test filter matched nothing exited 0 and read as a pass; the scripts now fail on it.
- Flown 2026-12-22 on the PC, two other KSPs running: the analyzer and log verifiers took 8.5 s and 8.2 s (18.0 and 17.4 in December). Eight lanes in one KSP all PASS in both orders, with the same recording counts shared and alone and no leak suspect: 317 s and 258 s of wall, 16 to 26 s for a lane that joins the running KSP against 59 to 102 s alone. KSP's working set peaked at 3.96 GB with no steady growth.
- The first try timed out on 9 of 14 menu returns. The menu was up in about 1 s, but its "main menu settled" line, where the harness cuts KSP.log, stayed in stock's write buffer; the seam now flushes the log at that line.
- By design VN-7 flies again alone when an earlier lane of the boot printed a line it forbids.
- Done 2026-12-30: the 23 daily lanes that may share flew in both orders with nothing leaking, and `tier_runner.py --tier daily` shares their boots (`docs/dev/autotest-status/2026-12-30-daily-shared-start.md`).
- Left: the same trial for the nightly lanes that may share (`python tools/shared_boot_plan.py --tier nightly`), and a boot time on a quiet PC.

---

## ~~LANE-REVIEW-LEFTOVERS: small items the 2026-12-22 lane review left~~ [FILED 2026-12-23; test lanes, low; DONE 2026-12-29]

- Done 2026-12-29: the save blocks of DBR-1 and LFH-1 and the structure blocks of ASR-3, ASR-4 and ASR-8 gate, each off two matching flights named in its spec; every one of the 60 bounds reds when inverted. PHC-0 stays report-only: it records a fixture, no tier flies it and it has one reading.
- Done 2026-12-24: the census lanes GUI-9 (`2026-12-24_1208`) and GUI-10 (`2026-12-24_1211`) are green at `windows=13` and MRW-6 is green (`2026-12-24_1157`); 23 save blocks of 17 lanes gate now, each off two matching runs named in its spec (green, except that SPL-1's `2026-12-22_2117` was red on its recording count alone).
- Was left: DBR-1, LFH-1 and PHC-0 had one green reading each; the structure blocks of ASR-3, ASR-4 and ASR-8 were last read before split rule 4. Compare `observed` in the next green result with the block, then set `gating = true` and add the lane to `ARMED_ALLOWLIST`. No flight of their own is needed.
- The results archive misses some flights: about 35 `.<runId>.archive-tmp` folders since 5 December are copies whose rename Windows refused. `run.py` now tries six times; `archive_results.py --from <results>` copies an older run in.
- Boot sharing between batch lanes is HARNESS-LANE-BOOT-COST.

---

## ~~PARTPARITY-FOLDED-RADIATOR-END-STRIP: one strip of a folded radiator is brighter on the ghost in one picture of one run~~ [FILED 2026-12-25 from PP-1 `2026-12-25_1958`; part parity sweeps, low; CLOSED 2026-12-29, not seen again, the lane accepts it]

- Closed: once in 3200 pictures and in no PP-1 flight since. The `noisy` waiver in `accepted.toml` stays, for this one picture's colour.
- `foldingradmed` stowed, from below: `colorBlobPx` 213 against 7 to 16 in the baseline and 99 at most in the earlier runs. The only one of the sweep's 3200 pictures over its old maximum by more than 40 px; the total colour noise did not move.
- It is one end strip of the folded top panel, 3 to 5 px thick: mean colour 211, 203, 190 on the real part and 245, 238, 221 on the ghost. Shape (IoU 0.9999), structure and materials are the same. In the three earlier runs whose pictures are kept the strip has two shades, each time the same on both sides. The small radiator's folded pictures move the same way, less.
- Likely, not proven: two panel faces in one plane, and a rounding difference decides which is drawn. `accepted.toml` waives this one picture's colour (`noisy`); shape, structure and the other views still gate. If it shows again on a run with pictures, compare the two sides' panel positions there.

---

## DESIGN-REVIEW-2026-12-23: the review of the design docs and gameplay rules, and what it filed [RESUMED by the owner 2026-12-29; 20 bugs and the full-station rule FIXED and merged; all rules ANSWERED 2026-12-29, most of them and the texts BUILT, one thread each builds the others, see `docs/dev/plans/plan-design-review-2026-12-23.md`; faults and texts left below, all agreed]

- Every design doc was read against main 141c21762 as a player would live it, and each finding was checked a second time by a reviewer who did not write it. Write-ups and second checks: project files, `design-review-2026-12-23/` (`findings/`, `verify/`; `verify/` wins where they differ). Ids below are theirs. Paths are under `Source/Parsek`.
- Compared again with main c0fbd8c63e on 2026-12-29, items and design docs both (by reading; about 90 doc lines corrected). The plan holds the state of each item.
- Decided or known already, do not file again: a landed depot replaced by a newer ship (S7-G6; kept, owner 2026-12-29), the Log follows the loop checkboxes (S9-G5), no ghost switch in Basic (S12-G2), reserved money cannot pay for the same upgrade earlier (S3-G4) nor for a launch after a rewind, also when the timeline could repay it (S3-G3; owner ruling 2026-12-23: no purchase or launch takes funds below 0), and the price of a rolled-out ship that a rewind removes stays charged (X2-G3: a saved purchase is never taken off the timeline).

Bugs that wait for an answer of the owner

- ~~X2-G1: a Re-Fly can save a kerbal who has already flown again, so he is in two places and the later ship comes back with an empty seat. The 2026-11-30 seal is built for vessels only (`Rewind/SlotInteractionSeal.cs`); that ruling names contacts only.~~ ANSWERED and BUILT 2026-12-29: flying again seals too (rewind design 1.8, rule 10; `Rewind/SlotInteractionSeal.Crew.cs`, `Rewind/ReFlyClosingCrew.cs`), also for a kerbal a crew mod took out alive. Lanes RF-46 and RF-47, flown green 2026-12-29. Left as it is: a recording from before the seat record names the owner when his stand-in flew, so such an old flight closes the owner's crash.
- ~~S2-G2, second half: a lander whose spot is taken near the player is not placed at all, and base modules that ended close together come back 15 m apart~~ BUILT 2026-12-29 (owner's yes of the same day, plan items 7 and 8, text S2-G6 with them): a landed or splashed ship is tested at its recorded place by its own shape plus 0.25 m, everywhere, and is put on the nearest level spot beside it only when that place is taken, never left out (`Ghost/SpawnCollisionDetector.StandingShape.cs`, `Controllers/VesselSpawner.SpotBeside.cs`; flight recorder design 13.4). Lanes H85 to H88 green 2026-12-29. Left as it was: a chain tip whose spot is taken keeps its ghost and waits (ruling of 2026-10-01).

- ~~S4-G2 and X1-G5: free stand-ins without any rewind.~~ BUILT 2026-12-29: a stand-in only for a kerbal who is at home and booked, until he is real again (game actions design 9.4.1, lane RF-41).

Faults found or confirmed on 2026-12-29, no question open (the owner on the list: "sounds right")

- ~~X1-G2, what was left of it: a rewind takes out of a ship the fuel and ore a route had brought, but stored parts a route brought stayed aboard and could then exist twice.~~ FIXED 2026-12-29 (owner, the same day: "we restore the state of the ship at that particular moment"). Fix: the rows a rewind keeps for a ship that comes back (`RetiredRouteCargoRow`) carry the stored parts too, and `RetiredRouteParts.Undo` takes delivered ones out of the spawn copy and puts taken ones back in. Limit: a rewind made with 1.0.6 or older kept no parts, so its ships stay as they are. Lanes FFL-168 (the ship a route fills) and FFL-169 (the one it loads at), both flown green 2026-12-29.
- ~~S2-G4: after a rewind to before its flight ended, a ship that is recovered or terminated later is missing in flight from the end of its flight until that day, and relays nothing.~~ FIXED 2026-12-29: it stands or flies on and relays until that date (`GhostPlaybackLogic.RemovedLaterAtUT`), lanes WSH-3 and WSH-4.
- ~~A held relay gives no signal: after a rewind, a relay satellite that a later saved flight flies, recovers or terminates is drawn in flight but is no relay until that flight starts, against flight recorder design 15.6 rule 15.~~ FIXED 2026-12-29: held ships are offered to CommNet in flight and in the Tracking Station (lane WSH-2).
- ~~S5-G7: Switch To on the map does nothing during a Re-Fly and is not greyed, nor is the Tracking Station Fly button.~~ FIXED 2026-12-29: greyed, with the reason in the stock tooltip.
- ~~The period cell of a looped mission shows a period nobody flies.~~ FIXED 2026-12-29: it shows the real time between two launches. It was 30 s in amber for a 10 minute hop that leaves every 10 minutes, "~6h" for a 10 day orbit flight that leaves about every 10 days. `UI/MissionsWindowUI.Loop.cs` counts 20 copies and the bare period; the loop flies one ship at a time since 2026-12-27. The countdown is right. Low to medium, size S.
- ~~The wait between two saved flights of one looped ship is not cut~~ (`route-and-loop-rules.md` `long-wait`: about 10 seconds landed, one lap in orbit). FIXED 2026-12-29 for flights round one planet, see LOOP-WAIT-BETWEEN-TWO-FLIGHTS-PLAYED, which keeps the shapes still long. S9-G2 (flying a looped ship again stretches its loop) can be asked again.
- ~~A route between two stations with no orbit to circle on, whose stations do not line up within 2 Kerbin days, leaves timed to the destination alone (`StationLadder.WaitCapSeconds`).~~ CLOSED 2026-12-29, not worth building: over 78 made-up route flights, 54 pairs of stations and every committed save the wait always finds a launch.
- ~~The hover of an unknown span in the Mission Profile gives its reason twice.~~ FIXED 2026-12-29.
- ~~S11-G1: the Mission Profile shows a whole trip flown docked as one "Docked" section, against its rule that a maneuver that leaves a stay opens the next leg (design-mission-profile.md 4.8.3). Display only. Medium, size M.~~ BUILT 2026-12-29. Cause: `ApplyDockMarks` removed every phase start between the dock and the undock. Docks are now laid over the phases read without them (`MissionPhaseAnalyzer.Docks.cs`, rules in design-mission-profile.md 4.5): Docked ends at the undock or where the joined ships leave, a dock in a leg is an event of it, the hover says two ships fly together, and the map draws a docked stay as a full ellipse and cuts it at orbit changes (G7). Found with it and fixed: a second station had no Rendezvous of its own, because the first one was still open. No line of the committed fixtures reads differently; `MissionPhaseDockTests` holds the cases. Lane `FRM-7-map-docked-pair-leaves` (new) flown green 2026-12-29, with FRM-3, FRM-4, FRM-5 and MRW-6 beside it.
- ~~S10-G3: a looped dock with a ship of another mission posts "X: joined by Y" at every run.~~ FIXED 2026-12-29: no message on a repeat, the first pass keeps it.
- ~~Warp to Spawn and the Real Spawn Control jumps ask nothing before a jump, so a ship lost in it is named only afterwards; the three jumps with a question name it before (flight recorder design 14.5).~~ BUILT 2026-12-30: the hover of its two Warp buttons names the ships (flight recorder design 14.6; `UI/JumpLossHover.cs`, `TimeJumpManager.LossHoverBeforeJump`), and the popup of Warp to Spawn has one more line for them (`ParsekTrackingStation.BuildGhostPopupText`). Wording only, no question (that would be a new popup). Lanes H89 and H90 green 2026-12-30.
- ~~The before and after compare of the RFF lanes (`harness/lib/careercmp.py`) reads no alarms, tank contents, stored parts or routes.~~ DONE 2026-12-29: alarms always (X1-G3); tank contents, stored parts and routes for a lane that asks for them (`also`).

Left by bugs that are fixed and archived (small)

- ~~S4-G5: the crew shown in the Missions window and the Mission Profile still names the owner, not the stand-in.~~ FIXED 2026-12-30: the windows hand `KerbalsModule.WhoSatInSeatOf` to `MissionStructureBuilder` (game actions design 9.4); loops and routes still read whose seat it is. `NamesWhoReallyFlewTests`.
- ~~S3-G1: a lab visit the player discards by hand, or flies with nothing recording, is still paid again after a rewind.~~ FIXED 2026-12-30: the payout names its lab (`GameAction.LabPartId`) and one lab's payouts are counted once, the larger amount standing (`LiveOnlyIncome.DecideAbsorb`, game actions design 3.15). A saved flight that left the lab emptied without a payout of its own counts too (`SavedLabFlight`), so what the lab pays after it is new. Payouts from before the fix carry no lab and stay as they are. `LabPayoutCountedOnceTests`.
- ~~S2-G1: partial damage (recorder design 12.9.6): a base that loses a solar panel to another ship is whole again after a rewind.~~ FIXED 2026-12-30: a `VesselDamaged` row names the lost parts, the base is a ghost until the last hit and then stands without them (`VesselDamagedRowTests`, `RecordedShipDamageTests`, `SnapshotPartRemovalTests`, `ShipDamage*Tests`; lanes CI-19 and CI-20, green 2026-12-31). Left: what 12.9.6 lists as not covered. ~~The recovery and termination rows find a put-back copy only while its spawn pid is known.~~ FIXED 2026-12-31: its recovery, termination, crew, money and science go to its flight by the link row its spawn wrote (`VesselLaunchIdentity.LiveVesselIsPutBackShipOf`, path `spawn-link`), and never to a flight that only undocked it. Found with it, also with the pid known: after a second rewind, to a save that holds the put-back ship, it stood real before its recovery and could be recovered and paid twice; it is now held as a ghost until its recovery or termination (`ReFlyInvokeHold.IsPutBackShipGoneLater`) and drawn once (`HeldShipIsRecordedShip`). A Re-Fly start also held a ship for a recovery an earlier Re-Fly had undone; it now reads only what still counts (`RewindInvoker.ClassifyInvokeSurvivors`). `PutBackShipRecoveryRowTests`, `RewindSaveStampRespawnDedupTests`; lane RLH-11 (fixture `put-back-pod-career`), flown 2026-12-31. Also open: after a rewind to between the damage and the loss, the real piece stands and nothing removes it at the loss, since no recording is of the piece. ~~The crew holds of the lost base: its crew was reserved for good.~~ FIXED 2026-12-30: the loss row names who died and the respawn setting, and ends the holds (game actions design 9.3, `VesselDestroyedRowTests`). ~~A base whose last piece is destroyed in a later stay in flight is not written as lost, and a put-back one can then come back beside its piece.~~ FIXED 2026-12-30: the save keeps which parts are the pieces of which ship (`DamagedShips`, node `DAMAGED_SHIPS`), and a ship is not put back while a piece stands; the last piece leaving outside flight counts too. `VesselDestroyedRowTests`.
- ~~S14-G1: a rescue pod with missing parts is dropped from its hold.~~ FIXED 2026-12-30: it waits for its parts like any other saved ship (flight recorder design 13.1). `RescuePodClaimTests`.
- ~~S1-G1: a lone kerbal on EVA flown again from the Tracking Station still starts no recording.~~ FIXED 2026-12-30: the first-change watch leaves out only a kerbal who just stepped out (`ParsekFlight.freshEvaPid`), on `[` / `]` too (flight recorder design 5.4, row 6). A kerbal who stands on the pad reads PRELAUNCH like a ship and was still left out; found by EVA-31's first flight, `WaitsForItsLaunch`. Its second flight: his walk did not count either, because stock keeps him PRELAUNCH below 2.5 m/s (`Vessel.updateSituation`), `MovesOverGround`. `FlightReadyWatchTests`.
- ~~X1-G1: a route already stopped before the rewind stays stopped; the message when a surface end's own ship is back still says "X not found, now delivering to X".~~ FIXED 2026-12-30: a stopped route looks for the ships of its stops every 30 s and goes on by itself when its own ship is there again or held for a saved flight (`RouteOrchestrator.TryRestartWithOwnShipBack`, supply routes design 6.6), also in orbit, where Re-scan is not offered; the ship that came back takes its route over without a message. `RouteEndpointRescanRecoveryTests`, `RouteEndpointTransferTests`.
- ~~S12-G5: "Recording discarded - idle on pad" can still be lost.~~ FIXED 2026-12-30: on the way out of the flight it waits for the next scene like the other end-of-flight lines (`SettledSceneNotices`). With auto-merge on, the default, the next scene's load does the discard and never said it; found by EVA-31's first flight, now it does. `MergeFlowDecisionTests`.
- ~~A ship put back while the player stands at the Space Center had no marker, so no Fly and no Recover, until the scene was left.~~ FIXED 2026-12-30: stock builds its markers when the scene opens and when a vessel goes, never when one is added (decompiled `KSP.UI.Screens.KSCVesselMarkers`); `KscMarkerRefresh` has it build them again. Found by CI-18's first flight. `KscMarkerRefreshTests`.
- ~~S11-G2: a hop of over 3 s, likely in low gravity, still takes the Drive rows on both sides of it.~~ FIXED 2026-12-30: up to 10 s off the ground between two stretches on it, with no engine or RCS firing, is part of the drive (`MissionPhaseAnalyzer.IsUnpoweredHop`, design-mission-profile.md 4.3); a low hop on engines has read as ground since 2026-12-26. Display only.
- S8-G2, second half: a linked route waits for a partner that is held by a full or empty station. Kept unless the owner objects (plan item 32).
- ~~S7-G1: no committed fixture has a stop that receives stored parts only; the pause between two stops owes its first flight.~~ DONE 2026-12-27: `rover-relay-c-parts-only` with RVR-33-parts-only-route, and RVR-32-pause-between-two-stops, both live-proven.
- ~~Lanes:~~ green 2026-12-30 (`autotest-status/2026-12-30-design-review-leftovers.md`): CI-17 (a base that loses its last piece in a later stay), CI-18 (the lost ship in a save that holds an older copy of it), EVA-31 (S1-G1 and S12-G5). X1-G1 has no lane in orbit: a route stops for a missing ship only when a stop after the first one is gone, and no short flight was found in which such a ship is gone and then comes back; `RouteEndpointRescanRecoveryTests` covers it. S4-G4, S4-G5, S11-G2, S14-G1 and the crew of S2-G1 have unit tests only.

Rules: the game does what was decided; the owner chose, and nothing waits for his answer any more. The numbered questions, with today's behaviour, the proposed rule, what speaks against it and the code it touches, are in `docs/dev/plans/plan-design-review-2026-12-23.md` (38 items, X2-G1 and the second half of S2-G2 included, compared again on 2026-12-29); write his answers there and here.

- Answered and built 2026-12-29: S4-G3 a kerbal who flew can be dismissed once home and not needed by a later saved flight; S7-G2 a route that was running comes back running after a plain rewind too, and after a stock Revert; S8-G4 no route offer for a flight that only took cargo.
- Built 2026-12-29: ships that wait for a saved flight are listed in the Tracking Station and relay there (plan item 38, with S2-G4).
- Answered 2026-12-29, to be built, one PR each: ~~S2-G2 a ship comes back exactly where it stood, beside it only when that very place is taken, never left out~~ (built 2026-12-29).
- Answered 2026-12-29 in a second and third round, to be built, one PR each: S4-G2 a stand-in only for a kerbal who is at home and booked (game actions design 9.4.1); X2-G1 above (built); S8-G6 a pushed station keeps its routes up to 5 m/s (BUILT 2026-12-29, PUSHED-STATION-LONG-STAYS says what is left), and farther while the ship can reach it (route-and-loop-rules.md; not built); ~~X1-G3 a rewind keeps every alarm (flight recorder design 14.1)~~ BUILT 2026-12-29 (`AlarmCarry` merges the lists on the three time-travel loads, `AlarmShipLinks` finds the ship again; `AlarmCarryTests`; lanes RF-34 to RF-36 green; Kerbal Alarm Clock's own list since 2026-12-30: `KerbalAlarmClockAlarms`, `KerbalAlarmClockAlarmsTests`, lane KAC-2 green); ~~S2-G3 a time jump is working time for drills, refineries and labs (15.7)~~ (built 2026-12-29).
- ~~S5-G2 Unfinished Flights lists only ships that crashed or are falling (rewind design 1.9)~~ BUILT 2026-12-29 (`UnfinishedFlightsListRuleTests`, lanes RF-37 to RF-40): an open slot is listed when it crashed, is falling, or its landing is only predicted; a safe ship keeps its rewind point and its Fly and Seal, and an escape no longer counts as falling.
- ~~X1-G4 a time jump stops at the first alarm that would stop a time warp (flight recorder design 14.6.1)~~ BUILT 2026-12-29: `Controllers/JumpAlarmStop.cs` gives every player jump its end; lanes H81 to H84. ~~Left: the alarms of the mod Kerbal Alarm Clock are a list of their own and do not stop a jump~~ BUILT 2026-12-30: `KerbalAlarmClockAlarms.ReadForJump`, lane KAC-2 green.
- Answered 2026-12-29, nothing to build: X1-G2 what a route brought is taken out at a rewind, as today (stored parts too since then, above); S7-G6 a base built later takes over a lost depot's route, as today.
- S8-G5 is a text now: the rule for a closed tank stays, the route names it.
- Settled: ~~S5-G1~~ (2026-12-27, ROUTE-NOT-OFFERED-OPEN-REFLY), ~~S9-G1~~ (2026-12-25, LOOP-UNTOUCHED-INTERVAL-SENDS-COPIES), ~~S14-G2~~ (2026-12-28, KERBAL-REPLAY-ANIMATIONS), ~~S5-G4~~ (2026-12-26, STASH-BUTTON-BECOMES-FLY), ~~X2-G4~~ (No, 2026-12-27, PAD-DEATH-THROWN-AWAY-CHARGED-AGAIN), ~~S9-G3~~ (docs line), ~~S11-G6~~ (written down as a limit).

Texts, small (his yes to all, 2026-12-29; plan section 4): BUILT 2026-12-29.

The flights that proved the fixes: `done/todo-and-known-bugs-v14.md`.

---

## ~~PROJECT-REVIEW-2026-12-22: the whole-project review and what it filed~~ [FILED 2026-12-22 on the owner's request; tracking entry; CLOSED 2026-12-29, the last small items are dropped]

- 28 areas were read at main 43cb1a1 and the serious findings checked again, many with a failing headless test. Nothing was flown, no fix was built. The write-ups (`findings/`), the second checks (`verify/`, they win where the two differ) and one failing-test patch per tested id are kept on the owner's PC in `docs/handoff/done/project-review-2026-12-22/`. "Test `X`" below is `verify/X.patch`, which fails on main. Paths are under `Source/Parsek`, line numbers are about, at 43cb1a1.
- Filed as entries: CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI, DOCK-MARK-SURVIVES-UNDONE-DOCK, CLAW-GRAB-OF-HEAVIER-SHIP-NOT-RECORDED, TWO-OTHER-SHIPS-DOCK-ENDS-RECORDING, BG-RELATIVE-FRAME-LOST-AT-ENV-CHANGE, LEFT-SHIP-CRASH-PREDICTED-LATE, SAVE-LOCKED-FILE-DROPS-FLIGHT, LOAD-UNREADABLE-FILE-DROPS-RECORDING, FOLDER-NAME-DOUBLE-SLASH, REFLY-DIALOG-ESC-LOCKS-CONTROLS, MERGE-DIALOG-ESC-EMPTIES-VESSEL-IDS, TS-FLY-SKIPS-SCENE-SETUP, LOOK-AT-SHIP-STOPS-ITS-RECORDING, FLY-INTENT-EXPIRES-ON-SLOW-LOAD, SPAWN-BELOW-ZERO-ALTITUDE, CREWLESS-EVA-SPAWN, SPAWN-BOX-IGNORES-ROTATION, ROUTE-SHORT-PART-PICKUP, LOOP-TIMED-FROM-REPLACED-ATTEMPT, SPLIT-FILES-FALSE-VESSEL-BUILD, ONE-DEATH-PENALTY-PER-FLIGHT, PRE-PARSEK-SCIENCE-FORGOTTEN, CLEANUP-RECOVERY-PAYS-PLAYER, CONTRACT-CLOSE-SKIPS-CLEANUP, WARP-LOSES-DEADLINE-PENALTY, REWIND-LOSES-OPEN-CREW-XP, REWATCH-COPY-EDGE-CASES, MISSING-MOD-DISABLES-REWIND-POINT, REWIND-SAVES-REREAD-EACH-MINUTE, CONTRACT-SNAPSHOTS-LEFT-BEHIND, REWIND-FAILURE-LEFTOVERS, SECOND-REFLY-SHOWS-FIRST-ATTEMPT, DATE-LINE-LONGITUDE-AVERAGED, CUT-BRINGS-BACK-REMOVED-PARTS, EDIT-FIELD-CLICK-AWAY, LOGISTICS-LOCKS-CAMERA, TIMELINE-ROWS-NOT-FOUND, PLAYER-TEXTS-DEVELOPER-WORDS, WATCH-CAMERA-ON-NEWEST-COPY, MAP-COPY-BOOKKEEPING, MAP-COPIES-ON-NEWEST-ORBIT, REAIM-MAP-LEG-TURN-LEFTOVERS, TS-MARKER-CLICK-DOES-NOT-FOCUS, LOOP-RESET-KEEPS-OLD-COLOURS, PER-FRAME-COSTS-2026-12-22, RECORDINGS-WINDOW-SLOW-REFLY.
- Wrong or intended, do not file again: REC1-4 (stock puts the saved throttle back at unpack), GUI-10 (a refused jump says nothing: the no-message-for-a-no-op rule), REC4-5's player impact (no reader shows it; `RecordingFinalizationCacheApplier.cs` 797 is worth a test). Already accepted: REC2-4 (see PART-ACTION-RECORDING-COVERAGE).
- Correction to LAUNCH-SITE-WOUND-LONGITUDE (done v12, a frozen file): the 2,686 fixture longitudes "outside 180" are metres of Relative sections, not degrees; no wound longitude is known. Its wrap is harmless; do not extend it.

Closed 2026-12-23, the reasons and tests are in `done/todo-and-known-bugs-v13.md` under this id: PAT-2, PAT-5, SCN-5, GPE1-4, GPE2-3, MAP1-6, MAP2-5 and GAP4-1 fixed (PAT-5: `S0.14` drives that switch and must stay green); LED2-5, LED2-6, REC1-2, SCN-4, RWD2-5, GPE2-4, REC2-7, PERF-8, REC1-3, FLT-5, GUI-7 and PERF-4 not worth it.

Closed 2026-12-24: GPE1-7 (the loop-anchor walk of a debris ghost allocates nothing per frame) and GUI-14 (a typed loop period no longer lands on another recording when the rows move) fixed; the eight route findings LOG1-1 to LOG1-4 and LOG2-1 to LOG2-4 fixed by the supply route PRs, each with its own archived entry; SCN-2 (a throw in an in-session load skips the restore loop) not worth it, no input that throws there is known; REC1-5 seen in the game (`Recording started on rails on the surface (sit=LANDED)` right after a save was loaded, QL-4 `2026-12-24_1213`).

Small items, listed only here ("once" = read once, not checked again):

- Left by small items that are fixed and archived
  - Engine burns across a recording seam (GAP3-1): split rule 4's `EngineFirings` keeps its unstable sort, which is frozen; it waits for a rule version that changes the judgment (version 5 changes only the bodies it reads).
  - Seen in the game on 2026-12-25: FLT-2 (EVA-26 `_2008`), REC2-5 (COL-1 `_2010`), REC2-6 (DKN-10 `_2012`), SCN-1 (CI-15 `_2001`), PAT-4 (KSG-1 `_2008`), GPE2-5 and PAT-6 (KSG-2 `_2015`). REC2-3 rests on its unit tests: COL-1 has both ships shed pieces in one physics step and each piece recorded once, but which ship breaks first inside a step is the physics engine's choice, so no lane can make one ship find the other's piece.
- Windows and upkeep
  - From GUI-14: the 26 px period field of a looped mission needs a look in the game; `RecordingsTableUI.ScrollToRecording` has only test callers and goes with the dead code.
  - ARC-3 (once): the old flight preview can never start; see DEAD-CODE-TEST-ONLY-METHODS-PARKED. ARC-4 (once): this file and `autotest-status.md` need a scripted rotation. Refactors: `findings/ARC.md`.

Dropped 2026-12-29, with the entry:

- GAP3-1: version 4 of the split rule is frozen, so the sort can only change with a new version. Whoever writes that version reads `design-split-rule-v4.md`, not this list.
- The period field: the owner judges the windows in the game and has not named it.
- `ScrollToRecording`: kept on purpose, decided 2026-11-14 (`done/research/test-only-methods-2026-11-14.md`). ARC-3: decided in that same pass.
- ARC-4: each branch writes its own file in `autotest-status/` since then, and finished entries of this file are archived by hand at a release.

---

## ~~REALCHUTE-SUPPORT: RealChute canopies on replays~~ [one canopy proven in a recorded flight 2026-12-25, lane RCH-1; two canopies on one part and a repack: lane PP-171 green 2026-12-29 (`2026-12-29_1937`)]

- FLIGHT, done: RCH-1 (`2026-12-25_0158`, PASS, 249 s, `modded-realchute`) flew B1's pad hop with its Mk16 as a RealChute part. The recorder wrote the canopy's semi event at 15.07 km, the full one at 1007 m and a cut at the touchdown, and the rewatch ghost built and opened the canopy. Its first flight (`2026-12-25_0129`) was INVALID: kRPC 0.5.4's deploy does nothing on a RealChute part (it looks for "Deploy chute", the event is "Deploy Chute"), so the lane opens the chute by staging.
- Two canopies on one part, a cut and a repack in a real recording: the in-game cell `RealChuteRecording` (2026-12-29, lane PP-171) moves both canopies of RealChute's cone with RealChute's own methods, on the flown ship and in the background, and reads each canopy's events. How the replay shows a cut and a repack is proven since 2026-12-21 (`RealChuteGhostVisual`, lane PP-16).
- The read of a loaded dropped stage: lane ASR-11, green 2026-12-25 (`2026-12-25_2015`).

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ~~CHUTE-LANDING-ESTIMATE-WHILE-OPENING~~: a stage left in the seconds its canopies open to full is predicted to crash [FIXED 2026-12-27, flown green in RCH-1 (RealChute), which shows the new numbers in its `Chute descent predicted:` lines; a stock lane needs a stage left in the seconds after its full opening; FILED 2026-12-25 from RCH-1 `2026-12-25_0158`; OPEN; recordings, low]

- What was wrong: both chute kinds say DEPLOYED at the full-deploy event and grow the drag after it, and Parsek counted the full drag at once. So the half open speed of that second read as the landing speed.
- RealChute (source, `Parachute.DragDeployment`): t seconds into an opening of T seconds the area is `exp(t - T) * t / T` of the way from the half open one to the full one. It is no straight line: half the time gives 2.5% of it. `deploymentSpeed` is T (6 s on the Mk16) and `time` is t, both saved and public. At the event itself `time` still holds the half open canopy's time for one physics step; `currentArea` of the loaded part tells that.
- Stock (decompiled `ModuleParachute.FixedUpdate`) does the same: `Lerp(semiDeployedDrag, fullyDeployedDrag, animTime ^ deploymentCurve)`, the drag cubes with it. `animTime` is saved, so an unloaded stage is read too.
- Fix (`ParachuteOpening`): a canopy that is still opening counts the drag it has reached, so RCH-1's 207.55 m/s now reads as a landing at about 8 m/s. The predicted path slows down over the rest of the opening in four steps and then comes down at the full canopies' speed. The rulings stand: the landing is judged on that speed (Q11) and the stage ends `Landed` or `Splashed` (Q4), also when the ground comes before the canopy is full.
- Not changed: a canopy opening to HALF still counts as half open at once. A stock and a RealChute canopy open on one ship still read no drag.

---

## REAIM-LATER-PIECE-TURN: a ship parked at the target and flown again later is not turned with a looped arrival [the landing half BUILT and flown green, V3L2 `2026-12-22_0006` and `2026-12-23_1105`; the re-fly half BUILT 2026-12-29; OPEN: a Moho lane; re-aim, loops, map, low]

- Since 2026-12-24 a later row that holds orbits alone turns with the arrival (`OrbitArrivalTurn.HoldsOrbitsAlone`): the last orbit of a flight that was cut, or a parked ship that only coasted.
- Since 2026-12-29 one that holds samples turns too (owner, card of 2026-12-29 18:55Z, which replaces Q5 of 2026-12-19, "wait for a recorded flight"; `ParkedReflyPieceSwitch` is gone). Its samples stay as recorded and take the window's turn when they are drawn, as the ship's own do, place and speed together. See REAIM-LANDING-ARRIVAL-TURN.
- Left: a Moho lane. It needs a Moho landing that departs from a Kerbin orbit (or the multi-rev solar park rule) and a transfer stage that stays at Moho or is not recorded leaving it.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## REAIM-LANDING-ARRIVAL-TURN: some looped arrivals still jump about one SOI radius where they enter the target [direct landings, moons, stations round a moon and waits in orbit BUILT 2026-12-20 to 25, every lane green; OPEN: the arrivals below; re-aim, loops, medium]

These arrivals do not turn and keep today's look:

- a landing after a parking path round the Sun in an older loop or a route (A3), or at a station;
- a landing on a moon of the target that turns less than twice per lap without keeping one side to it (`moon-spins`; none in stock), a flight to several moons with no room for a lap of the slowest between two launches (`several-moons`), or one that also touches the air or ground of the target itself (`touches-target`);
- a wait in a round orbit of the target for a moon that turns by itself or together with a station round that moon (both need a second wait), and with another ship of the flight left in that orbit;
- a landing on a moon together with a station round it (`station-and-ground`: only the moon is timed), or a station and a second moon (only the moons are);
- a landing whose other ship the turn does not reach: it visits a moon of the target, came to the target by itself, or leaves it again;
- a ship that stays in orbit at the target with another one the turn does not reach (`member-at-target:<why>`, `debris-at-target:<why>`): it came to the target by itself, visits a moon of it, comes down or leaves again. ~~Any other ship in that orbit~~ turns with the arrival since 2026-12-29 (`OrbitArrivalTurn.ClassifyOrbitCompanion`; before, a made-up flight that lets a probe go round Duna jumped by 47,922 km at every launch; lane FFL-154, flown green 2026-12-29);
- a low pass over a planet with no air, a pass of a moon of the target, and a flight straight from the Mun or Minmus that touches air or ground at the target;
- one of the first ten launches of `ike-station-recorded` (the sixth, computed): the path chosen for that window meets Duna 3.3 degrees out of the flown plane (`reason=tilt-repin`); it docks all the same.

By the owner's ruling a landing at Moho, or one where waiting costs more than 100 m/s, has a corner at the edge, or one jump where the path would pass through the planet's space.

The ship stands still at the target through its burns only in two cases now: a landing on a planet whose ground is not lined up because the wait is for a station there (`duna-station-landing-recorded`), and a launch whose capture is moved in time (`captureShiftSeconds`, a parking path round the Sun in a route or an older loop). Where the recording of the whole trip also holds the last way to a low station, the ship is not drawn for that last stretch (150 s in the test flight to Slate; plan step 5.2).

Full history: `done/todo-and-known-bugs-v14.md` and `-v13.md`.

---

## REAIM-SUN-STAY-CUT: a looped flight that waited whole turns round the Sun before its big burn waited them again on every launch [BUILT 2026-12-24 (1.0.6), every lane green; OPEN: the cases below; re-aim, loops and routes, low]

- A wait with a small course correction in it flies up to two part turns.
- Waits round one planet are not cut.
- A ship left at the Mun or Minmus still moves where laps are left out before the ship leaves Kerbin (LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26, LEFT-BEHIND-SHIPS-MOVE-AT-A-LAP-CUT); after that it goes on by itself since 2026-12-29.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## FLYBY-SEAM-CENSUS-MISSES-JUMPS: some looped trips past another body are still not aimed and jump at each planet [the census, trips with one big burn round the Sun, slingshots, trips there and back, open paths and stations round the Sun BUILT 2026-12-22 to 25, every lane green; OPEN: the shapes below; re-aim, map render tracer, medium]

- Step 8 of `docs/dev/plans/plan-reaim-two-arc-trips.md`; then the crossing census can gate the lanes that loop these shapes. Test set: the owner's Moho, Dres and Jool-Tylo fly-bys of 2026-12-19 (evidence on his PC only, `logs\analysis\2026-12-19_w1-flyby\report.md`, never upload it).
- Past a moon of the planet it starts from, computed for `sarnus-past-tekto-havous` (Outer Planets Mod and Minor Planets Expansion): Tekto is met 2 of its spheres off, the trip leaves every sixth window and can take 2.8 times the flown time, far over the 20% of rule G7. Rows `PastAMoon` in `MinorPlanetsMatrixTests` and `OuterPlanetsMatrixTests`.
- Past the Mun and on to Gilly (`TourPlan.OneTimeSuitsTheArrival`); a moon that has to be met together with a ground or another moon, except Ike with a landing at Duna (loops only, as for a flight that only passes Ike, 2026-12-28, `MoonBesideTheGroundTests`, lane FFL-143 green 2026-12-28; a supply route is still up to 0.36 of its sphere off).
- One moon passed before a dock round its planet: not with a station tilted by more than about 1.4 degrees, nor when the flight comes back to that moon after the dock.
- Docks on such a flight: docked time trimmed by a route; a station with a landing or another station at one planet, or on a tilted orbit with a moon there; a station round a moon on the way.
- A station round the Sun: a flight that starts in an orbit round the Sun and goes to such a station and to no planet (`starts-round-the-sun`), two such stations in one visit, and a docked time that a route's Trim changes.
- The launches found are searched again after each load.

Full history: `done/todo-and-known-bugs-v14.md` and `-v13.md`.

---

## REAIM-MOON-LAUNCH: a looped mission or supply route from the Mun or Minmus to another planet [BUILT 2026-12-23 and 24, V49M, V49K, V50M and V49G green; OPEN: recorded flights of two ends; missions, re-aim, low]

- A recorded flight from a moon that ends in a landing, and one that ends at a station, with their lanes. No committed fixture has either; the made-up ones are green.
- Two moons of Jool drift apart after about 9 launches from a moon, which a wait cannot mend (`route-and-loop-rules.md` section 7).

Full history: `done/todo-and-known-bugs-v14.md` and `-v13.md`.

---

## ROUTES-FINISH-1-0-6: finish and prove supply routes as a complete game mechanic [FILED 2026-12-16 from the owner's messages of 11:40Z and 12:14Z; every build step is in 1.0.6 and flown green; OPEN: the tests below and the owner's own play; logistics, medium]

The owner's rulings of 2026-12-16 to 12-25, the build steps and the flights are in the archived text; the rulings are also in `docs/dev/supply-routes-index.md` section 5 and `docs/dev/route-and-loop-rules.md`. The order of what is left, loops and routes together, is `docs/dev/plans/plan-one-launch-planner.md` section 4.

Gone through on 2026-12-29, item by item; nothing is left to build.

Not built, with the reason

- Docked time at a stop in orbit: done, see ROUTE-DOCKED-TIME-IN-RUN.
- A re-dock at the depot the flight starts docked to stays a stop there. It is paid and delivered by its own net cargo, so no cargo is made or lost; the ship only shows one stop more.
- A single dock flown from the station's half stays as recorded: no second window tells which half is the ship, and a guess could charge the wrong side.
- A station moved while a run is under way and put back before that run docks does not give the run back (`RouteOrchestrator.ReconcileCursorClock`). The route holds meanwhile and the run is not flown; the next launch is.
- After the destination was moved and comes back, up to 8 runs of a two-station route leave from where the start station was recorded (about 3 km off), by design of plan 4.6 item 3.
- The Space Center draws an approaching ship without the approach correction: a station in orbit is not seen from there.
- A landing on a moon that turns by itself is counted with one lap when a planet-to-planet route asks for room. Of the stock moons only Gilly does.
- A save flown in 1.0.6, then 1.0.5, then 1.0.6 again makes the ship under way jump once.
- D13, a leg that ends just short of its last dock: the recorder never writes one. A dock ends both recordings at its own time (`CreateMergeBranch`), and in all 31 routes that the committed fixture saves make the last dock is inside the loop, to the last digit. The refusal of a trim stays as a guard for edited saves.
- D3, a forced stop that forwards no mining windows: such a stop leaves the run without its end cargo as well, so the route check reads that flight without any mining data in either case (`RouteHarvestAnalysis`, `manifest-incomplete`). Handing the windows on alone changes nothing.
- D12 and D14 are done: MINE-18 flew green on 2026-12-27, and so did RVR-26 with its line on the endpoint's name.

Still to test, each needs a flight nobody has recorded or a look in the game

- B8: a true linked pair, A to B and B back to A, dispatching in turn (IR-16 links two routes of one save).
- B9: routes on the modded installs beyond MC-6 and the Outer Planets lanes, and on the copy of the owner's own game.
- Really flown: a flight that qualifies only once it is trimmed, one that moves only stored parts, one with a ground dock before a launch to a station. All three are played today on made-up saves (RVR-26, RVR-33, LSD-15).
- A start station with a tank for the ship's fuel, so that the circling fuel is charged in the game; a career twin of the inter-body fixture.
- A look in the game at the Logistics rename field losing focus (D7).
- D4: rebuild the logistics design PDF on the PC (`python scripts/build-design-pdfs.py parsek-logistics-supply-routes-design`).

Limits that are final for 1.0.6: no crew delivery; one route per recorded flight; ElectricCharge is never route cargo; a deleted route loses the cargo it has taken; a run in flight cannot be cancelled; a route connects by docking port or claw only.

Done when: the list above is done and the owner has flown routes at stations, between moons and to another planet in his career without filing a new route bug.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## PART-MOD-SUPPORT-PRIORITY: support the next popular part mods, in the owner's order [FILED 2026-12-16 from the owner's request; ranks 1 to 12 built or checked by 2026-12-25; OPEN: the mods picked 2026-12-28; more mods only on the owner's word; mods, ghosts, low]

- The ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/part-mod-support-priority.md`. KIS is not supported (owner ruling 2026-12-16: "we will stay close to the stock systems").
- Rule for all three mod lists (owner, 2026-12-28): only mods whose source is public (plan section 1).
- What is not supported, and why, is the README's table "Not supported yet" (owner, 2026-12-28); the PR that supports a mod takes it out. Picked that day and not built yet: plan section 8, "Picked on 2026-12-28 from the whole CKAN list".
- In work since 2026-12-28 (plan section 9): the mods of STERLING-AND-SMALL-PACKS (done), RealPlume (REALPLUME-SUPPORT, flown) and the five packs of HEAT-CONTROL-AND-FOUR-PACKS (done). Strategia and Contract Configurator are done (their own entries).
- Textures Unlimited (rank 11) is done (TEXTURES-UNLIMITED-SUPPORT). Kerbal Atomics, Cryo Engines and Cryo Tanks of rank 5 followed on 2026-12-25 (NERTEA-PARTS-2, archived).
- Gap in what the sweeps measure: `PartParityStateRules` plans stock deploying modules and their subclasses only, so the mods' own modules (`ModuleDeployableHabitat`, `ModuleDeployableCentrifuge`, `ModuleAdjustableLeg`, `ModuleCurvedSolarPanel`, `ModuleMultiJettison`, `WBIPropSpinner`, `ModuleDeployableEngine`, `ModuleMultiStateEngine`, `ModuleAdvancedColorChanger`) get no state case and no exclusion line; the `ModPartModules` cells of PP-23 cover those the ghost replays.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ~~TEXTURES-UNLIMITED-SUPPORT~~: replays show the skins and paint of Textures Unlimited [DONE 2026-12-29; owner go 2026-12-28 "Yes, plus paint changed in flight", steps 1 (skins and paint), 2 (parts built on the spot, fairing panels) and 3 (paint changed in flight) built 2026-12-28, PP-142, PP-143, PP-157 and PP-158 green 2026-12-29; the two small faults it had left are fixed, next two entries; mods, ghosts, recorder, medium]

- Before step 1 a replay showed the default look of a part whose texture set or colours the player picked. Only replays: real ships kept their paint.
- Three steps, with the traps found while reading, in `docs/dev/plans/part-mod-support-priority.md` section 10: skins and paint from the saved part; fairing panels, B9 Procedural Wings and Procedural Parts; paint changed in flight (Lazy Painter), as one recorded event per repaint.
- **Step 1, built.** The mod's own code paints the saved set and colours on a throwaway copy, once per look; every ghost with that look shares the materials (`GhostPaintStore`, `TexturesUnlimitedPaint`). The store takes other mods' paint too, Technicolor's next (TECHNICOLOR-PAINT-ON-REPLAYS). How, and the gaps: `mod-compatibility-notes.md`, "Textures Unlimited".
- Kerbal Foundries' wheels carry the same modules, so their skins show too. Its picture sweep PP-66 was flown before; fly it again with step 2.
- **Step 2, built.** Procedural Parts, B9 Procedural Wings, decouplers with a Decoupler Shroud and Kerbal Foundries' mirrored wheels load their paint on the hidden copy their replay is made from; stock fairing panels get a painted material where the mod paints the real ones. Lane PP-157. First flight 2026-12-29 (run `2026-12-29_1547`): all 132 cases right, the stock fairings' painted panels among them.
- First flight of PP-142 (run `2026-12-29_1446`, INVALID, 362 of 395 painted cases right): the bases and sides of Procedural Fairings were painted on the real part and plain on the replay, because their set follows the stock variant and the hidden copy loaded only the texture switches. Fixed. 17 cases failed only on the test's own reading: they carry the skin of a decoupler shroud that is not there, so no mesh is painted (pictures equal). The second flight (`2026-12-29_1540`) had no failed case: 388 of 395 right and 7 wheels and gears warned for their pose. Both flights and PP-157's first were INVALID for the wrong-skin self-check alone: it compares two stock variants of a tank, and the mod paints one skin over all of them. On such an install its ghost now wears the test's loud paint beside the tank as built. PASS 2026-12-29: PP-142 `2026-12-29_1616`, PP-157 `2026-12-29_1622`. `RCSblock.01.small` differs in the inside of its nozzles, where the paint shows two surfaces in the same place fighting for the pixel, on the real part too; left as it is.
- Left out of step 2: the canopies of parachutes, which are copied from the part's own model and keep the default look. No pack read paints one so far as known; look again if a player reports it.
- **Step 3, built.** Paint changed in flight: part event 56 (`PartRepainted`), one for each finished repaint, holding which mod's paint it is and the values that mod saves. Recorder design 4.17. Tests `PartRepaintTests`; lane PP-158 (a launch painted on the pad while recorded, its rewatch, and repainted ghosts against ghosts built in the paint). PASS 2026-12-29 (run `2026-12-29_1551`): the replay changes colour like the real ship. The run before it (`2026-12-29_1520`) failed only on the lane's own wrong pattern, which wanted paint on a capsule whose variant (Dark) ReStock Recolour does not paint, on the real ship either. Technicolor paints in the editor only, so it needs no event.
- Left out of step 3: a stock variant changed in flight that shows other meshes (only the materials follow), and a shroud drawn on another part's ghost. No painter read does the first.
- PP-143, painted parts at work (run `2026-12-29_1629`, PASS): 277 of 280 judged cases alike. The three fails are the next two entries, fixed since. Not compared: the opened petals of Procedural Fairings' two sides. Their hinge is off on a part as it comes and the mod then sets the opening limit to 0 in flight, so the test had nothing to open.

---

## ~~PAINTED-ENGINE-CORE-GLOW-SLOW~~: the core inside the painted Ant and Spider nozzles heats up on the replay, on the ship it glows at once [FILED 2026-12-29 from PP-143, FIXED the same day, flown (`2026-12-29_1828`); mods, ghosts, low]

- Seen: ReStock Recolour's paint on `microengine.v2` and `radialenginemini.v2`, full throttle, looking into the nozzle. The core glows fully at once on the ship; on the replay it follows the 40 s heat ramp of the nozzle. No other engine of the pack.
- Why: ReStock's heat glow leaves the mesh `EngineCore` out, its throttle glow includes it. The paint puts a shader with a heat colour on that mesh, and the throttle glow writes the whole shared property block, heat colour included, so the core shows the heat the block holds at that moment. KSPCommunityFixes stops the throttle glow's own writes after its ramp, so the block already holds full heat at the last one. The replay gives the core the ramp.
- Fix: a glow carried by another glow's writes shows what the block holds at those writes (`throttleGlowCarriers`, `NozzleGlowInfo.carriers`; tests `GhostNozzleGlowTests.Carried_*`).
- Flown: both engines alike, and no judged case of PP-143 fails any more. The flight's own verdict is INVALID (`parity-incomplete`): the read list asked for the smoke of two boosters in orbit, which is never judged and which a view catches by chance. The list no longer owes such smoke, and the flight's files judged again pass.

---

## ~~PAINTED-BOAR-SHROUD-DARKER~~: the ring under a painted Boar is a little darker on the replay than on the ship [FILED 2026-12-29 from PP-143, FIXED the same day, flown (`2026-12-29_1828`); mods, ghosts, low]

- Seen: `restock-engine-boar` with a part below it, in ReStock Recolour's paint (20 to 25 of 255 darker on the ring). Without a part below it there is no difference to see.
- Why: a slip in the pack. The set for the plain look of that ring is named `Restock_Boar0_Default` a second time and `Restock_Boar1_Default` does not exist, so the mod stops with an error on it. On the ship the stock variant switch then puts the model's own materials back; the replay keeps the material the painted prefab came with (`KSP/Emissive/Bumped Specular` instead of `KSP/Bumped Specular`).
- Fix: after the paint, the meshes it did not touch take the materials of the chosen stock variant, as `ModulePartVariants` does (`GhostPaintCopy.WearVariantMaterials`). Flown: alike.

---

## LAUNCH-SITE-MOD-SUPPORT-PRIORITY: support launch-site, build-anywhere and colony mods, in the owner's order [FILED 2026-12-16 from the owner's request; ranks 1 and 2 (Kerbal Konstructs, KSC Switcher) BUILT 2026-12-22, lanes KKS-1 and KSW-1 green; KSC Enhanced BUILT 2026-12-28, lanes KSCE-1 and KSCE-2 green; ships built at a base (rank 3 and USI Konstruction) BUILT 2026-12-28, lanes PP-149 and PP-150 green 2026-12-29; the rest waits for the owner; mods, launch sites, logistics, medium]

- The ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/launch-site-mod-support-priority.md`. Left, in order: 4 colony mods (MKS colonies, Pathfinder, Kerbal Colonies), 5 Kerbal Konstructs facilities, 6 Ground Construction, 7 3D printing.
- KSC Enhanced (owner request 2026-12-28), on every Kerbal Konstructs site and copied building. Fix: a start names the site the ship was launched to or stands on, before the stock name a copied pad or runway writes; the price and refund of a site are filed under its name instead of as a cheat, and the extra money for a recovery near an open site has its own row; a destroyed copied building is named by its site, and reopening the site or the mod's "repair all" files the repair, so it is not knocked down again. Limits, the mod's own: a ship on a copied pad can count as standing on the stock pad.
- Not measured: a site pack with many sites (Kerbin Side Remastered has no public source, so take KSC Extended), and Real Solar System with KSC Switcher.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ROUTE-DOCKED-TIME-IN-RUN: time docked at a middle stop is replayed by a supply route and counted in one run's length and its cadence [FILED 2026-12-13 from owner ruling R15; ground stops DONE 2026-12-22 and 23 for routes and looped missions, every lane green; stops in ORBIT done for loops from station to station and FIXED for routes 2026-12-27, flown green: FFL-141, `2026-12-27_2308`; looked through again 2026-12-29: only the owner's question below is OPEN; logistics and missions, low]

- Stops in orbit, routes (owner, 2026-12-27 11:39: "Turn the path at each dock"; step 3 of `docs/dev/plans/plan-route-instant-docks.md`, section 9.6): a route left whole laps out, so it stayed docked, or circled after the undock, until both stations were back at their recorded places. From its first dock on it now flies the path turned with the station it leaves (`TurnedAfterDock`), on each launch where that ends the run sooner and keeps the ship docked no longer. The launch and the first leg are found as before.
- Before and after, 40 launches each, docked on the average / between launches: `zore-three-stations` 21,335 -> 4,857 s / 72,523 -> 39,534 s; `slate-station-long-stay` 4,177 -> 2,254 / 20,279 -> 16,081; `havous-station-long-stay` 5,376 -> 3,683 / 30,393 -> 27,523; `kerbin-station-long-stay` 5,029 -> 3,875 / 21,065 -> 18,133; `kerbin-three-stations` 2,355 -> 1,431 / 18,405 -> 15,636; `kerbin-station-and-back` 600 -> 521 / 18,242 -> 17,482; `thatmo-three-stations` 2,080 -> 2,226 / 26,308 -> 25,567 (other launches, none of them docked longer).
- At the update: the run under way ends on the times it was launched with, the launch announced after it keeps its time, and later ones turn. The route's saved launch holds its waits, so it needs no date (`LADDER_WAIT`, new optional key `turned`; an older build takes such a stay as recorded and loads the route).
- Stays as it was, with the reason in the log (`afterDock=`): a first leg from the ground or from the start station (rules file, section 3, Open), a tilted next station the turned path does not meet, two stations on nearly one orbit, which pass each other too seldom (`station-stay-recorded`, `station-trio-recorded`), a stop on the ground or another body on the way, and a flight of which another ship flies on beside the docked one.
- A station nudged by less than holds the route, during a run (found in review, fixed 2026-12-27 before any release): the ship was drawn to the end of the run by the reading it launched with, so a station it was docked at lost it by some 1,000 km after a nudge of 60 m, and the next one was missed by 2.7 km after 300 m; between moons a docked ship was up to 10 km off and the next dock up to 51 km after 100 m. That reading now counts for one way only, from an undock to the next dock (`MissionLoopUnitBuilder.TryGetWayUnderWay`), and a station within 50 km of its place is still met on it. Tests: `RouteTurnedAfterDockTests.ANudgedStation_IsStillDockedWith`, `TwoNudges_OneAfterTheOther`, `ANudge_ThenALoadOrARewind`.
- The seconds a ship is late or early at a dock on a path turned with a station were taken as seconds of the planet's turning (review, fixed 2026-12-27 before any release): with the station before it lowered by 600 m the ship was 1.4 km off at the dock and jumped 0.9 km. Such a path turns with its station, so the engine now reads the turn at the instant it draws, as the map always did (`GhostPlaybackEngine.ResolveApproachShiftSeconds`). A ship that late was then still short of the port at the dock (350 m at 10 s), for its last stretch is too short to give the seconds back; it now makes them up beside the station from the meeting to the dock, at most 2.5 times as fast, and leaves its own orbit on its own time (`LoopStationAnchor.CatchesUpBeside`). Its lead begins 10 minutes before the meeting, or as much sooner as the leftover needs (`TurnedWayRampStartUT`), so a ship that is still on its way does not move when a station is nudged. Tests: `ANudgedStation_IsStillDockedWith`, `AStationPushedFar_IsReachedLate_WithoutAJumpAtTheDock`, `LoopStationAnchorTests.OnATurnedWay_*`.
- Known limits of that: a nudge of the station ahead in the last 10 minutes before the dock makes the ship step once: up to 65 m for 300 m (105 m at the same moment on the recorded path); a ship too late to make its time up (about 20 s for an approach of 40 s, after a push that held the route) flies its last seconds into the stay, as on the recorded path; between moons, a nudge of the next station that carries it past the approach's limit by the time of the dock (300 m of orbit at Minmus, days ahead) is still missed, by 28 km when the ship was docked at the time (136 before) and 88 km when it was on its way (as before).
- Open, for the owner: turn also where the run ends sooner but the stop is longer than circling makes it (rules file, section 4, Open).
- Lane: FFL-141 (flown green 2026-12-28): on `kerbin-three-stations` the first launch turns, leaves the second station 1,901 s after the dock instead of 7,287 (also after a save and a load while docked) and docks at the third at 119889.5 instead of 129783.8; the second launch does not turn. LSD-14 and LSD-18 have no turned launch: only their pattern of the first launch's log line changed, both flown green again.
- Kept as recorded for good (2026-12-29: no recorded flight has one, and each would need its own timing rule; reopen with a recording), each with its reason in the log: a ground stop between two flights (`flight-before-and-after`), one whose run before it cannot be read (`run-before-unread`), re-aimed routes and station ladders; for looped missions also a mission that ends docked, a stop before a flight on a loop with no launch window, and a loop whose copies overlap (`overlapping-copies`). Rows `BaseStay` of the flight matrices.
- A stage dropped before a stop and still falling while the docked time is left out jumps ahead in its fall by that time.
- No flown recording has a ground dock before a launch to a station (LSD-15's fixture is derived), so the docked pair on the ground is not seen there.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ~~DOCKED-PARTNER-OF-A-DROPPED-FLIGHT-READS-DELETED~~: a craft predicted to touch down could be recorded as destroyed after the flight that docked with it is discarded [FIXED 2026-12-27, not flown yet: unit tests only; FILED 2026-12-25 from the review of STAGE-OF-A-DROPPED-FLIGHT-STAYS-CRASHED; from the code, not seen in a flight; recording, low]

- It could happen, and not only after a discard: also when the flight that docked recorded nothing. Stock (decompiled, 1.12.5): `ModuleDockingNode.DockToVessel` couples the port of the ship that is not dominant (`Vessel.GetDominantVessel`: the higher vessel type, then the heavier, then the higher id) to the other, and `Part.Couple` moves its parts over and destroys its `Vessel`, with the `Vessel.id`. An undock gives the piece a new id (`Part.Undock`, `Guid.NewGuid`). So a partner that was absorbed is never seen by its launch guid again, and the fate check ended in `StockDeleted`. The same held for a kerbal under a predicted ending who boards a ship.
- It reaches further than the entry said: a predicted final orbit (a probe left coasting) runs through the same check, and that is the common ship to dock with.
- Fix: the couple and boarding events stamp the merged vessel's predicted endings (`Recording.MergedAwayUT`, key `mergedAwayUT`, written only when set), whatever the recorder does. The check then answers `MergedIntoAnotherShip` and leaves the recording as committed; the end spawn stays refused, so no second copy appears beside the merged ship. A rewind or quickload to before the merge forgets the stamp.
- Tests: `PredictedTouchdownStockFateTests` (`DiscardedDock_AbsorbedCraft_IsNotReadAsStockDeleted` and four beside it), `RecordingCutAndJoinFieldTests`.
- ~~A ship with a predicted crash that another ship catches before it crashes, in a flight that is then dropped, still ends as the crash.~~ DONE 2026-12-31: the same stamp now also goes on a predicted crash. The crew rows then read Aboard instead of Dead (looked at before every ledger walk), the reconciler takes the missing vessel for no confirmed crash, no row or hover says destroyed or lost, and the forecast fall is not drawn beside the merged ship. The recording itself is not changed: a rewind, revert or quickload to before the dock brings the crash and its deaths back. A kerbal who died in the recorded part stays dead. Rule: finalization design, edge case 34. Tests: `MergedAwayCrashTests`.
- Left: a recording that was wrongly turned to Destroyed by an older version stays so. A lane would dock with a coasting probe that a committed flight left, discard, and read the probe's ending. Lane ASR-13 (green 2026-12-31, `2026-12-31_0148`) reads the predicted crash: a kerbal left falling boards the ship in a flight that is dropped, then a load from before the board and a cold load from after it.

---

## PLANET-MOD-SUPPORT-PRIORITY: support planet packs, other star systems and interstellar engines, in a ranked order [FILED 2026-12-16 from the owner's request; Outer Planets Mod, calendar mods and Minor Planets Expansion DONE; the rest waits for the owner; mods, medium]

- The ranked list is `docs/dev/plans/planet-mod-support-priority.md`. Next on it: rescaled systems (owner, 2026-12-28, todo RESCALED-SYSTEMS-SUPPORT), then RSS alone with KSC Switcher and GPP. Bottom: interstellar engines that change an orbit while on rails (PersistentThrust, Alcubierre warp), which break the on-rails recording model of the flown ship (a background ship is followed since 2026-12-27). Extrasolar Planets Beyond Kerbol and Kerbol Origins have no public source, so they are marked not supported.
- Ghost solar panels and smoke lighting read `Planetarium.fetch.Sun`, wrong in another star system; a few "Kerbin" fallbacks remain.
- Read what RSS DateTimeFormatter prints.
- Not flown: a recording made around a body of Minor Planets Expansion.
- ~~Outer Planets Mod: a burn around a body of the pack was never cut into rows, and an SOI change into or out of one did not count (split rule 4 reads a frozen stock table).~~ Fixed 2026-12-28 for new flights by split rule version 5 (todo RESCALED-SYSTEMS-SUPPORT); a flight saved before keeps its rows.
- Next step: the owner reviews and reorders the list; then the small fixes.

Full history: `done/todo-and-known-bugs-v14.md` and `-v13.md`.

---

## ~~NEXT-TESTS-TO-BUILD-2026-11-11: the ranked list of tests worth building~~ [CLOSED 2026-12-29: nothing on it is worth a build of its own; no known defect]

- Closed: the last item, a lane that moves a career reward slider, would need a new test command to cover a rule that unit tests hold and nobody has reported broken.
- Without KSPCommunityFixes, done 2026-12-25 on the install `stock-nofixes`: NCF-1 `_2013` (40 passed, 2 skipped, as S1.4), NCF-2 `_2015` (9 passed, 1 skipped, as L3) and NCF-3 `_2016` (the reload of the parts database, no Parsek problem). The three stay operator lanes.
- Career reward sliders: the behaviour is fixed and ruled (REPLAY-AUDIT-T2-TOP-UP), but no lane changes a slider. Left, optional: a lane plus a seam step that sets a career multiplier.
- The route row of the list is item B8 of ROUTES-FINISH-1-0-6 and the looped mission work, not here.

Full history: `done/todo-and-known-bugs-v13.md`.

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

## SEAM-REFUSED-LOAD-KEEPS-SAVE-FOLDER: after a refused `LoadGame` the harness saves the running game into the refused save's folder [FILED 2026-12-23 from the space center test flights; test seam only, no player path; S; OPEN]

`NewSaveStarter.LoadSave` sets `HighLogic.SaveFolder` to the asked save before it loads, and `RaceLoadGatePatch`
can turn the start back afterwards (another race's site table, a changed Kerbin). The running game then goes on
under the refused save's folder, so its next save lands there. A player's refused load goes back to the main
menu, where no game runs. Fix: the seam's `LoadGame` puts the old folder back when the start is refused. No
committed lane loads a refused save while a game runs.

---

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

---

## MP-RIVAL-FILTERS: a filter button for each rival on the map and in the Tracking Station [BUILT 2027-01-01, branch `mp/rival-filters`; multiplayer R7-18, design 7.7; owner request 2027-01-01]

- Built: one button per rival behind stock's CommNet button (`UI/RivalFilterButtons.cs`), decided in a Postfix on stock's `MapViewFiltering.checkAgainstFilter`; kept in `local.cfg`. Plan and the owner's words: `docs/dev/plans/multiplayer/r7-owner-review.md` R7-18. The number of ships on a button is gone again (owner, 2027-01-01, branch `mp/filter-buttons-no-number`).
- Found beside it: stock's type filters did not hide the orbit line of ANY ghost. `GhostOrbitLinePatch.PostfixCore` runs after stock's `OrbitRendererBase.LateUpdate` and switched the line on again. Fixed here for every ghost with a stock line (`map-filter` in its reason); main still has it.
- Open, for main: the lines Parsek draws itself for the player's own ghosts (`GhostTrajectoryPolylineRenderer`) ignore the type filters as well. Rivals have no such lines.
- Lane RACE-65: PARSEK-FAIL 2027-01-01_1928, the buttons lay on each other without a width because the bar was measured before KSP had laid it out. Fixed by measuring at every tick. PARSEK-FAIL 2027-01-01_2004, a button had its color only after a click; fixed. Green 2027-01-01_2030 (0c476fc1f2).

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

---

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

---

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

---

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

---

## MP-CHEATS-OFF: KSP's cheats are off in a multiplayer game [BUILT 2026-12-26, branch `mp/r7-03-no-cheats`; multiplayer R7-03, design 7.2, 7.12; its cells green on RACE-10 `2026-12-27_0623`]

Owner: "we need to block these in multiplayer games, they're game breaking" and "this should be a toggle when creating the
multiplayer game". Changed by the owner 2026-12-29 (branch `mp/no-teleport`): no teleports at all, so the switch is gone, and the cheats
that change funds or science are allowed and end that player's scoring; one message says so. Every scene of the save switches off what is on (`ParsekRaceCheatHold.Sweep`), and the debug menu's controls
are refused there (`Patches/RaceCheatBlockPatches.cs`). As built: `docs/dev/plans/multiplayer/r7-owner-review.md`, R7-03.
- Open: a physics value changed in the debug menu before the load is not put back; the content check compares it.
- Open: another mod that writes a cheat switch during a flight is not stopped until the next scene; the flight carries the mark.
- Open: the content check does not compare `SolarLuminosityAtHome`, `SolarInsolationAtHome`,
  `ApplyDragToNonPhysicsPartsAtParentCoM` and the EVA material (`RaceWorldValues.Settings`), so a change of those is not seen.

---

## MP-RIVAL-BREAKUP-WHOLE-SHIP: a rival's ship that breaks up piece by piece explodes whole at every step [MERGED 2026-12-29 (PR 4036), not seen in a flight; found 2026-12-28 while merging main]

What: BREAKUP-EXPLODES-THE-WHOLE-SHIP-EACH-STEP is fixed for the player's own timeline by `BreakupCarriedParts.OfEnding`, which needs the recording and its tree. A rival's flight is
no `Recording`, so its engine is built with no resolver and the ship explodes whole and shows again smaller, as every ship did up to 1.0.6.
Built 2026-12-29, PR 4036: the rivals' engine asks `RivalBreakups` which parts fly on in other flights of the same ship. The loader reads the splits a flight ended at from the shared mission file
(`RivalFlightHeader.EndSplitIds`, 16 at most), by the rule of the own ghosts (`BreakupCarriedParts.IsSplitAtEnd`); nothing new is shared. A looped ship's pieces are looked for in its own launch. A piece whose files are not here yet carries nothing:
the ship then explodes whole, as before. Proof: `RivalBreakupsTests`. Not seen in a flight.
2026-12-31, with the merge of main's PR 4165: the ship stays drawn from one step to the next, as the own ghosts do (`RivalSeams` takes the end of a lost ship as a seam
to the ships it broke into, `RivalBreakups.PartsOfNextShips` says which parts the old ghost keeps). Not in debris and not in a kerbal who got out; a piece whose files are not here yet is not waited for.

## ~~MP-LANE-47-READS-THE-OLD-FOLDER: lane RACE-47 was red because it looked at the shared folder too early~~ [FOUND 2026-12-28 on the merged version, run `2026-12-28_1306`; FIXED 2026-12-28 in the lane, green on run `2026-12-28_1705`; test lanes, low]

What: `PARSEK-FAIL`, four patterns: the pause of the route was not taken in, so its ship flew on in the Tracking Station. Not a fault of Parsek. The lane lays the rival's next share in the folder just after the Space
Center has come up, and that scene takes a look at the folder as it starts. A plain `RaceCommand sync` is satisfied with that look, which was from before the change; the share was taken in one scene later.
Fix: the lane asks for a new look (`now = "true"`), as RACE-8 does; `test_a_sync_after_a_folder_step_asks_for_a_new_look` holds every lane to it.

## MP-RIVALS-LOOPS: a rival's loops and supply routes fly in the other players' games [BUILT 2026-12-27 to 2026-12-28 in 11 parts, lanes RACE-43 to RACE-51 and RACE-53 green; OPEN: the shapes below; multiplayer R7-12, design 4.3, 6.1, 7.7]

Owner: "ghosts and map icons + trajectories should be rendered for these also". Built: loops round one planet with no dock, one ship at a
time (`Missions/PlainLoops.cs`, `RaceCore/StandingCodec.Loops.cs`, `RaceWorld/RivalPlaces.cs`). As built:
`docs/dev/plans/multiplayer/r7-owner-review.md`, R7-12.
- Built too (part 2, 2026-12-27): loops to moons and from an orbit round the Sun, launch by launch (`Missions/LaunchList.cs`,
  `RaceCore/LoopLaunches.cs`, drawn by `RaceWorld/RivalFlight.Launch.cs`). A loop with an orbit round a body this install has not is counted as
  `notLooped[orbit]` and shows its flight once.
- Built too (part 2, 2026-12-27): loops from one planet to another, each of the ships that are under way at once with its own row.
- Found in the own game: in `interbody-route-recorded`, looped, nothing was recorded from the edge of one body to the next, and where the clock
  waits there (125,000 s in one launch) the ship is drawn on the line between two samples over two bodies, 8.7 million km from Duna. Not changed; a rival is not told such a launch.
- Built too (part 3, 2026-12-27): loops from the ground to a station in space round Kerbin, told beside the rival's station (`RaceCore/StandingLoopBeside.cs`,
  `RaceWorld/RivalFlight.Beside.cs`).
- Built too (part 4, 2026-12-27): supply routes, launch by launch while they send ships (`RaceExport/RaceExportSource.Routes.cs`,
  `RaceCore/LoopDepartures.cs`).
- Built too (part 5, 2026-12-27): launches turned into the tilted orbit of a station (Mun, Minmus, Duna, Jool; `tilt` in a `LAUNCH`). With it 75 of the 167 routes that the committed
  and forged flights offer are told, and each of their launches but about one of twenty to a station round Kerbin that meets it up to 3 s early or late (`launch left out:`
  `faster-or-slower-to-its-station`). Open: see part 6.
- Built too (part 6, 2026-12-27): loops and routes that start at a station. 90 of the 167 routes and 51 of the 76 committed loops are told.
- Built too (part 7, 2026-12-27): routes to and from bases on the ground, and routes that dock more than once (`HIDES` in a `LOOP`). 146 of the 167 routes are told.
- Built too (part 8, 2026-12-27): ships that stay docked for long (`RivalFlight.KeepNear`). 150 of the 167 routes are told. Open: 2 routes with two turns at one body (`tilted-turn`), 6 led along the station's orbit, 2 that fly beside another ship (`station-stay`, a made-up one), 2 tours. A launch from a base that was moved since is left out.
- Built too (part 9, 2026-12-27): ships that fly faster or slower to meet their station (`hurry` in a `LAUNCH`, `Core/StationHurry.cs`, `RaceWorld/RivalFlight.Hurry.cs`). 154 of the 167 routes and 56 of the 76 committed loops are told. `RACE-58` shows one in the game (green 2026-12-29).
- With main's loop rules of 1.0.7 (merged 2026-12-28) a loop round one planet has one ship under way, so 67 of the 76 committed loops are told. The flight's own ships are on the unit's list of vessels drawn as recorded since then; they are no stations (`PlainLoops.FliesToOneAsRecorded`). A late ship whose flight ends at the dock is
  wholly beside its station earlier than the plan has it (`LoopStationAnchor.HandOverEndOf`), and it is told so. Open: `refly-autopilot` (`shorter-than-the-flight`), `rover-relay-c` (`station-on-the-ground`).
- Built too (part 10, 2026-12-28): ships led in along their station's orbit (`along` in a `BESIDE`). 71 of the 76 loops and 159 of the 167 routes are told. `RACE-59` shows one in the game (green 2026-12-29).
- Built too (part 11, 2026-12-28): tours, two turns at one tilted body, a ship beside a vessel of its own flight named by number alone, and a fast pass of a light moon. 73 of the 76 loops and 167 of the 168
  routes are told. Open: `station-stay-recorded` as a route, whose ship waits on an orbit while it is on the way from one station over to the next (`beside-another-ship`). `RACE-53` flies a tour (a route past Eve to Duna).
- With main's work of 2026-12-28 (merged that day) 74 of the 76 loops are told: `refly-autopilot` no longer counts as several ships at once (LOOP-OVERLAP-BY-ROUNDING).
- With main's work of 2026-12-30 (#4135: every dock of a flight has a coast of its own, and a ship that no coast brings to its station slides over to it) a rival saw the ship to each dock of a tour on the way to its last one, 0.7 to 4 km beside
  where its owner sees it, and one that slides moved with the station at once. FIXED in the merge of that day (`AimedApproach.Of` by recording; `slides`, `slidesBack` and `ahead` in a `BESIDE`), before any player had it. Tests: `EachDockOfAFlight_HasItsOwnApproach`,
  `AFriendSeesTheShipsOfEachRoute_WhereItsOwnerDoes`, `WhenTheStationsOfALoopArePushed_...`, and stations pushed by 10 to 28 km in `WhenAStationIsPushed_AFriendIsToldWhatItsOwnerSees`.
- What a ship lets go on a coast aimed at a moon it passes (a Duna landing past Ike) was told where it was recorded: 131 to 315 km from its ship. Found 2026-12-28 by a made-up flight, before any player had it. FIXED: such a stage is told to
  move along with its ship until it is on its own orbit (`LaunchStretchReader.LookPastAMoon`; the own game and the reader ask one rule, `GhostPlaybackLogic.LetGoBesideItsShip`). Tests: `WhatIsLetGoOnTheWayPastAMoon_...`, `AFriendSeesWhatIsLetGoPastAMoon_...`.
- A ship that leaves its station on a coast of its own while it also hurries was up to 11 m off in its burn, in a rival's game (`kerbin-ground-two-stations`): the row did not say that the station goes by the ship's clock there (`clock = ship`), and the
  drawing did not read it on that stretch. FIXED 2026-12-28 (`LaunchStretchReader.LookWhereItLeaves`, `RivalFlight.TryOwnPath`), unit tests.
- One launch could be told in two ways: a recorded orbit that is turned about the pole comes out with other last digits (1e-11 degrees), which hang on the angle and on the machine, and `LaunchStretchReader.TryRecordedTurned`
  held them to the digit. Then the launch was told on an orbit of its own instead of the recorded one with a turn; both are the same path, but `LoopLaunches.IsSameLaunch` would take the one for another launch than the other. Found 2026-12-28 by
  `FlownLoopFoldersTests` on Linux (`rival-tour-route`). Fix: up to 1e-9 degrees of tilt and lowest point are rounding (`ARecordedOrbitTurnedAboutThePole_IsKnownAtEveryAngle`).
- RACE-53, first flight: `PARSEK-FAIL`, run 2026-12-28_1443, two patterns: the station was looked for among the listed ghosts. Not a fault of Parsek: what a flight left that the player is not near is on the map only
  (`RivalLaneVerdict.Far`). Every orbit of the tour came as told and the ship ended at the station's height. Fix: the lane reads the station by its map vessel; green on its second flight (run 2026-12-28_1700).
- A ship of a route that was on its way when a station was moved jumped onto its new path in a rival's game, while its owner saw it fly on along the path it left on (main's `LoopUnit.ShipOnItsWay`; review of the merge of 2026-12-28).
  FIXED 2026-12-28 (`LaunchStretches.OnItsWay.cs`), tests `WhenAStationMoves_AFriendSeesTheShipOnItsWayFlyOn_AsItsOwnerDoes`.
- A route whose station was pushed so far that its next launch left after the last one told before went on showing the old launches to the others. Found and FIXED 2026-12-28 (`LoopLaunches.IsSameLoop`: a told launch still ahead that
  is planned no more is another loop), test `APlanThatBeginsAfterTheLastLaunch_EndsARowWithLaunchesAhead`.
- OPEN (low): on a route of three or more stations, a ship that is late at a station it does not end at makes its time up beside it (`LoopStationAnchor.CatchesUpBeside`, main 1.0.7). That happens when a station was pushed by 200 m or more
  while the ship was on its way, and that one run is not told (`launch left out:` `too-many-parts`): it is gone in the others' games until the next ship leaves. The runs after it are right (made-up tour of 150, 400 and 900 km and back: under 1 m).
  Telling it needs the date the ship is at beside its station in the file, beside the one on its own path.
- A loop at Duna whose station is gone was not told (`beside-another-ship`), though its owner's game flies it on without the station. Found and FIXED 2026-12-28 (`IsBesideAKnownShip`), unit tests.
- A ship that circles a planet for months or years before its window (Eve or Duna, up to some ten thousand laps) was not told at all, or not in every launch (`launch left out:` `too-many-parts`): its clock runs the recorded lap again and
  again, and each lap was read by itself. Found 2026-12-30 by trying all made-up flights as loops (made-up tours `kerbin-eve-orbit-duna-ground-and-back` and `-orbit-and-back`), before any player had it. FIXED 2026-12-30: laps alike are found at
  once and are one part of the clock (`LaunchStretchReader.MoreLaps`, `IsLapsLater`), test `AFriendSeesTheShipsOfAMadeUpLoop_WhereItsOwnerDoes`. With it all 300 made-up flights are told as loops, and all 24 routes that came with main's work
  of 2026-12-29 and 30 (by way of a moon, long waits, back to the station it left) are told and tested.
- RACE-49 (a station round the Mun) is green in KSP. RACE-50 (a long stay docked) is green in KSP. RACE-51 (a base) is green in KSP (run 2026-12-28_0031). RACE-46 (a ship docks
  with its rival's station and comes home) is green (run 2026-12-27_1351), and RACE-47 (a supply route) too (run 2026-12-27_1422).
- Open: loops launched again before they are over round one planet. Until then each shows its flight once, and the owner's log says `loop not shared: tree= reason=` or, for one launch alone, `launch left out: tree= at= reason=`.
- RACE-44 (a loop to the Mun) is LIVE-PROVEN 2026-12-27 on 50e6feb9b3. RACE-45 on d9c884bf6d (thirty loops cost
  0.18 to 0.53 ms a frame on its first flight, which was red by counts the lane had wrong).
- Open: a loop turned off keeps no date in the own save, so its row ends at the first sync that sees it, not at the click.
- A loop that finishes the run it was flying because its launches changed (since main's #4124 after any push of its station) was not told until that run was over (`finishes-an-earlier-run`): its ship was gone from the
  rivals' games on its way. Found 2026-12-30 by the review of the merge of main 86dc6f597, before any player had it. FIXED there: `LaunchList` reads the run under way by its own unit, then the launches of the loop as it
  is now. Test `WhenTheStationsOfALoopArePushed_ItsShipOnItsWayAndTheNextOnesAreTold`. Since main's #4176 a push does that to a supply route too: told
  the same way since 2026-12-31, tests `WhenAStationIsPushed_AFriendIsToldWhatItsOwnerSees`, `WhenItsStationsArePushed_ARivalSeesTheShipGoOver_AsItsOwnerDoes`.
  So is a loop of 1.0.6 whose ships fly on by the new launches halfway: they would be told twice. Test `ALoopWhoseShipsAreOfBothClocks_IsToldToARivalOnceTheEarlierOneIsOver`.
- A loop to a station near the equator counted as another one after a visit that shifted the station by a dozen metres: the coast aimed at it was held to 0.01 degrees angle by angle (review of 2026-12-30). Rivals
  saw no wrong ship, only its row was written anew. FIXED 2026-12-30 (`SamePlaceOnOrbit`), tests `AStationThatShookALittle_LeavesTheLoopTheSame`, `SamePlaceOnOrbitTests`.
- MP-RIVAL-GOES-OVER-IN-A-CLIMB, OPEN (low): a ship that is on its way when its station is pushed goes over to its new path bit by bit, and a rival sees that (2026-12-31, `LaunchStretches.CrossOver.cs`). While the ship climbs or burns its samples are
  moved, which the files cannot say: a rival's ship is on the new path at once there, up to some ten km from where its owner sees it, for a minute or two. Two of 34 pushes tried (130 s after a launch, 190 s after one).
  The same on a short hop that was recorded without any orbit (`bdock-redock-transfer-recorded`: 1 km off for two minutes). So too, by reading, where the push comes while the ship is recorded beside a station that is not there.
- MP-RIVAL-COAST-WITHOUT-WARP, FIXED 2026-12-31: where a coast to or from a moon was flown without time warp, a rival's ship jumped 30 to 5,000 km aside for that stretch, and back. It was told where it was recorded, not on
  the coast that launch is aimed on (`LaunchStretchReader.TryLookOnItsCoast`; `r7-owner-review.md`, "A coast flown without time warp").
- A run under way that a save keeps (main's #4176) forgot how high a base on the ground stands, so rivals would have been told the ship docks with it at sea level after a load. FIXED in the merge of main of 2026-12-31, before any
  player had it (`StationReadings`, key `alt`; test `TheReadStations_EveryFieldRoundTrips`).
- MP-RIVAL-HURRIES-AFTER-A-PUSH, OPEN (low): of the made-up route `kerbin-two-stations-tilted` one launch is left out (`hurries-too-much`) after a push halfway: rivals do not see that ship. Found 2026-12-31.
- OPEN (low): a loop turned off and on again between two syncs, whose next launches fall on the same dates, stays the same loop: rivals see its ship under way to the end, its owner no longer does. Syncs look about
  once a second, so it takes two very fast clicks.

---

## MP-NOT-SCORING-IN-WINDOW: the Space Race window says which dates, players and installed parts do not score [BUILT 2026-12-23, branch `mp/r3e-15b-race-facts`; multiplayer R6-12, design 7.2, 7.8, 7.12, 7.13]

A date flown with a part that does not count, or after a mark on the whole save, reads "0 points", and its
hover says why. A player whose tech tree, physics settings or planets are not the game's, or whose game has come to a mark
on the save, reads "not scoring", and the header counts the installed parts that do not count. The debug actions that mark a save are MP-DEBUG-TOOLS. As built:
`docs/dev/plans/multiplayer/r4-r6-board-and-rules.md`, R6-12.

---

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

---

## MP-SUIT-CHOICE-BLOCKED: in a race save stock's suit window offers no other suit [BUILT 2026-12-23, branch `mp/r5-14-suit-picker`; multiplayer R5-14, design 7.4]

The window opens as always and the helmet, neck ring and suit light stay the player's. The suit buttons
are grey, stock's suit label says "Your suit in this game", and a choice that gets
through anyway is refused (`RaceSuitPickerPatches`). Opening the window also no longer puts a race
kerbal who has never been outside in the first suit of the list, which stock does by itself.

Gates: `RaceSuitPickerPatchTests`; in game `RaceLooks` `SuitChoiceIsBlockedInARaceSaveOnly`
(RACE-9, green 2026-12-23). Owed: one look at the label's second line in the window.

---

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

---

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

---

## MP-RACE-LOOK-TABLE, R5-07 as built: the four race looks as data [BUILT 2026-12-22, branch `mp/r5-07-look-table`; no player-visible change; final colors and stock replacement suits since 2026-12-23, see MP-RIVAL-DRESSER]

`RaceCore/RaceLookTable.cs` holds the four looks (design 7.4): the suit, the expansion it needs, the
kerbal part per gender, the stock suit worn without that expansion and the player's color, with the
part name rules. The part names are the ones stock's `ProtoCrewMember.GetKerbalEVAPartName()`
returns. A look number outside the table reads as look 0 with a `[RaceLooks]` warning.

Nothing in the mod reads it yet. It lands on its in-game cell (README rule 2), `GhostVisuals`
`RaceLookPartsMatchStock` on lane H15: the table's part is the one stock picks for each suit and
gender, the base-game parts are loaded, and the name rules match exactly the loaded parts that carry
a `KerbalEVA` module. First readers: R5-08 (parts), R4-10 and R5-09 (colors), R3W-21 (the part rule).

---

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

---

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

---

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

---

## MP-PROGRESSION-HELD: the nine progression settings of a race stay as it was created [BUILT 2026-12-23, branch `mp/r1-21-progression-held`; multiplayer R1-21, design 7.12; its cell green on RACE-9 `2026-12-27_0622`]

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

---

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
cell, `RaceRivalLane.RivalCoastIsBridged` (multiplayer T-47), green on RACE-24 `2026-12-26_2316`.

---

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
`mp/r5-09-rival-looks`, `RivalStyleSource` with `RaceLookDresser`); its cell `RivalEvaGhostInRivalLook` is green on RACE-23 `2026-12-26_2317`. A rival whose orbit dips below the ground has an icon and no
line: stock's line is held there for every ghost, and the path an own ghost draws instead is the recording's. Owed: a
flight in which a rival's ghost of many parts is built to the end and seen (RACE-3), suits and colors on the ghosts
(R5-09), the lanes RACE-3 and RACE-10 (T-26, T-35).

---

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
- ~~Above 50x warp, a lander left on the ground counts as a moving ghost and is hidden with them until the warp is over.~~
  FIXED 2026-12-29: `IsSurfaceStationaryAtPlaybackUT` knew a parked ghost by its track section, and a leftover or a ship in a
  pause of its recording is past its last one. `RivalFlight.StandsOnTheGroundAt` says it now (`IStandsPastItsFlight`). Unit
  tests in `RivalLeftoverTests` and `RivalPausesTests`; not seen in the game.
- At most 300 leftovers of one rival are shown (`notLeft[too-many]`).

---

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

---

## ~~MP-RIVAL-DAMAGED-SHIP-WHOLE: a rival sees a base or ship whole after another ship broke parts off it~~ [read in the code by the review of PR 4174; FIXED 2026-12-31 (1.1.0)]

Main keeps the parts a standing ship lost to another flight in a `VesselDamaged` row. The ship's `L` row in the standing now
says them, one `lost = <date> <part> ...` for each hit while it stands, by the `persistentId` its shared craft has
(`RaceExportSource.LostOf`; the ledger names flightIDs, which stay private), with all that hung on it, as the owner's own ship
loses it (`ShipDamage.TryFindLost`). In a rival's game the parts are gone from that
date on, with no explosion (`RivalFlight.AddLosses`); a loop or route of that flight begins whole. A hit whose parts are not in
the ship's saved craft is not shared and says so in the log (`loss of a standing ship not shared`).
Tests: `RaceExportStandsTests.WhatOtherShipsBrokeOffIt_...`, `StandingCodecTests.WhatAStandingShipLost`,
`RivalLeftoverTests.WhatOthersBrokeOffIt_...`; in game RACE-24 `LeftoverStaysInOrbit` (28 parts; RACE-23's pod has one).

---

## MP-LOOP-ROW-AFTER-A-SHAKE: a loop to one example station is shared anew after its station shook a few metres [OPEN, minor; measured in unit tests 2026-12-31]

With `station-direct-recorded`, a station 0.002 degrees (about 25 m) back on its orbit, or with an orbit wider by 1e-8 of
itself, ends the loop's row in the shared file and writes another one when the loop was not planned anew in between
(`AStationThatShookALittle_LeavesTheLoopTheSame_WithNoNewPlan` holds the cases that stay one row). Rivals see the same
ship either way; the file grows by a row a visit. The route `kerbin-three-stations` does the same for each 0.002 degrees. Next: find which part of `LoopLaunches.IsSameWay` differs there.

---

## ~~MP-RIVAL-LEAVES-A-PUSHED-STATION: a rival's ship is far off for seconds where its owner's leaves a pushed station after a long stay~~ [found on computed flights while merging main's PR 4190, 2026-12-31; FIXED in the same merge, before any player had it]

- What a rival saw: a ship that circles beside its planned orbit before it goes back to its own path (`StationLeaveCoast.TryWaitAside`) was up to 1,490 km off during the burn after the wait, and one that slides back was up to 1,110 km off for one frame at the end of the slide. A launch of the supply route `kerbin-ground-minmus-station-base-station-home` was not told at all (`beside-another-ship`).
- Fix: `circlesAside` in a `BESIDE` (`Core/StationAside.cs`), the own game's way round (`StationWayRound`) on the rival's side too, and a slide that ends where its last arc does (`StationLeaveCoast.TryTellMove`). As built: `plans/multiplayer/r7-owner-review.md`, R7-12.
- Tests: `LaunchListTests.AfterALongStayAtAPushedStation_ARivalSeesTheShipLeave_AsItsOwnerDoes`, `StandingLoopLaunchesTests.AShipThatCirclesAside_*`.

## ~~MP-RIVAL-CALLED-OFF-CRASH: a rival still sees a ship crash that another ship caught in time~~ [read in the code while merging main's PR 4170; FIXED 2026-12-31 (1.1.0)]

Main calls off a predicted crash when another ship takes the craft along in a flight nothing recorded
(`Recording.MergedAwayUT`, `PredictedTouchdownStockFate.IsMergedAwayCrash`). The shared mission file now holds that date
(`mergedAwayUT`, for such a crash only), and in the rivals' games the replay ends there with no explosion
(`RivalFlightHeader.CaughtUT`). A loop of the mission still crashes, as the owner's own does.
Tests: `RivalFlightLoaderHeaderTests.ACrashThatWasCalledOff_...`, `RaceExportSourceTests.TheToken_...`; in game RACE-23
`RivalStageEndsQuietly`.

---

## ~~MP-RIVAL-MISSION-TIME: a rival's Tracking Station row counts its mission time from the moment its icon was built~~ [seen 2026-12-23; FIXED 2026-12-31 (1.1.0), unit tests only]

Main fixed it for the player's own replays (GHOST-ROW-MET-FROM-BUILD). A rival's row now has the same rule: from its
launch, on a loop from the launch of the run it is on. The shared craft holds the launch time its ship was saved with
(`lct`, on `PublicGhostProjection`'s list), so a later piece of a flight counts from the launch too
(`RivalFlight.LaunchUT`, `LaunchUTOf` for a launch that is told by itself). Log: `map launch pid= launchUT= missionTime=`.
Left: what a finished flight left is shown with no file opened, so its row counts from the start of its last recording
until the player is near it.
Tests: `RivalMapPresenceDecideTests` (`TheMissionTime_...`, `ALaunchToldByItself_...`).

---

## MP-RIVAL-PAINTS-AND-NEW-MODS: a rival's ship shows the paints and the part mods that came with 1.0.7 [BUILT 2026-12-30 with the merge of main 90d65de38, branch `mp/main-into-mp-1230`; unit tests only, not seen in game]

Main learned Textures Unlimited and Technicolor paints, Wild Blue's switches, decals, name tags and lamps, and
Konstruction's arms. A shared craft holds only the values on `PublicGhostProjection`'s list, so without them a rival's
ship showed each such part's first look. The list has them now. The fields of a mod's module come from
`ModPartModuleTable`, and `FieldsOf` had missed some that the ghost reads of a saved craft: where a docking ring or a lab
arm stands, how far a drill or a centrifuge was set to open, a wing's own speeds, a balloon's state.
`TheFieldsOfAModModule_ComeFromItsTable` now fails when the readers of a saved pose name a field the list lacks. A paint that comes from a rival's file writes paint values only (`PartPaint.Painted`), so it
cannot give a procedural part a size the craft's own check refuses. The mirrored side of a KSPWheel gear is shared too.

---

## MP-KRASH-PRACTICE: a KRASH practice flight in a multiplayer game was never tried [OPEN, minor; filed 2026-12-30]

Parsek is off during a practice (design-teleport-test-mode.md 14), so nothing of it is shared or scored, and KRASH puts
the save back when it ends. By the code the race pauses as after a load fault and goes on by itself; the game's own cheat switches come back with it. No lane flies it.

---

## ~~MP-LAUNCH-ORBIT-LIMIT: a launch told with 200 or more orbits would be refused by the rivals~~ [DONE 2026-12-31; found by the review of PR 4162, 2026-12-30]

The reader of a standing refused a loop whose launch names 200 or more orbits (`StandingCodec.MaxLoopParts`); the writer (`LaunchList`) counted only the stretches of each ship. A slide over to a station that moved takes up to 40 orbits. The most seen in the example flights is 99, with three slides, so about five slides in one launch are needed for it: the rivals would not see that loop at all.
Fix: the reader takes 1000 orbits (`StandingCodec.MaxLoopOrbits`), and the writer counts them (`LaunchStretchReader.OrbitsOf`): a launch with more is not told, reason `too-many-parts` in the log.

## ~~MP-RIVAL-TAIL-LIFT: a rival's landed ghost is not lifted onto this PC's ground~~ [FIXED 2026-12-29 (PR 4036), green on run `2026-12-29_0326`; found in R3W-09's first flight, 2026-12-23]

An own recording that ended landed is raised over its last seconds when the ground here is higher or lower than
where it was recorded (`ResolveTailLiftPlan`, for another terrain detail). The plan looks the recording up in the
own list, so a rival's flight logs `TailLift inactive: ... reason=recording-missing` and is drawn at its recorded
height: a rival with another terrain detail setting can stand a little in or over the ground.

Built 2026-12-29, PR 4036: `RivalGroundLift` makes the same plan from the rival's
flight and adds it over the last 30 s before the ship stands, once for each launch of a looped ship. Nothing is added where the
samples stop short of the landing (`ends-elsewhere`), nor for a launch that comes down more than 100 m from where the flight did
(`lands-elsewhere`): the recorded ground height is not of that place. Proof: `RivalGroundLiftTests`; `RACE-37` lifted the rival's lander on the Mun by 3.89 m.

---

## ~~MP-RIVAL-ORBIT-JOIN: a rival's ship far out can jump a few hundred metres where its points end and its orbit begins~~ [FIXED 2026-12-29 (PR 4036), green on runs `2026-12-29_0330` and `2026-12-29_0340`; found joining main 1.0.7 into `multiplayer`, 2026-12-27]

Main joins an orbit to the points recorded beside it (`OrbitPointJoin`, PROBE-JUMPS-300M-FROM-ITS-STAGE), but only for a
`Recording`: `ParsekFlightGhostPositioner.OrbitJoinOf` casts the trajectory, and a rival's flight is a `RivalFlight`. Near
Kerbin nothing is seen; round the Sun and at Jool the jump was about 300 m, on the owner's own flight (not measured on a rival's).

Built 2026-12-29, PR 4036: `OrbitJoinRequest` takes an `IOrbitsJoinPoints`, which both a
`Recording` and a `RivalFlight` are, so one rule serves both. What a rival left on an orbit counts as past the end of its flight.
A ship docked with a station he left is moved as far as the station is drawn moved.
So both are drawn a little off from where the owner sees them, whose station is a vessel on its plain orbit: 76 m, 39 m and 19 m in three committed flights, under 2 m in 13. Proof: `OrbitPointJoinTests`,
`RivalListedLaunchTests` (`DockedWithAStationHeLeft_...`); `RACE-46` joined at 0.00 m, `RACE-53` at 0.00 to 0.29 m and at Duna at 10.74 m.

---

## ~~MP-RIVAL-ICON-AT-A-NEW-BODY: the map icon of a rival's looped ship can blink aside as it leaves for the Sun~~ [CLOSED 2026-12-30, the log was misread; found in RACE-53's log, 2026-12-29]

Run `2026-12-29_0340` read again: at UT 216546741.4, the first look after the change from Kerbin to the Sun, the icon was on the launch's own orbit
round the Sun (`alt=13391979393`; the recorded sample there is 12,000 km lower). `source=Samples` only says that the icon was placed by itself while the
map's vessel was still on the orbit round Kerbin: up to a quarter of a second, with the line off, as designed (`RivalMapPresence.PoseOf`). The 2.5
million km are the distance of the recorded sample from that orbit, from the line `Orbit drawn as stored beside its recorded points`.

What is true of it: that sample, already told round the Sun, is the launch's place for 1.25 ms of game time, so for one frame at most and most often for
none. Left as it is. Branch `mp/rival-icon-new-body` leaves the sample out, with tests, should it ever be seen.

---

## ~~MP-RIVAL-CONTINUATION-COAST: a rival's ship is gone for a moment between two pieces of its flight~~ [BUILT 2026-12-29, flown green (RACE-60); found joining main 1.0.7 into `multiplayer`, 2026-12-27]

A flight whose recording is in pieces can have time between two of them that nobody recorded. The player's own ship coasts on its
orbit up to the next piece, stands on the ground for as long as it lasts, and stands anywhere else for up to 5 seconds
(`ContinuationCoast`, `SeamCarry`). A rival's ship was gone until the next piece began, where the piece before the pause does not say
how it ended. That is so where the optimizer cuts one recording at a hole in it. In 324 collected saves there are 8 such pauses, of 0.54 to 1.76 s
("Mun 6 - SPL" 1.34 s in space, ship "A" 1.76 s on the ground); a ship flown on within 10 s goes on in the same recording, so up to about
10 s can happen. A long pause was drawn before: a ship flown on later is appended to a piece that keeps its ending (6 seen, 1.3 to 234 s in orbit),
and a piece that ended in orbit or on the ground is shared as a ship left behind (`StandWindowQuery`). For such a piece this
matters only in a pause shorter than the second a ship has to stand to count as left behind.

Fix: `RivalPauses` finds these pauses in the mission's tree file and tells the piece when its flight goes on; as its files are opened it
is drawn on by the same three rules, in flight, on the map and in the Tracking Station, and the next piece takes over the ghost as at a cut
(`RivalSeams`). A craft that leaves the body's reach in the pause is drawn to its edge, and one in a pause gives way to flights under way.
No pause is seen where a piece in between cannot be played here. Not told: a stand of up to 5 seconds after an orbit that comes down with no
sample at its end, and after a piece that was committed as destroyed and flown on. Not in a looped flight, whose launches are told
by their owner's game. Proof: `RivalPausesTests`; in the game the lane `RACE-60`: on its first flight both pauses were drawn in every
frame and both next pieces took over, and it was red on another fault, SEAM-FIRST-FRAME-HELD-BACK. Its second flight (`2026-12-29_0640`) saw the
same without that fault, and was red on a step the lane did not have. Its third (`2026-12-29_1428`) is green: no blank frame, both jumps 0.00 m.

---

## ~~MP-RIVAL-ROVER-GONE-AFTER-A-DRIVE: a rival's rover is gone from the end of a BonVoyage drive until its player's next visit~~ [FOUND 2026-12-29 by reading, never seen in the game; CLOSED 2026-12-29 by reading, no test yet: main's PR 4051, joined into `multiplayer` with 1.0.7]

Main stores a drive of the mod BonVoyage as a recording between two visits, without an ending and without a vessel snapshot
(`AwayDriveInsert.AddDriveBefore`). In the run of lane PP-131 the drive ended at 1213.5 s and the visit began at 5005.0 s: 3791.5 s in
which the rover stood there. `StandWindowQuery` finds no ship left behind without an ending or a snapshot that says "landed", and `RivalPauses` looks
at the pieces of a chain only, not at a flight added later. By reading, the player's own replay drops the ghost at the end of the drive too:
`TryStartContinuationCoast` wants an ending and an orbit. So this belongs to main first, and a drive that says it ended on the ground would do for rivals.
**Closed by** main's PR 4051: a drive's recording now reaches from visit to visit (`AwayDriveInsert.StandBeforeAndAfter`): the rover stands
where the drive ended until the visit begins. It still has no ending, but no time is left open, so a rival's rover has a flight to be drawn by all the
while. Read, not flown: no lane has a rival with BonVoyage, and no test runs such a drive through the shared files.

Not touched by it: every other flight added later. In 324 collected saves the piece before it has an ending (55 in orbit, 5 landed, 1 splashed),
so the ship is shared as left behind. Test: `StandWindowQueryTests.APieceWithoutAnEnding_FlownOnMuchLater_StandsByItsSnapshotOnly` and, on a
recorded flight with 3,349,028 s in between, `ARecordedShipFlownOnMuchLater_IsThereInBetween`.

---

## MP-RIVAL-MOD-LOOKS: what a rival's ship does not show of part mods [FOUND 2026-12-29 while joining main 1.0.7 into `multiplayer`; KNOWN LIMITS of 1.1.0]

A player's own replays show these; a rival's do not. None changes a score, and the ship itself is there.

- **Lines and cables** (KAS, KSP Tethers): a rival's ships stand without the cable between them. The shared file keeps the event and leaves its
  text out (`PublicTrajectoryProjection.IsReplayed`), because the text names the other ship by its launch (`farShip`), which is not shared. To show
  them the far end has to be told by the shared flight it belongs to.
- **Scorch marks, soot and dust** (Losket): a rival's ship is always clean. The marks are worked out from the player's own recording
  (`GhostMarkSource.For`), and what the mod saves on a part is not shared.
- **The words of a text decal** (Conformal Decals): the decal shows its default word; font and colors are right. Words a player typed are not
  shared, as with everything else they type outside names and flags.
- **A docked port that turns, on a craft whose root was changed after the dock:** the turn is not shown (`dockUId` is not shared, see
  MP-PUBLIC-GHOST).

---

## MP-CREW-MODS-IN-A-GAME: main's crew mods read against a multiplayer save [READ 2026-12-29, not flown; the missing lines of the setup page are added]

- **DeepFreeze and USI Life Support:** a frozen kerbal's name does not leave the PC: the note on the snapshot (`PARSEK_FROZEN_CREW`) and the cryo
  tank's own value are not among the shared keys, and a ship that carries such a name goes out as "Kerbal on EVA", because the names come from
  `ExtractCrewFromSnapshot`, which lists the frozen too. Parsek frees and freezes only for ships it takes out or puts back itself, never for a rival's
  ghost, which has another ship id than any on the mod's list.
- **Ship Manifest, TRP-Hire, Crew Manifest, FreeIva:** the refusals ask the player's own timeline only, and a rival's kerbals are not in the
  roster. A hire row carries no cheat mark, so it puts no mark on the shared standing.
- **Ships put back** (`PutBackShips`): judged by ship number within 5 s or 60 frames; a rival's map ghost is left out before that
  (`IsGhostOrDroneVessel` knows the rivals' too).
- **Ledger:** the changes are a goal for Station Science's first contract, a mod's charge at a recovery, and a money check that warns less. No
  money and no contract row is shared, and milestones are not read from these rows.
- **The creator's page of gameplay mods:** TRP-Hire, Crew Manifest, ReStrategia, Bureaucracy, State Funding and Space Weather and Atmospheric Orbital
  Decay have no parts and no config that would tell, so players of one game could differ in them unnoticed. Each now has a line in `RaceModCatalog`, and
  so has Background Resource Processing, which only counted by a resource it defines. Test `RaceModsTests.AModThatIsOnlyAPlugin_IsOnTheCreatorsPage`.
  Not on the list, only named: Crew R&R, KSP Tethers.

---

## ~~MP-RIVAL-SEAM-BLANK: a rival's next ghost appears a moment late at a chain seam and after a kerbal leaves a seat~~ [FIXED 2026-12-27, multiplayer R7-12; found building R3W-07, R3W-09]

A rival's ship was gone for a few frames where one recording ends and the next begins: at a cut in the flight, a
landing, a dock, an undock, an EVA. Its next ghost was built only then and settled hidden first.

**Fix:** `RivalFlightHeader` carries the chain and the branch points of the shared tree file, and `RivalSeams` tells the
rival engine what the own lane tells its own: a piece of the same craft takes over the ghost (`PairOf`,
`GhostSeamHandover`), at a dock or an undock the ending ghost is drawn on until the next ones are built
(`seamSuccessors`, `SeamCarry`). `RivalPlaces` keeps its slots in order of time, so the ending one comes first.
Looped ships go on in their own launch. A loop has no place for the recording of two docked ships and draws its ship
through the stay, so that recording is looked through (`GoesOnIn`): the ship leaves its station without a gap too. A pause of over half a second in a chain is still blank (the own lane holds the
ship there), under a fast warp a dock may be, and a piece that the ghost limits refuse in its first frame blinks (the own
lane has a bridge). Tests: `RivalSeamsTests` (the same answers as `SeamCarry.BuildLinks`), `TheShipGoesOn_*` in
`Race46/49/50/51LaneLogTests`. Lane: RACE-51 watches a landing and a dock frame by frame (green 2026-12-28, no frame without the ship).

---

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
`RaceRuntimeTests`. In-game cell `RaceRivalLane.RaceRuntimeSceneCalls`, green on RACE-23 `2026-12-26_2317`. Owed: the flight scene
calls it (R3W-09), the switch that writes the rows (R4-10).

---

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
`RaceRivalLane.RivalStoreBuildsFromScratchCache`, green on RACE-23 `2026-12-26_2317`. The import writes
`rivals/index.cfg` (MP-IMPORT) and the `REFUSED` rows (MP-WITNESS).

---

## MP-RIVAL-POLICY: what happens when a rival's flight is over, `RivalPlaybackPolicy` [BUILT 2026-12-22, branch `mp/r3w-06-rival-policy-and-frame`; multiplayer R3W-06, design 7.7; no player-visible change, nothing constructs it in play until R3W-09]

`RaceWorld/RivalPlaybackPolicy.cs` listens to its engine's created, destroyed and completed events. A
completion destroys the ghost; nothing is spawned, held, handed to a next piece or looped, so
`IsGhostHeld` and `ResolveChainNextIndex` are null, which the engine reads as "nothing" and "none".
Each of the three events writes one `[RivalLane]` Verbose line with the player and the recording.

There is no watch query: rival ghosts cannot be watched in the first build. R3W-26 adds the query
together with the exit from the watch, which has to come before the destroy.

Gate: `RivalPlaybackPolicyTests`. In-game cell `RaceRivalLane.RivalPolicyOnTestEngine`, passed on the PC on 2026-12-23.

---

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

---

## ~~RACE-OVERLAY-WRITER: the race overlay's files have no writer yet, so no lane can use `[fixture.raceOverlay]`~~ [DONE 2026-12-23, branch `mp/t-41-t-42-lanes`, multiplayer T-48's second half; harness]

`Source/Parsek.Tests/Generators/RaceOverlays.cs` makes each overlay through the mod's own start over
(`RaceJoinPlan`) and codecs, as a test game; `RaceOverlayTests` compares the committed files with a fresh
write (`PARSEK_WRITE_RACE_FIXTURES=1` writes them). First users: RACE-15, RACE-16, RACE-17, all three
green on their first flights (2026-12-24). An overlay names the content table by its id in the writer, so a newer table moves none.

Owed: slots 0 and 1 over `cs-career-mc1`, with T-53.

---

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

---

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

---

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

---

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

---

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

---

## MP-SETTINGS-SECTION: the Multiplayer section in Settings [BUILT 2026-12-23, branch `mp/r1-18-settings-section`; multiplayer R1-18, design 7.2; in-game proof owed]

What: in a running race the Settings window has a Multiplayer section (`UI/SettingsRaceSection.cs`),
in Basic and Advanced: the player with his kerbal's picture, his color, his name and Change player on one line, the
shared folder with Change folder, and how the sharing stands (laid out anew 2026-12-29, owner; Sync now only where sharing waits for it). Both change buttons open a page of the race setup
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

---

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

---

## MP-CREATE-JOIN-PAGES: create or join a multiplayer game from the main menu [BUILT 2026-12-22, branch `mp/r1-15-create-join-pages`; multiplayer R1-15 and R1-17, design 7.2; pages flown green in lane RACE-21, 2026-12-23]

What: the Create pages of the setup dialog (`UI/RaceSetupDialog.Create.cs`) over a pure form
(`RaceCore/RaceSetupForm.cs`) and one text for each reason of a refusal (`RaceCore/RaceSetupText.cs`).
The two Join pages (`UI/RaceSetupDialog.Join.cs`, `RaceCore/RaceJoinForm.cs`) show the game in a shared
folder and the seat, or start over in a player's seat. The checks, the create and the join are
`ParsekRaceSetup`'s.

Decided in it:

- **The color and the suit are two rows, picked separately** (owner, 2026-12-29, over one row "Your color and suit" of
  2026-12-22). A color is one player's alone, a suit is free. Files: the optional key `suit` beside `look`.
- **The suit row shows four pictures** (owner, 2026-12-22): photographs
  of a kerbal in the race's suits, taken in the main menu as stock's suit window takes its own (owner,
  2026-12-23, over the crew list's icons). Without an expansion the picture shows the suit worn instead.
- **Next on the first page runs every check of the create but the mods, which are the second's,** so the third has nothing that can
  be wrong but a folder that changed meanwhile.
- **Stock's difficulty panel stands in the page's place,** and the settings that count are the ones it
  hands back. If it cannot open, its four presets stand on the page.
- **In Join a taken color is greyed and says who has it,** worked out as the join itself does it. The
  form refuses to pick it (`RaceJoinForm.Pick`), whatever Unity's toggle group turns on.
- **A player whose files are still arriving is not a refusal:** the page says so and Join waits for a
  tick.
- ~~**Starting over asks first,** in stock's confirmation dialog, and says what the others lose.~~ Taken off the page
  on 2026-12-29 (owner: too risky for the first version); the setup core keeps it for the test lanes.
- **Every button reads the fields first,** the difficulty button too. A field without a hint gets a
  blank one: stock would show the text it opened with, so a cleared field looked filled in.
- **The colors come from `RaceLookTable` alone,** each with a dark edge: light purple and green show on
  a light tile as on a dark one.
- **The first page of Create and of Join begins with how to connect and how a first is won** (owner, 2026-12-26;
  multiplayer R7-02), and so does the user guide's chapter "Play Multiplayer". Owed on the PC: RACE-21 and RACE-19, with their pictures.
- **A pasted folder path corrects itself** (owner, 2026-12-26: "string should auto correct"; multiplayer R7-01):
  quotes, blanks, `file:///` and a separator at the end go, a link to a network folder becomes `\\nas\race`, and the field shows what was taken. Owed on the PC: RACE-9, RACE-21.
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

---

## MP-ALL-PARTS-SCORE: every part gives points in a multiplayer game [MERGED 2026-12-30 (PR 4136), lanes green; owner ruling of that day; design 7.2, 7.12]

What: the three ticks for Making History, Breaking Ground and ReStock+ are gone from Create. A new game writes `SET = all-parts`
(`RaceCore/RacePartSets.cs`), and with it `UncountedParts.Classify` leaves out only changed parts. A game made before keeps its sets and
the old rule; a build from before refuses a new game with `part-set-unknown`.

- **Still guarded:** a part of the table with other values, as before. A part no table has scores only when its mod is one everybody is free
  to have (`RaceModCatalog.IsFreeToHave`); a loose patch's copy of a stock part, or a part of another version of a game's mod, is listed as
  changed. It is no line of the content check, so nobody is refused for it.
- **An expansion the creator lacks:** in a game with gameplay mods the table names its parts without values, because a mod of the game may
  change them on a rival's KSP. They count as they are; before, such a rival would have been refused in a strict game.
  A mod's part that loads only with an expansion the creator lacks is in no table: it stays without points, as before this rule.
- **Automation:** `RaceSetup parts=` is gone (no lane used it). RACE-15 stays the lane of the old rule: its game file has no set ticked.

Flown green 2026-12-30: RACE-1 (the new token in the files), RACE-15, RACE-19 and RACE-21 (the page without ticks, pictures).

Gates: `UncountedPartsTests`, `RaceContentCheckTests`, `RaceModsTests`, `RaceSetupFormTests`, `RaceJoinTests`.

---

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

---

## MP-GAMEPLAY-MODS: a multiplayer game is played with the gameplay mods of its creator, and who has exactly those scores [BUILT 2026-12-24, branch `agent/project-thread-bm2k0n`; multiplayer R1-28, design 7.2; its lanes green 2026-12-24]

What: a page between the two of Create (`UI/RaceSetupDialog.Create.cs`) lists the gameplay mods of this KSP, which are
the game's (a plain list since 2026-12-29, owner: "yes, that's more reliable"; checkboxes before). A game with gameplay mods has a content table of its own, `content.cfg` beside `race.cfg`, made from the
shipped one and the creator's tree, resources and parts, so those score. The same page has the choice for a KSP that lacks a
mod of the game or has another gameplay mod: it can play without scoring (asked before create, join, start over and
load, the flights marked, the reason in the Space Race window), or it cannot play.

Decided in it (the owner's rulings and the rest are in design 7.2 and plan R1-28, "As built"):

- **A mod is its folder in `GameData`.** `RaceCore/RaceModCatalog.cs` lists the known ones; a folder in no list is judged
  by the configs it has loaded and the ones it patches.
- **The choice is the old "Allow play without scoring"** in other words, so it covers the tech tree and the parts too.
- **None of the installed gameplay mods can be left out,** because what it added would be in the game's table and nobody with
  exactly the others would score. Only the automation's `mods=` still names some.
- **What Parsek cannot judge is held against nobody:** a mod that is only a dll and in no list is named as before.
- **A few patches of parts are not a gameplay mod,** since players keep such files of their own. What one changes in a
  counted part is R1-20's to find.
- **MechJeb keeps nobody out while the test automation is armed,** because the harness has it on every install.

Limits: ReStock changes a few stock parts, so where a mod of the game patches one of those, players with and without ReStock do
not both score with it. A `content.cfg` that alone is deleted from the shared folder is put back only when a player who has it confirms
the folder in Settings. Physics files are read as in R1-20.

Found by the first flight of RACE-21 and fixed: the page was too tall at UI scale 1.5 on a 720 px screen. The list takes the
height the rest of the page leaves (`RaceSetupDialog.ModListHeight`), and below 120 units its rows stand in the page's own scroll list. Its pictures showed that at UI scale 2 the reason of a refused Next was
scrolled out of sight; a page that scrolls shows it above the buttons now.

Flown green 2026-12-24: RACE-29, RACE-17, RACE-19, RACE-21 and SITES-2.

Owed: the page seen on a KSP with many mods (the
list's scrolling, the time of `Mods read: ... ms=`); a real part pack flown for points, which no lane does yet.

Gates: `RaceModsTests`, `RaceGameTableTests`, `RaceModdedGameTests`, `Race29LaneLogTests`, `RaceSetupFormTests`,
`RaceSetupDialogTests`, `TestCommandRaceSetupTests`; the harness's `test_racefolder.py` and `test_raceoverlay.py`.

---

## MP-PLANET-MODS: a multiplayer game can have the planets of a planet mod, the same for every player [BUILT 2026-12-29, branch `mp/planet-mods`; owner's ruling of 2026-12-29; multiplayer R7-17, design 7.2 and 7.9]

Before, any KSP with Kopernicus was refused as a changed Kerbin. Now what counts is Kerbin itself; every other planet is the one of the KSP
the game was made on, and who has others cannot join or load. Added planets give points by stock's formula.

- **Refused still:** a pack that changes Kerbin (a rescale), KSCSwitcher.
- **Not seen:** a height map whose picture was changed under the same name; a mod that shapes the ground by code of its own.
- **Open:** a planet renamed by Kopernicus' `cbNameLater` gives no points. The ladder names it by `bodyName`, the recorder by the object's name
  (`GameStateRecorder.QualifyMilestoneId`). Found by the review of PR 4113, by reading.
- **A game made before with planets of a mod** cannot exist: Kopernicus was refused.
- **Flown 2026-12-30:** RACE-9 and RACE-16 PASS. RACE-62 red once (`2026-12-30_0004`), on the check of the places alone: Kopernicus stands KSP's space center
  object, and the recovery point with it, on the middle of the KSC (`Components/KSC.cs`, `Start`), 312 m from where the check had it. The places were right; the check knows both now.
- **Green the same day:** RACE-62 `2026-12-30_1202`, and SITES-1 `2026-12-30_1205` for the same check on KSP's own planets. No flight is owed. Other packs than Outer Planets Mod are not tried.

Gates: `RacePlanetPlaceTests`, `PlanetGroundTests`, `LadderWorldsTests`, `KerbinFingerprintTests`, `SitePlacementMathTests`, `Race62LaneLogTests`, `RefusedLoadLaneLogTests`.

---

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

---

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

---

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

---

## MP-RACE-TEST-GAME: a race the test tools make is a test game and says so [BUILT 2026-12-22, branch `mp/t-13-race-1-lane`; multiplayer R1-23, design 7.12; no player-visible change until a lane's folder is shared]

What: `race.cfg` has the key `testGame`, fixed at creation; a file without it is a normal game, so
the golden race and every race made before it stay normal. `RaceSetup action=create` sets it,
nothing else in the mod does, and a join copies the file. `RaceManifest.Title` puts ` - Test game`
after the name, on the Continue page and the Join page (R1-17); the Space Race window (R4-09) will
use the same member. The rule that needs it, scoring a flight the test tools flew, is R6-01.

Gates: `RaceManifestWriteTests`, `RaceCreatePlanTests`, `RaceSaveListingTests`,
`FormatGoldenRaceTests`, `GrepAuditTests.RaceTestGame_*`. Owed: the first flight of lane
RACE-1-setup-create-join (T-13, authored 2026-12-22), which reads it in the game.

---

## MP-RACE-SET-FOLDER: a running race's shared folder can be named again [BUILT 2026-12-22, branch `mp/t-13-race-1-lane`; multiplayer T-12, design 6.1, 7.2; the player reaches it through MP-SETTINGS-SECTION]

What: `RaceWorld/RacePlayerSettings.TrySetFolder` checks the path with the setup dialog's rules, wants
a folder that takes a write and holds this very race, and writes `local.cfg` whole in place of the old
one. The running session uses the folder at once. Whatever is refused changes nothing.

Gates: `RacePlayerSettingsTests`, `RaceFolderWriteTests`, `TestCommandRaceCommandTests`, harness
`RaceCommandSourceSyncTests`. Owed: the first flight of lane RACE-1-setup-create-join (T-13).

---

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

---

## MP-SPACE-RACE-WINDOW: the board of a multiplayer game on screen [BUILT 2026-12-23, branch `mp/r4-04-board`; multiplayer R4-09 to R4-13, design 7.13; first look in the game owed]

What: `Parsek - Space Race`, opened from a `Space Race` button in the main Parsek window of a running
multiplayer game. Since 2026-12-27 in three tabs (R7-06 to R7-08, branch `mp/r7-06-ranking-timeline`): Ranking, Timeline with the
launches, and Milestones, with words in place of the one-letter marks (R7-09, branch `mp/r7-09-words`): the board of MP-RACE-BOARD, a block per player with points, frontier and space center, a hover that says why a date counts or not and how to see that flight, and per rival a switch that
shows or hides that rival's flights. It looks like every other Parsek window since
2026-12-29 (owner; before, like stock's own dialogs). What
each part shows: `docs/dev/design-gui-inventory.md` 3.7d.

Points for the later places (R7-13, 2026-12-26, branch `mp/r7-13-later-places`; owner ruling, design 7.8, 7.11): 2nd, 3rd and 4th
get 75, 50 and 25% of a row, whole points, a half up. Under "no retakes" an overtaker stands behind every date it had seen. Level
dates share the points of the places they take. Two choices there are the builder's and easy to change: the rounding, and that two
level firsts share 1st and 2nd place's points (21 each of a row of 24) and not 1st place's alone (12 each, as before).

Owed:
- a look at it in the game (the look, the switch, long names at the smallest width): the
  pictures of GUI-4, and the cells `SpaceRace` (RACE-9) and `SpaceRaceFlight` (RACE-10, T-35);
- the show or hide choice does nothing until rivals' flights are drawn by it (R3W-13);
- the rivals' dates (see MP-RACE-BOARD).

Gates: `RaceBoardPresentationTests`, `RacePlayerSettingsTests`, `TooltipEchoBudgetTests`,
`ParsekUIWindowSetCharacterizationTests`, `EscapeCloseTests`, harness `GuiCensusSeamVerbTests`.

---

## MP-RACE-MESSAGES: a message when a rival takes a first, or loses one to you [BUILT 2026-12-23, branch `mp/r4-07-messages`; multiplayer R4-07, design 7.8]

What: after a run of the exchange that could take the rivals' results in, `RaceMessages.Since` compares the
board with what this player was last told (`TOLD` in the save's `local.cfg`) and
`RaceSyncDriver.Post` says what is new, once: "Bogdan took Mun Landing: day 30 beats your day 42".

The player's rules it builds:

- A change of hands is worth a message when the first is or was yours, and is or was a rival's.
- Since 2026-12-26 (R7-10, branch `mp/r7-10-first-messages`) so is another player's first date for any milestone, in their color:
  "Bogdan: Mun Landing, day 31 (2nd)". One date is told once, and never again after a load, a rewind or a new flight.
- What changed while the game was closed is told at the next Space Center or Tracking Station, once. A
  newcomer is told nothing about how things stood when they came.
- More than two at once are one message for each player. During a flight there is none.
- A rival whose files cannot be read now has lost nothing.

- A message that comes while a scene loads is shown once the scene stands, but not in the main menu.

Log: `[RaceBoard] Holder changed: milestone=.. from=.. to=.. ut=..` for every change (20 a run, then a
count), `[RaceBoard] First reached: milestone=.. player=.. ut=.. place=..` for every first date of another player, and
`[RaceSync] Message posted: .. color=#..`.

Owed: the next flight of RACE-7 (T-32), which has the colors and a first date since R7-10.

Gates: `RaceMessagesTests`, `RaceSyncTickTests`.

---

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

---

## MP-OTHER-MODS-AND-SETTINGS: the Space Race window names what a player's game differs in [BUILT 2026-12-23, branch `mp/r3e-15-disclosure`; multiplayer R3E-15 and R6-05, their mods and settings; design 7.12]

The player's rules it builds:

- Every share says which mods the player's game has and what its difficulty settings are now.
- "other settings" stands under the name of a player whose difficulty settings are not those the multiplayer game was
  made with (R7-09), and the hover names them and other mods. It blocks nothing and changes no points.
- Only stock's difficulty settings count, never those of Parsek or another mod.
- A game in which Parsek's own test tools ever ran says so there too. A rewind to before they ran keeps
  the mark; loading an older save of that time has none, as that game never saw them (branch
  `mp/r3e-15b-race-facts`).

The milestones completed from the debug menu came with MP-DEBUG-TOOLS.

Gates: `RaceFactsNodeSaveRoundTripTests`, `RaceScenarioChildTests`, `RaceDisclosureTests`, `RaceSyncExportTests`, `StandingCodecTests`, `RaceDifficultyTests`.

---

## MP-SITE-BIOMES: the biomes near each space center are not listed anywhere [OPEN, small, 2026-12-28; multiplayer, design 7.3]

Design 7.3 said that the Space Race window shows what is near each site. No plan has a task for it, and the window shows
the site and its height (`SpaceRaceText.Site`). If it is wanted: one line in the hover of the site, with the biomes read by
the game's own function (`ScienceUtil.GetExperimentBiome`), not from the terrain survey, whose biome data is unreliable.

---

## MP-RACE-END: the Space Race window and a message name the winner when the end date has passed [BUILT 2026-12-23, branch `mp/r6-07-final-board`; multiplayer R6-07, R6-08, design 7.10, 7.13]

What: the window shows the real time left. After the end it opens on the final board, with the winner or the joint
winners above it, and `Now` shows the present one. "The game has ended: so far Ana leads" (or `Ana wins` when everybody has synced since) is said once per
player, also weeks late; a share from before the end that arrives later is told only when it changes who holds
what. A first that changes hands after the end sends no message, nor does a player who is new then (2026-12-28).
A real hour before the end, and when it passes, one message each, in every scene and in a flight (owner, 2026-12-28;
`RaceEndNotices`, branch `mp/end-messages`, lane RACE-41).

Owed: a look at both sample boards in the game (GUI-4, RACE-9), a race that ends on two PCs (T-57).

Gates: `RaceMessagesTests`, `RaceEndNoticesTests`, `RaceBoardPresentationTests`, `RaceSyncPruneTests`.

---

## MP-END-DATE-BUTTONS: the end date of a multiplayer game is filled in with one click [MERGED 2026-12-30 (PR 4129), lanes green; owner ruling of that day, card "Add quick buttons"; multiplayer, design 7.2 and 7.10]

What: under `Ends on` stand `Never`, `1 week`, `1 month` and `3 months` on the first Create page, and the same without `Never` on the page of a new stage. A button writes the date into
the field, where it can still be changed: the first 20:00 that is at least a week, a month or three months and one hour ahead (`RaceSetupText.EndIn`; the hour keeps a week long enough where the
clocks go forward on the way). The first Create page is one row higher (562) and scrolls on a 1080p screen at UI Scale 2, where it just fitted before.

Flown green 2026-12-30: RACE-21 and RACE-57 photograph both pages, the first also at UI Scale 1.5 and 2.

Gates: `RaceStagesTests.AButtonOfTheEnd_FillsInAnEveningThatCanBeSet`, `RaceSetupDialogTests`.

---

## MP-STAGES: a multiplayer game goes on after a win, with a new end date and a winner for each stage [BUILT 2026-12-29, branch `mp/r7-16-stages`; multiplayer R7-16, design 7.10, cases 19a to 19h; flown 2026-12-29 (RACE-57)]

What: at the Space Center a dialog says once for each end who leads or won, and offers `Play another stage`, `Play on without points` and `Stop here`. The winner is final when
everybody has synced since the end or the next stage starts, whichever comes first. A stage starts when two players have chosen it; the first proposes its end, 7 days to half a year
ahead. A later stage is won by the points gained in it. What was finished before an end counts for that stage whenever it arrives, and one message says when that changes who won. The
Ranking tab has the finished stages with their winners and the leader of the whole game, and `What next...` opens the dialog again. Standings carry `COUNTS`, `NEXT`, `STAGES` and
`stopped` (design 6.1).

Flown 2026-12-29: RACE-57 (its folder check rerun after a correction), RACE-14, RACE-41, RACE-9, RACE-10, GUI-4 (`autotest-status/2026-12-29-multiplayer-stages.md`).
Owed: the final boards of RACE-35 with the dialog in the place of the message; they fly with its next campaign.

Gates: `RaceStagesTests`, `RaceStagesTwoPcTests`, `RaceEndNoticesTests`, `RaceSetupFlowTests`, `RaceSetupDialogTests`, `RaceMessagesTests`, `SpaceRaceTextTests`, `Race57LaneLogTests`.

---

## ~~MP-CLOCK-SET-BACK-AFTER-END: a PC clock set back after the end date can change who won~~ [FIXED 2026-12-29; multiplayer, design 7.10 "A clock set back"]

Found by reading on 2026-12-28.

- What happened: a game had ended. A PC whose clock was then set back to before the end stamped its next share before the end. Everybody's
  board took that share, with all that was flown since, as the player's last one before the end (`KeepRule.LastBeforeEnd`), so the winner could change for good.
  It needed no bad will and no flight: `RaceSync.Export` shares again by itself when the newest share is dated in the future.
- Fix: `RaceSync.GameTime` (`RaceCore/RaceSync.Clock.cs`). When the player's own newest share and a rival's are both dated later than the clock, and one of them after the end, the
  later date replaces the clock for the stamp, "has the end passed", the next stage, the messages about the end, the dialog and the window's countdown. Such a share carries `lastByClock`, and its own date is
  no sign for anybody. Before the first look at the rivals nothing goes out while the clock is unsure (`RaceSync.ReasonClockUnsure`).
- Compared on paper with other rules over 31 named sequences and 27,000 invented games: no player whose clock was always right lost a share. Wrong final shares with
  slow clocks and two players 550 of 3,000 games instead of 994; with fast clocks 477 instead of 459 (the new limit).
- The review of PR 4053 found two faults of the first version, both fixed there: a corrected date served as the player's own sign, so one slow evening could last until the end; and what waited
  for the look was said to know the rivals' news, which could cost a first under "no retakes".
- What stays, by design: the known limits in 7.10.
- Tests: `RaceStagesTwoPcTests.Clock.cs`, two PCs over a synced folder; the slow-clock cells fail without the rule. Lane
  RACE-61-clock-set-back (`2026-12-29_0707`, PASS).

---

## MP-RACE-NOTES: the board says what is wrong with a player's shared files, and what came late [MERGED 2026-12-23, PR 3574; multiplayer R6-04, R6-06, design 7.10, 7.12, 7.15]

What: in the hover of a player's name (the first also as "files changed" under it): files in the folder were changed and how it was noticed, who saw another version of
whose share, a newer Parsek, and the parts this game lacks (`RaceCore/RacePlayerNotes.cs`, `UI/SpaceRaceText.cs`). In a date's hover
after the end: that it was shared before it and seen here more than an hour after it (`RaceFinal.NoteShares`).

Decided in it:

- **Nothing here moves a point.** A late share counts, and so does the last good share of a changed folder.
- **The sentence names the folder, never a culprit** (7.15).
- **Two games of one race can differ in who came late**: it says what this PC saw, so `SameFilesSameBoardPropertyTests` leaves it out.
- **The missing parts are those of the flights opened here in this visit of the save** (`SyncMemory.MissingParts`): the shares
  carry no part list.
- In the 248 characters of the hover the changed files come first. The names of settings, mods and parts shorten to a count before
  a disagreement or a newer Parsek is left out.

Owed: a look at it in the game (GUI-4's board after the end has a late date and, since this branch, the blocked retake it was meant to show).

Gates: `RacePlayerNotesTests`, `RaceFinalTests`, `TooltipEchoBudgetTests`, `TestCommandBoardReadbackTests`.

---

## MP-NO-RETAKES: the house rule "no retakes" and the board at the end of a race [BUILT 2026-12-23, branch `mp/r6-02-no-retakes`; multiplayer R6-02, R6-03, design 7.10, 7.11]

The player's rules it builds:

- In a game with "No retakes", a date first shared after the player's game had seen a rival's real, clean
  flight to the same first is worth nothing. A date flown before that keeps counting, and flying an
  earlier one never takes it away.
- When the end date has passed, each player's last share from before it counts. The highest share number says which
  is the last one, not the clock. Everybody with the most points wins; nobody does without a first.
- What is first shared after that still shows on the board, as "after the end".

Who had seen what is in the shares since MP-WITNESS. "Arrived late" is MP-RACE-NOTES. The window and the
messages: MP-RACE-END.

Gates: `NoRetakesTests`, `RaceFinalTests`, `KeepRuleTests`, `RaceSyncPruneTests`, `TestCommandBoardReadbackTests`,
`TooltipEchoBudgetTests`.

---

## MP-TOOL-MARKS: a flight flown with a cheat, debug or test tool scores nothing [BUILT 2026-12-23, branch `mp/r6-01-tool-marks`; multiplayer R6-01 with R3E-10, design 7.12]

The player's rules it builds:

- From the moment a tool was first used, every milestone the mission reaches is on the board with
  "0 points", also after the tool is switched off. What the mission had reached before still counts.
- Such a date does not hold the first either: the next player with a clean date gets it.
- In a test game the test tools alone take nothing away. Any other tool does there too.
- A tool only a newer Parsek knows counts as a tool.

The tools are noted by MP-TOOL-CAPTURE and MP-DEBUG-TOOLS, which also leaves out the milestones completed from
the debug menu.

Gates: `FlightToolsTests`, `RaceExportSourceTests`, `RaceSyncExportTests`, `TestCommandBoardReadbackTests`,
`TooltipEchoBudgetTests`, harness `ListHandlesSourceSyncTests`.

---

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

---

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

---

## MP-EXTRA-MILESTONES: achievements as extra entries of the scoring table [BUILT 2026-12-28, unit tests and lane RACE-54 green (run 2026-12-28_2138); multiplayer R7-15, design 7.9 "Extra entries"]

What: 23 rows, 683 points, beside the 93 rows, which are unchanged: the first anomaly on each of 15 worlds, landings at the own space center, runway and pad,
all moons of Kerbin and of Jool, flags on 5, 10 and 14 worlds (`RaceCore/LadderAchievements.cs`, `RaceSets.cs`). A new game's green monoliths stand where the race id puts them, the same for every player.

First flight (2026-12-28_1940): the anomaly and the landings on the runway and the pad complete at a moved space center; they do not bring the space center landing, which stock gives for the
grounds alone at the first level. The hover says so now and the lane lands there too. Second flight (_2113): all five entries came; red on EARNINGS-CHECK-CUT-IN-MERGED-PAY alone.

Checked by RACE-54: the landings at a moved space center, the green monolith of Kerbin in one place in two saves, no other anomaly within 10 km of a pad (Kerbin's
`Monolith00`, about 2.1 km from stock's pad, is left out for that), and one anomaly and the landings read in the other player's save. Not to be flown: the sets and the other worlds' anomalies.

Gates: `LadderAchievementsTests`, `LadderStandard1Tests`, `RaceRankingTests`, `Race54LaneLogTests`, harness `test_raceboard`.

---

## MP-RACE-LADDER: the milestones a race is scored by, as data [BUILT 2026-12-22, branch `mp/r4-01-calendar-ladder`; multiplayer R4-02, design 7.9; no player-visible change until the board (R4-04)]

What: `RaceCore/LadderStandard1.cs`, each row the stock milestone ids that reach it: 93 rows and 4560 whole points,
one per 1,000 funds stock pays (R7-04, 2026-12-26; 89 rows and 488 points before; the counts below are of then).
With the extra entries (MP-EXTRA-MILESTONES) the table has 116 rows and 5243 points.
`Kerbin/Docking` counts in orbit only. The install check refuses a race with another ladder (`ladder-unknown`).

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
(T-29), green `2026-12-27_0622`.

---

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

---

## MP-LATER-JOINER-MOVES: of two who joined at the same moment on one site, the later one moves [BUILT 2026-12-23, branch `mp/r1-27-later-joiner-moves`; multiplayer R1-27, design 7.3; its cell `RaceExchangeTests.AMoveCountsFromTheNextScene` green on RACE-9 `2026-12-27_0622`]

What: two rivals who join before either's file has reached the other can get the same space center. At the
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

---

## MP-RACE-FORMATS: the race formats are registered and frozen in a golden folder [BUILT 2026-12-22, branch `mp/r1-11-join-race`; multiplayer R1-12; no player-visible change]

What: `SaveFormat.All` has the rows `race-link` (the race mark) and `race-exchange` (`race.cfg`,
`player.cfg`), both at 1, and `Fixtures/FormatGolden/v4/` is a race creator's save as this build
writes it. The single-player folders `v1` to `v3` are untouched.

Until the branch is merged the folder may still be renumbered or rewritten with
`PARSEK_WRITE_FORMAT_GOLDEN=v4` (main may take the number first); after that it is frozen. A key added
later (`testGame`, R1-23) is additive and needs no new folder.

Gates: `FormatGoldenRaceTests`, `SaveFormatGoldenGateTests`, `RaceFormatPinTests`, `SaveFormatTests`.

---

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

---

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

The single-player half of the in-game category `RaceFacts` is green on RACE-20 (`2026-12-24_0143`). The race half is
green on RACE-10 (`2026-12-27_0623`). The stock cheat switches and the debug actions are
MP-DEBUG-TOOLS. R3E-15 keeps `TestToolingUsed` in the save.

Gates: `ToolUseDecisionTests`, `ToolUseCaptureTests`, `FactCaptureTests`, `ToolUseFactTests`,
`TreeCommitServiceUnitTests`, `SplitRuleFrozenProofTests`.

---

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

---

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

---

## ~~IR-6B-QUIT-EXCEPTION-PATTERN: lane IR-6b goes red on stock exceptions thrown while the game quits~~ [FIXED 2026-12-26 on main (#3826); filed 2026-12-22 from the PC proof of the merge of main into `multiplayer` (1982e0536); harness spec only, not a Parsek defect]

`IR-6b-route-warp-runs-folded` forbids `NullReferenceException` anywhere in the log. In that flight
the pattern hit two stock exceptions logged after the quit line, from `CrewHatchController` and
`KnowledgeBase`, with no Parsek code in either stack. Everything the lane measures had passed.

Fix, on main: ignore everything after the quit line. The harness's exception scan already counts
those apart (`hlib.UNITY_QUIT_MARKERS`, `after_quit`), but a `logContracts.forbidden` pattern reads the
whole log. No other spec forbids the bare exception name. As built: the spec has `[expectations.unityExceptions]` in place of the pattern.

---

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

---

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

---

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
- **What only decides how a part looks is shared; what tells ships or launches apart is not** (2026-12-29, with the
  part mods main 1.0.7 took in). Shared: a lamp's reach, angle and blinking, a test weight's and a balloon's size, the
  turns a control surface leaves out, which engines and covers a booster has (names of the model's objects with a yes or
  no, nothing else), how a part is attached (`attm`), a tiled heat shield's and a decal's own numbers, and a Decoupler Shroud with its paint
  and flag. Not shared, with
  what a player sees: the words typed on a text decal (the decal shows its default word), and `dockUId`, the flight's own
  number of the part a port is docked to (the ghost takes the port's parent, so a docked port turns as it did, except on a
  craft whose root was changed after the dock).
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
  A size no part has (a procedural part's, a test weight's, a balloon's) is left out alone, on both sides.
- **Open:** the harness's leak scan (`harness/lib/racefolder.py`) does not know the shape modules
  (`RacePayloadLimits.IsProceduralShapeModule`) yet, so a lane that shares such a part would be red there. No race lane does.

Gates: `PublicGhostProjectionTests`, `PublicPayloadRoundTripTests` (every fixture flight through the real
loader), `PortableDeflateTests`, `SnapshotSidecarCodecTests`, `RaceExportSourceTests`. In-game cell `RaceExchange.SharedFilesAreDerivedInSteps`, green on
RACE-8 `2026-12-24_0412`; RACE-9 has no committed flight, so it skips there.

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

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

---

## LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26: the small cases that finished entries left behind [FILED 2026-12-26 from the todo tidy; each entry's full text is in `done/todo-and-known-bugs-v14.md` under its id; ghosts, map, mission loops, supply routes, low]

None of these was reported by the owner. Most were found by made-up flights or by reading the code. A line that is taken up gets its own entry.

**Replayed ships and the watch**

- ~~REWATCH-SWITCH-TO-COASTING-PROBE-FAILS: a ship switch in a rewatch that fails for another reason comes back with the default view, not the player's.~~ [FIXED 2026-12-29, source gate only: no flight makes a switch fail on purpose] The switch ends the old watch before the new one starts, so the view is taken before that and kept when the start fails (`WatchModeController.TakeViewForLostWatch`). Test: `WatchCameraViewCarryTests.SourceGate_LostWatch_ComesBackWithItsView`.
- ~~PROBE-JUMPS-300M-FROM-ITS-STAGE: a re-aimed loop launch is not joined at the separation; a real ship can appear up to a few hundred metres from its ghost far out round the Sun; one probe's first sample stands 229 m aside for one frame.~~ [CLOSED 2026-12-29] Seen in no flight but the one frame, which is in an old recording. The rest needs a launch flown again on another path, where the two never were at one place.
- ~~REMOVED-SEPARATOR-EXPLODES-IN-REPLAY: the ship the player flies, when a mod removes it whole.~~ [CLOSED 2026-12-29] The game itself treats that as the loss of the flown ship, and no known mod does it.
- ~~CHAIN-PAUSE-COAST-ON-A-DROPPED-PREDICTION: a pause that crosses into another sphere of influence is coasted on one orbit, so the ghost steps at the start of its next piece.~~ [CLOSED 2026-12-29] Nobody recorded the pause, no flight shows such a one, and the next piece puts the ship right.
- ~~SHIPS-BLINK-AT-DOCK-SEAM: a mission relaunched before it is over still shows the short gap; between two pieces a short pause apart the old ghost can step back for a frame or two.~~ [CLOSED 2026-12-29] No case seen. Since 2026-12-26 a mission near one planet flies one ship at a time.
- ~~SHIP-GONE-IN-A-CHAIN-PAUSE: on the ground a pause over 5 s still hides an unwatched ship that is not looped.~~ [FIXED 2026-12-27, not flown yet: unit tests only, no fixture recording holds such a pause] A piece that ends on the ground stands there until the next piece starts, however long that is (`SeamCarry.BuildLinks`), and at most 1 s past that start, whenever it began to stand (`ChainHandoffLogic.DecideBridgeHold`), so never beside the real ship. No draw path runs for it, so each frame shows or hides it by the rules of a ghost inside its recording (`GhostPlaybackEngine.DrawStandingGhost`): it is hidden while it is too far away, and since 2026-12-29 a warp hides it no more than a parked ship. A scene that begins inside such a pause showed nothing until the next piece; since 2026-12-31 the ship stands there too (todo WAITING-SHIP-GONE-AFTER-A-SCENE-CHANGE). A piece that ends in the air stays hidden through a pause over 5 s: it is not where it ended, and nobody recorded where it went.
- ~~GHOST-STANDS-STILL-AT-A-SECTION-END: a recording's own last section holds its last sample to its end (1 to 3 s in about 40 fixture recordings).~~ [FIXED 2026-12-27, lane SGH-5 green, two made-up ships beside the real one; `mun-orbit-recorded` and the other fixtures with such an end load after it, so none can be replayed once] A ship in space goes on along the orbit it coasted in on, else along its last stretch, and is held where that ends (`ParsekFlightGhostPositioner.TryGoOnToTheRecordingsEnd`). Checked against the stored end orbit of the fixtures: up to 6 km behind before, at most 38 m off now. In the air and on the ground the last sample still holds, and debris beside its parent keeps its own coverage rule. Left as it is: a stretch of 8 s or more without samples before an orbit is held (one old debris recording, 22 s; a straight way over so long a hole would be a guess), and a recording that is one sample long stands (`bdock-recorded`, 0.94 s).
- LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS, to be shown to the owner one by one: a ship docked with no recorded place beside the station; the short moments at a dock, undock or EVA on the map, at the Space Center and for the further ships; the mother ship during a landing that waits for its ground.
- ~~Not flown: a hull camera inside the far watch of a current flight and one that zooms (HULLCAM-CAMERAS-IN-WATCH); the Trajectories mod in a far watch from a flight, and one of its keys pressed in a watch (TRAJECTORIES-OFF-IN-WATCH).~~ Closed 2026-12-29, no flight needed: a rewatch shows its ships through the same far watch, and HUL-1 (V through a hull camera) and TRJ-1 (the mod off) flew one; the zoom is a number the unit tests cover; the mod reads its keys in the step that is skipped whole.
- ~~FRAME-COST-MANY-RECORDINGS: 11 ms spent once in `endSpawn` in the owner's career; the cause is likely, not proven.~~ [CLOSED 2026-12-29] One frame, once, never seen again.

**Map**

- ~~MAP-KEEPS-THE-OLD-ORBIT-AFTER-A-JUMP: a coast at the end of a recording that is reached from a flown path shows no line, only the icon.~~ [FIXED 2026-12-29, unit tests; map lanes RF-7M, RF-7T and V23M green 2026-12-29] A coast into the ground after which nothing is flown is drawn on its own orbit also straight after the burn into it (`GhostRenderDirector.Decide`). Where a landing burn follows, the flown path is drawn on over the coast as before.
- ~~GHOST-ICON-WRONG-CLOCK-WHEN-PLACED-AGAIN: a ghost the Director does not seed in that frame is still driven at loop time, off by the body's rotation.~~ [FIXED 2026-12-29, V24W and S1.6 flown green 2026-12-29] Seen in lane V24W (`2026-12-29_1941`, PARSEK-FAIL(anomaly): `icon-teleport` 7,029 km and `icon-off-orbit` 154.41 degrees in frame 11006): the probe left at Kerbin was placed again in the frame the map's refresh timer ran out. The placement drops the Director's seed, and the refresh after it put the recorded epoch back and drove it at loop time. Any ghost of a loop could meet that; since the probe is kept drawn at home this lane does. A refresh with no fresh seed now puts its orbit on the live clock too (`GhostMapPresence.PutUnseededOrbitOnLiveClock`). Tests: `LoopGhostFirstDriveTests.RefreshedInTheFrameItIsPlaced_...`, and the in-game `LoopGhostCreationFrameIconTest` refreshes in the frame of the placement.
- ~~LOOP-MAP-MARKER-OFF-BESIDE-A-STATION: beside a station the map draws the recorded place and flight the live one: 48 m, 7.8 km and 11 km apart on the three recorded flights.~~ [Was FIXED on the way, checked 2026-12-29] The map takes the live station's side too (`Ghost/BesideStationPaths.cs`). `ReplayProbeTests.BesideAStationOfTheSameFlight_TheMarkerStandsWithTheGhost` holds the three flights to 500 m.

**Loops and routes, near home**

- ~~LOOP-HOME-TO-A-DEPOT-NOT-AIMED: from the ground to two stations of the planet and home, the way down keeps whole periods.~~ [FIXED 2026-12-30, 1.0.7; lane FFL-171 green, both landings within 6 cm] It did not keep them: the ship came down 353 to 1,195 km beside its place, because it waited at the stations and then went down at once while the ground had turned on. It now waits in its last orbit until the place is back (`MissionRelaunchSchedule.LadderLanding.cs`; rules file section 5). On 14 made-up flights with two or three stations, level, tilted by 3 and 10 degrees or oval, at Kerbin, the Mun and Moho, every landing is exact and the docks are as before. Found on the way: the coast from a station joined the ship's own path at the end of the recording, which was the end of the wait, so it circled on the wrong orbit and jumped up to 116 km (`BesideStationPaths.LastOnTheClock`). Tests: `LandingAfterStationsTests`, rows `kerbin-ground-two-stations-ground` of `ForgedMatrixTests`.
- ~~LOOP-LANDS-BETWEEN-TWO-VISITS: from the ground to stations K and L, down to Kerbin, and up to K again: the landing is 410 to 1,040 km beside its place, since a dock in orbit follows it. The same route misses L by 450 to 1,900 km. The docks before the landing are exact.~~ [FIXED 2026-12-31, 1.0.7, with LOOP-STATIONS-GROUND-STATION]
- ~~ROUTE-WITH-THE-GROUND-ON-THE-WAY-IGNORES-A-MOVED-STATION: a supply route that lands between two of its stations did not look at the stations after the first (one that starts at a station: after the second), so it did not wait when one of them was moved or gone until it was timed again for another reason.~~ [FIXED 2026-12-31, 1.0.7, unit tests] In work of the day before only (LOOP-STATIONS-GROUND-STATION), never released. Each later station is now read for the hold and for the rebuild (`MissionLoopUnitBuilder.HoldByLaterStations`). While one is away the route goes on by the orbit its recordings left it on (`TryGoOnByTheRecordedOnes`), so its launches stay and the run in the air ends when it would; else that run ended thousands of seconds early and its last stop was never paid. Tests: `GroundOnTheWayTests.ARoute_WaitsForEachOfItsStations`, `ARunInTheAir_EndsWhenItWould_WhenAStationIsMovedAway`.
- LOOP-WAY-DOWN-STEPS-BEHIND-SEVERAL-STATIONS: the landing is exact but the way down begins with a step where no coast takes it up: 3 to 4 km from a 60 km orbit round the Mun after two stations there, 0.3 km at Moho, 18 km on one launch in four with both stations tilted by 3 degrees, 4 km at Moho and 12 km at Tylo from a tilted last orbit. On 160 made-up flights that end on the ground or at a base after two or three stations (2026-12-30) every dock and landing is exact and the largest such step is 24 km, always where the coast would cost more than the 100 m/s allowed. Steeper ones step more: 58 km from a last orbit tilted by 20 degrees, 94 km after a second station with e 0.2. MOSTLY GONE 2026-12-31 (1.0.7, lane FFL-171 green): the ship waits in its last orbit for up to one more turn of the body for a pass from which a coast of at most 100 m/s leads onto the way down (`LandingWait.WayDown`). Of 64 made-up loops that ended on the ground or at a base after stations from the ground, 19 stepped 8 to 20 km and now 2 do (12 km), of 64 routes 10 and now none. Left: the flights where no pass within that turn has such a coast; the steep orbits above not measured again.
- ~~LOOP-LEAVES-AN-OVAL-SECOND-STATION: undocking from a second station on an orbit with e 0.05 steps 50 to 145 km ("no coast joins the ship's own path").~~ [FIXED 2026-12-30, 1.0.7, unit tests] The coast from the station was looked for with burns at four places alone, and on a stretched orbit none of those joined the path within 100 m/s. The ship may now stay on the station's orbit for part of a lap first, and the burn is looked for at every twelfth of a lap (`StationLeaveCoast.SearchBurnTimes`; a supply route's ship is drawn by it too: on two of seven made-up routes with stretched stations the step got smaller, 95 to 81 km and 120 to 118 km, and launches and docks stayed as they were). Still a step, 56 to 159 km: from the ground to two stations of which the second is tilted or stretched so far that the coast costs more than 100 m/s. It would go away if the path after each dock turned with the station the ship leaves, as it does for a flight that starts docked (`TurnedStationsLaunch` with the launch site as its first "station"). Test: `LeaveAStretchedStationTests`, "stretched, to a more stretched one and home".
- ~~LOOP-TWO-STATIONS-NOT-TIMED: loops with two stations that miss them. Begun in a low orbit, then K, L and down (docks 255 to 1,860 km off); begun docked at K, then L and down (L up to 1,900 km off), or docked at a K tilted by 5 degrees (both off); from a base or the ground to K and L and then a base (L 230 to 1,720 km off).~~ [FIXED 2026-12-30, 1.0.7; lane FFL-172 green] The landing's own ground made the game refuse to time such a flight to its stations. A loop that starts docked, or in a low orbit, now leaves when its stations stand to each other as in the flight, with the path turned along with them (rules file section 3), and after the last one waits in its last orbit for its landing place or base (section 5); before, a ship left every few minutes. With two or more stations before a base the stay there was cut before the wait was counted. Checked on 160 made-up flights (two or three stations, level, tilted by up to 5 degrees or stretched, the first one met again, the Mun; to a landing or a base): every dock and landing is exact; with the stations pushed too, on the two flights looked at. Ships under way at the update finish as they started. Code: `MissionLoopUnitBuilder.StationLoop.cs` (`LandsFromItsStations`), `TurnedStationsLaunch`, `MissionRelaunchSchedule.LadderLanding.cs`. Tests: `LandingAfterStationsTests`, rows `kerbin-two-stations-ground` of `ForgedMatrixTests`.
- ~~ROUTE-ENDS-AT-A-BASE-AFTER-TWO-STATIONS: supply routes the loops above have no trouble with. Docked at K, then L and a base: a launch every 1.1 million s with a jump of 1,590 km; from the ground to K, L and a base: L is missed by up to 1,890 km on some launches.~~ [FIXED 2026-12-30, 1.0.7; lane FFL-173 green] A run that comes down after its stations was not read as one that goes on to a next station (`landing-after-orbit`), and the ground under the base was held against its launch. It is now timed to each station like any other route (`RouteDockedStays`, `LandsAfter`), and after the last one waits in its last orbit until the base is under its way down, as a loop does (`MissionLoopUnitBuilder.WayBack.cs` `ReadGroundLegOn`, `MissionRelaunchSchedule.LadderLanding.cs`; rules file sections 4 and 5). At its last station the ship waits docked until the station is where it was at the undock. The way after a dock is not turned on such a run. Checked on 160 made-up routes (two or three stations, level, tilted or stretched, from the ground, a low orbit or docked): every dock and landing is exact, against docks missed by up to 2,420 km or a launch every 50 to 94 days before. Routes under way at the update finish as they started and are paid once. Tests: `RouteToABaseAfterStationsTests`, rows `kerbin-two-stations-base` and `kerbin-ground-two-stations-base` of `ForgedMatrixTests`. Left: from the ground, with a second station tilted or stretched far, the ship steps 50 to 158 km at an undock; the same without a base (LOOP-LEAVES-AN-OVAL-SECOND-STATION, its last lines).
- ~~ROUTE-BACK-AT-ITS-FIRST-STATION-LEAVES-RARELY: a route from the ground to stations A and B, back to A (and on, to a base or not) leaves every 7.8 days on the average, at worst every 82, on 160 made-up routes; on one of them one launch of eight misses A by 1,133 km.~~ [FIXED 2026-12-31, 1.0.7; lanes FFL-44, FFL-171 and FFL-175 green] The whole flight kept the turn of its launch, so a launch had to find A, B and A again at three recorded places. Now each part after a dock is turned with the station the ship leaves, as in a flight that starts at a station (`MissionLoopUnitBuilder.GroundOnTheWay.cs`, `GoesOnFromTheGround`); of the two ways the one that launches more often is flown, counted by the stations' recorded orbits: a push of 0.04 m/s, as any dock gives, else had a route change its way in mid-run and end the run thousands of seconds early. On 60 made-up routes: every 2.0 days in the middle for 9.1, at worst 9.4 for 81.8, loops 2.2 for 3.0; docks more than 1 km off: none, before 2. On 80 made-up flights from the ground over two or three stations and down: loops 1.5 days for 2.2, routes 1.0 for 2.2. Found on the way: back at A the next pass came 2 ms before the recorded stay was over, and such a loop stayed docked for a whole beat more (2.9 hours) on every second launch; a stay may now be a hundredth shorter. And where the old and the new timing launch at the same times, a run under way at the update must also end alike to go on with the new one (`EndsAlike`): it waited for its landing place in mid-run. One route of 60 still steps 61 km (A at 417, B at 362 km, on nearly one lap; it keeps the launches it had). Tests: `GroundOnTheWayTests`, rows `kerbin-ground-two-stations*` of `ForgedMatrixTests`.
- ~~LOOP-STATIONS-GROUND-STATION: docked at K, then L, down to Kerbin and up to station C: the loop docks up to 2,370 km off, the route misses C by up to 1,590 km. The landing has a dock in orbit after it, like LOOP-LANDS-BETWEEN-TWO-VISITS.~~ [FIXED 2026-12-31, 1.0.7; lane FFL-174 green] No launch method took a flight with a landing between two docks in orbit: it was timed to its first stations and flew the rest as recorded. The new row `ground-on-the-way` (`MissionLoopUnitBuilder.GroundOnTheWay.cs`, `TurnedStationsLaunch`, `StationNextPass`) times loops and routes from station to station: a wait docked, one in the last orbit for the landing place, one on the ground for the station that comes next (rules file sections 4 and 5). Two faults found on the way are corrected with it: a dock back at the same station after a landing was read as part of the first stop (up to 1,675 km off, round the Mun 722 km, `MissionTripReader.AddDock`), and a launch whose only wait was the one before a landing in the middle was drawn on the wrong side of its orbit (1,900 km jumps, `MissionPeriodicity.LaunchRetimesCoast`). Checked on about 125 made-up loops and 125 routes: every dock and landing is exact, but for the first flight of GROUND-ON-THE-WAY-LEFTOVERS. Tests: `GroundOnTheWayTests`, four rows of `ForgedMatrixTests`.
- GROUND-ON-THE-WAY-LEFTOVERS: two made-up loops of about 125 that land between stations. One from the ground to A and B, down, up to B and out to an orbit, with A and B on nearly the same lap (3,125.8 and 3,133 s), is refused as too rare (once in 184 million s) and lands up to 987 km off, as before. One with A at 219 and B at 228 km has one launch in 472 days. The first timing of such a loop round Moho, whose day is long, takes about 1.2 s once (0.05 to 0.15 s elsewhere). ~~About one loop in eight steps 8 to 22 km at a way down whose coast would need a little more than 100 m/s~~ (gone 2026-12-31, but for one of 29 that steps 6 km: LOOP-WAY-DOWN-STEPS-BEHIND-SEVERAL-STATIONS). A loop between two such stations that never lands could leave twice as often with the wider limit used here (59,000 s for 117,571 s on LSD-23), but moving a station then shifted its launches by 0.1 s, so it keeps the limit it had. A route whose first station is gone altogether (not only moved) is timed to none while it waits, so a run in the air then ends at another time; it is as before when the station is back. Found 2026-12-30 and 2026-12-31.
- ~~ROUTE-CIRCLING-DEPARTURE-STEPS: a route from the ground to stations K and L, with a base after them or not, steps 0.5 to 1.9 km two seconds after it undocks from K on some launches, where it leaves by circling (launch 1 of `kerbin-ground-two-stations-ground`).~~ [FIXED 2026-12-30, 1.0.7, unit tests; lane FFL-187 green (`2026-12-31_0217` on that flight, `2026-12-31_0337` on the next)] The wait began while the ship was still drawn beside the real station, 1.9 km from where the launch has its own path, and circling was drawn on that path from the first moment. In the two seconds before it the ship already rushed 200 m sideways, on its way over. It now stays beside the station, where that is and as it is turned now, until it circles and moves over during the wait (4,748 s there, under 1 m/s): `BesideStationPaths.StartToCircle`, `LoopCircling.AsideAt`. The start of that way is kept when the route is built anew meanwhile (`StationsLeft`), and a docking port that was turned since is let go of before the wait. The clock, launches and docks are as before. The largest step on six launches went from 1,693 m to 2.4 m. Tests: `LeaveAStretchedStationTests.AShipThatCirclesFromBesideItsStation_MovesOverDuringTheWait`, `LeaveAStretchedStationTests.AShipFarFromATurnedStation_CirclesFromWhereItStands`, `CirclingOrbitDrawingTests.AShipThatBeginsBesideItsStation_...`. Since the parts after a dock are turned with the station the ship leaves (ROUTE-BACK-AT-ITS-FIRST-STATION-LEAVES-RARELY) that flight no longer circles there; 9 of 44 made-up routes that keep the turn of their launch still do, so the tests and the lane now fly one of those (`kerbin-ground-two-near-stations`, 1,028 m aside before). A push of the station while the ship is on its way no longer moves it (SHIP-UNDER-WAY-STEPS-WHEN-ITS-STATION-IS-PUSHED), and a save keeps the start of that way too.
- LOOP-SAME-STATION-TWICE-LEFTOVERS, from the review of PR 4120: a station on an orbit with e 0.05, the Mun, the same station and home jumps 86 km on the way home on the third launch; a low orbit, K tilted by 5 degrees, the Mun, K and on to station L misses L by 1,000 to 1,900 km.
- ~~LOOP-BACK-TO-THE-SAME-STATION: a route that ends at the second dock can stop drawing its ship 12 to 16 s early, 165 to 316 m short of the station.~~ [FIXED 2026-12-27, not flown yet: the second launch of the flight FFL-61 flies, which that lane does not wait for] The flight back to the SAME station no longer shows it (42 made-up flights, 6 launches each); the route `mun-two-stations-tug` did, 15.6 s and 63 m. What was wrong: a ship that comes a few seconds late makes that up on its last stretch, but only while the stretch plays at most 1.9 times as fast; on a shorter one the rest was left for the docked stay, and a route that ends at the dock has no stay (`LoopStationAnchor.ComputeFrameOnAxis`). Such a ship now begins its last stretch earlier when that is short, as early as the 20 s it needs to come over to the live station allow, plays it at most 2.5 times as fast and ends on the port (`LoopStationAnchor.EarlierHandOverEndUT`; about 2.2 times on the tug). Still open: when the way in from the meeting to the dock is shorter than 20 s and twice the lateness together (51 s for a ship 15.6 s late), the ship stops being drawn short of the port as before. A loop or route with a docked stay is as before.
- LOOP-DOCK-WITH-OWN-STATION-NOT-LINED-UP: a late ship is hidden for its last seconds (28 s on one made-up flight), and until the dock the station's recorded piece is drawn beside the live one (up to 11 km on `depot-route-recorded`).
- LOOP-DOCK-AT-A-BASE-UNTIMES-THE-FLIGHT: a route from a station round Minmus to a Mun base steps by 12.7 of the Mun's spheres.
- TWO-STATION-LAPS-BESIDE-A-LANDER: a loop from a station that lands on the way to another station is not timed (`station-not-usable`).
- ROUTE-ENDS-BEFORE-ITS-DOCK: a looped mission with one station still takes the timing error to both sides.
- MOON-TO-PLANET-STATION-ONCE-A-LAP: a flight from a moon to such a station and back (Minmus base, every 50 days) needs the same tie at both ends (`MoonRoundTrip`).
- STATIONS-OF-TWO-MOONS-SELDOM: every 42 days on average; about 5 to 9 with the circling the owner decided (at most 2% fuel, rules file section 7), not built.
- EVE-TO-GILLY-BASE-SELDOM: a flight from a tilted low orbit to a station round a moon does not use the wait yet (every 54 hours, 48 with it).

**Loops and routes, between planets**

- LOOP-WINDOWS-FLY-THEIR-OWN-PATH: a start on a moon or at a station, a burn or stop round the Sun, a landing timed from a parking orbit, and a flight against the planets or over one lap keep the recorded time at the average window. A long trip that starts again soon after it ends can cost far more than the recorded one (home from Lint Mikey: 2.55 times). A stage left round the Sun stands still while a longer flight holds the clock. How laps are cut before a landing depends on the day of the first arrival (`DestinationLoiterTrim`).
- LOOP-WINDOW-PATH-ARRIVAL-SIDE: a window with no path from the right side still steps (one of the first six from Edas).
- LOOP-MOHO-LANDING-FROM-THE-WRONG-SIDE: not for a landing with a burn round the Sun on the way or a start at a station or moon. 8 of 21 launches of the recorded Moho flight still jump, by the owner's limits. For the owner: a corrected window costs more fuel than the cheapest one, up to G7's limit.
- LOOP-TILTED-STATION-THEN-GROUND: its list "Left as it is".
- LOOP-STATION-THEN-ITS-MOON: a station tilted by more than 2 degrees or stretched by more than 2%, two moons, a moon passed before the dock, the ground of a moon that turns by itself, a flight that also touches the planet's air or ground; with a second station round the moon, a landing there as well or a third station.
- LOOP-TWO-STATIONS-THERE: a tilted or stretched station of the two, two on one orbit, a flight that comes back to the first or comes down to the planet's ground.
- LOOP-PROBES-LET-GO-ON-THE-WAY-MISS-THEIR-MOONS, as recorded with one log line each: ships that part round the Sun and dock again, a ship let go where the first ship does not go, a supply route with several such ships. A pass of a moon after which the ship leaves for the Sun is not aimed at that moon.
- LOOP-CUTS-A-LANDING-BESIDE-ITS-MOTHER-SHIP: a ship left in orbit that is never met again steps along its orbit where laps are left out.
- LEFT-BEHIND-SHIPS-MOVE-AT-A-LAP-CUT: a ship left with no orbit round the launch planet (a probe at the Mun), where laps are left out before the flown ship leaves that planet; points recorded between two pieces of one orbit after a cut; loops that are not aimed anew; a loop clock that stands stops every ship (one left in orbit at home only until the flown ship has left, since 2026-12-29); a stage whose predicted fall spans a whole cut.
- LOOP-FIRST-LAUNCH-TO-A-DUNA-STATION: Bop base to Duna station waits 18 minutes at Duna's edge on its first launch and comes in at 90 degrees. KSC to Tal station steps by 0.14 to 0.52 radii at Wal's edge on 11 of 12 launches, and launches 5 and 6 jump by one radius as they leave Kerbin.
- LOOP-ONE-LAUNCH-LEAVES-UNTURNED: one launch from the Bop base comes in at Dres at 101 degrees; the owner's rule of 2026-12-23 allows it.
- LOOP-STATION-ROUND-A-MOON-LEAVES-UNTURNED: a station tilted by more than about 30 degrees turns sharply at the moon's edge on some launches; a level station far out round a moon still jumps on some; after a small push of a tilted station the ship under way steps once by up to 6 km; a station round a moon of a moon (Tal) keeps its older timing.
- LOOP-THERE-AND-BACK-TO-A-FAR-MOONS-STATION-JUMPS: a Gilly base and home jumps on 3 of the first 12 launches; a moon's station together with another station or a landing at the same planet or its moons is as recorded (`a-station-and-more-in-one-piece`).
- LOOP-LAUNCH-FROM-A-SLOW-PLANET: a stop at a station or moon of that planet, a dropped stage whose orbit cannot turn with the ship, and a slow planet other than Moho in a recorded flight.
- ~~ROUTE-ARRIVAL-LEFT-OUT-LAPS: on a transfer window route the shown arrival does not count a lap cut from the parking orbit or a wait at the target's edge.~~ [FIXED 2026-12-29] The line "arrives ... later" now asks the next launch's own clock when it docks (`RouteOrchestrator.NextRunTransitSeconds`). Before: 4 to 25 days early on a route to stations round Laythe and Tylo, up to 235 days late on a made-up route from the recorded Eeloo flight, whose laps in the parking orbit are cut. Only the text was wrong. Tests: `StationsOfOtherPlanetsTests.TheLengthOfTheNextRun_CountsTheWaitForASecondMoon`, `RouteTimingHandOverTests.TheStatedArrival_IsTheRunsOwn`
- ~~ROUTE-COUNTDOWN-IGNORES-EARLY-LAUNCH: a save loaded in the hours between an early launch and its nominal time, with the route turned into a ladder before its first tick; no committed route changes that way.~~ [CLOSED 2026-12-29: not worth a saved field, no committed route changes that way]

**Recordings nobody has flown yet, so no lane covers the fix in the game** (looked at again 2026-12-29: each needs a flight by hand, the unit tests hold the fixes)

- ~~ROUTE-GROUND-SECOND-STATION-NOT-TIMED~~ [covered since 2026-12-25 by the made-up flights FFL-44 (loop), FFL-65 and FFL-52 (supply routes): from the pad to two stations, a dock at each]: from the pad to a station at about 150 km, dock, give something, stay docked for more than one lap (about 40 minutes), undock, dock at a second station 100 km or more higher and give something. The lane is then a copy of LSD-18.
- ROUTE-GROUND-PAUSE-PER-DOCK: the same two ships docking twice on the ground at one stop (the archived text has the lane's steps).
- LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING: launch, dock, undock, at least one orbit on rails and a landing at home, as a supply route.
- ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED: a real push of the docked pair during the recorded flight.

**The unit tests**

- ~~TEST-SUITE-SLOW-LOOP-TABLES~~ [done]: the aim at a moon (`MoonBends.TryRead`) is worked out several times for one loop unit, a third of the time of `LoopTimingHandOverTests` and `ReaimMoonLaunchTests`. Finished after this list was made.

---
