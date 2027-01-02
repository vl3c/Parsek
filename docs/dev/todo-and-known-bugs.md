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
- `done/todo-and-known-bugs-v15.md`: the 1.0.7 work (loops, routes, ships after a rewind, mods), 2026-12-26 on. Archived 2027-01-01 and 2027-01-02.

An entry that is only partly done stays here with what is left, and its full text is in the volume it names. Small cases left by finished entries are collected at the end, under LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26 and LEFTOVERS-OF-FINISHED-ENTRIES-2027-01-01.

---

## ~~SHIPS-PUT-BACK-INTO-WRECKAGE-AND-KERBALS: wreckage and standing kerbals were no obstacle for a ship that comes back on the ground, and a kerbal who comes back was hardly checked~~ [FOUND 2027-01-02 by listing every place that makes a real ship; spawning, medium; FIXED 2027-01-02, unit tests; read in the code, no flight showed it; ten lanes flown green, SPO-1 and EX-2 owe a re-flight]

- Owner, 2027-01-02: "we have to prevent any risk of overlapping vessels on launch and explosions etc." His rule of 2026-12-29 stands: a ship comes back exactly where it stood, and only when something stands in that very place is it put down beside it.
- F1, should: wreckage or a kerbal in the very place moves the ship beside it. Was: `SpawnCollisionDetector.ShouldSkipVesselType` left Debris and EVA out everywhere, so a lander was put into a wreck or onto a kerbal. Now they count for a surface return (loaded by their colliders, not loaded by their saved parts), at the place and in the search beside it. Only the ground they cover keeps the ship away, not the 15 m between root parts, or a field of wreckage would push it far off. Orbit spawns, flags, asteroids, map ghosts, the flight's own layout and the ship it stood on are as before; a ship that ends touching wreckage notes it like any ship it stands on.
- In flight the live vessels alone are asked. The flight state's list is from the last save and still has the kerbal who has boarded since.
- F2, should: a kerbal who ended standing is checked like a ship. Was: not at all at the Space Center, and in flight only against loaded ships. Now both ask for him too. His own ship stays no obstacle, but by its launch guid: a later launch of the same craft has the same pid and was taken for it.
- F2b, should: what stands on a launch site is cleared before a ship is built there. Was: stock looks for the site's name in `landedAt` (`ShipConstruction.FindVesselsLandedAt`), which can be blank for a kerbal or a ship put back from a snapshot, so the next rocket was built into him. Now `LaunchSiteUnnamedVesselPatches` also finds vessels with a blank one by position, within 50 m of a start of the site asked about (of the Runway only the start of its present level). Stock's own warning then shows, and its own recovery runs. Flags, bases and placed science stay where they are.
- Left: a kerbal beside a ship of his that no flight recorded is now put 15 m aside when he overlaps it; a kerbal on a wreck or on an unrecorded ship likewise.
- Tests: `SurfaceReturnObstacleTests`.
- **Owner ruling 2027-01-02: "we should never, ever, ever spawn a real vessel over an existing one at the end of a recording chain."** Every place was read again for it. What changed, each with a unit test:
  - R1: a chain tip was asked for at its snapshot's place and put at the end of its track. Now one place for both (`VesselGhoster.SpawnAtChainTip`).
  - R2: a ship whose place was taken, with no clear spot, was given up. Now it waits with its ghost and is asked about every 5 s, sooner when a vessel leaves (`VesselSpawner.WaitForItsPlace`, `SpawnPlaceWait`); it has no timeout. A blocked chain tip, asked every second before, keeps the same time.
  - R3: no answer is no "free": no body, no position, no points, a question that throws. It waits, with one WARN that names the ship.
  - R4: in orbit and in the air ships that are not loaded count, by their orbit at the spawn UT (`SpawnCollisionDetector.UnloadedShips.cs`); the Space Center, the Tracking Station and held ships asked nothing there before. They are measured by their saved parts in the attitude they have (`UnloadedShip.Boxes`), so two ships that had undocked come back where they were; as a ball only where parts or attitude are not known.
  - R5: a ship no flight recorded whose place the restored world has taken was dropped. Now it is held and waits (`RewindVesselHold.HoldForItsPlace`). One in orbit was copied back with no question; now it is asked about at the landing too (`VesselSpawner.FindOrbitBlockerOfCopy`).
  - R6: a ship that waited and that no flight uses could come back twice, by its hold and by the end of its own flight. Now only by the hold.
  - R7: a pod or a damaged ship that could not be put back lost its hold, its only copy. Now it is kept and tried again.
  - R8: a chain tip that waited took the real ship it replaces out of the world and put it back at every question, every 5 s. Now the place is asked about first, with that ship counted as gone, and it is taken out only when the tip comes (`ChainTipStaleVessel`; flight, Space Center, Tracking Station; `ChainTipStaleVesselTests`).
  - R10: one failed spawn right after a long wait was given up at once, because the 5 s of a failed spawn counted from the start of the wait. Now they start when the place is free (`ParsekPlaybackPolicy.WaitEndedWithoutShip`; `ChainTipBlockedGhostTests`).
  - R9: a landed chain tip whose place was taken walked back once in flight and then waited for good, while at the Space Center the same tip went beside. Now it goes to the spot beside its place in flight too, and waits only when there is none (`VesselGhoster.FindSpotBeside`, `TakeSpotBeside`; `HeldShipPlaceTests`, `TipSpawnPlacementTests`).
  - `VesselMakerGateTests` reds on a new method that makes a vessel without being listed with where it asks.
  - Left: at the Space Center a ship that waits is not drawn after its end.
  - Left: a held ship that waits is not drawn either, its ghost ends at its date.
  - Left: two ships with less than 1 m of air between their parts in orbit come back about 4 m farther apart, loaded or not.
  - Left: a ship no flight recorded that waits for its place and still stands unlaunched on its launch site is carried to any earlier landing, since when it was made is not known.
  - Left: no lane has such a ship in orbit with its place taken.
  - Flown 2027-01-02 on 7fea24440a: ten lanes PASS. SPO-1 (`2027-01-02_0619`) showed the ship beside the wreckage and the kerbal asked for, and EX-2 (`2027-01-02_0624`) a ship whose place was free; both were red by the lane and are repaired; on aab2c5a4b9 EX-2 is green (`2027-01-02_0804`: the ship waits) and SPO-1 flew as designed (`2027-01-02_0802`) (`autotest-status/2027-01-02-ship-returns-onto-wreckage.md`).
  - Left: SPO-1 and EX-2 owe a re-flight.
  - Tests: `SpawnRoomByPartsTests`, `SpawnPlaceWaitTests`, `VesselMakerGateTests`, `HeldShipPlaceTests`, `UnrecordedWorldVesselsTests`, `DeferredSpawnTests`, `OrbitSpawnClearanceTests`.

## ~~HELD-SHIPS-AND-CHAIN-TIPS-SPAWN-UNCHECKED: a ship a rewind held, or one several flights used, could be put back into another ship~~ [FOUND 2027-01-02 in the same list; spawning, rewind, medium; FIXED 2027-01-02, unit tests; read in the code, no flight showed it, no lane]

- F3, should: a stranded pod after its pickup and a damaged ship after the hit come back where they stood, and beside it when something stands there. Was: put back with no check. Now `ParsekScenario.ReleaseDueRescuePods` asks first (`VesselSpawner.AskHeldShipPlace`); taken, the ship goes beside, or waits when its place is on a launch site or there is no spot.
- F4, should: the same for a held ship no saved flight uses any more. Was: put back during the load with no check. Now a taken place makes it wait (`RewindVesselHold.WaitForItsPlace`) and the same release brings it back; the ground cannot be read during a load, so the spot beside is looked for there. A spawn that fails keeps the hold and is tried again.
- F5, should: a ship several flights used waits for its place against every ship. Was: the three checks of `VesselGhoster` met only loaded ships, so a landed one could be put into a base the game had not loaded. Now they ask `VesselSpawner.AskPlace`, the one question F3, F4 and F5 share, and a taken place sends it beside, clear of unloaded ships and wreckage.
- F6, should: what stood beside a held ship when it was recorded or taken out does not push it away (`RewindVesselHold.Beside.cs`, `NotInTheWay`). Was: its own wreckage, kerbals and base counted as obstacles, because the question for a pod, an unused or an unrecorded ship named no flight, so it came back moved. Now the hold notes its neighbours (`BESIDE`, additive) and the recording that left it there asks. A neighbour that has moved, turned or is another launch is an obstacle.
- A waiting hold is saved (`waitsForPlace`) and is carried to a landing after its date; before, a hold past its date read as put back and was dropped.
- Left: a waiting ship is not drawn, its ghost ends at its date. A ship on a launch site waits as long as something stands in its place there. A hold that waits for missing parts past its date is still dropped by a rewind to after it.
- No lane: it needs a ship damaged by a collision, or a deleted flight, and a second ship put into the place while the first is held; the command seam cannot set that up.
- Tests: `HeldShipPlaceTests`, `HeldShipBesideTests`, `SpawnPlaceTakenTests`, `CoexistingTreeSiblingSpawnTests`.

## SPAWN-OVERLAPS-LEFT-2027-01-02: small overlap cases found in the same list [FOUND 2027-01-02 reading the code; spawning, low; no flight showed one; F6 and F7 FIXED 2027-01-02, F8 open]

- ~~F6: a recording without points, or whose body is not known, is placed unchecked at the Space Center; and when the search beside a taken place finds no spot in either of its two passes, the ship goes to the one farthest from the others. Very rare.~~ Now it is asked for like any other, and waits when there is no spot or no answer.
- ~~F7: a ship moved into a launch circle keeps the `landedAt` of the place it was recorded at, and one that names another site is not found, so the next launch there could be built into it.~~ Now no spot beside a taken place is on a launch site.
- F8: a flag replayed on a launch site is never cleared by stock. Low harm.

## RUNWAY-SHIP-RETURNS-BEFORE-A-TAKE-OFF: a plane that stopped down the runway becomes real in front of a plane taking off [FOUND 2027-01-02 reading the code; spawning, medium; no flight showed it, lane pending]

- A flight ended with its plane stopped more than 50 m from the start of the runway, so it is not put away as one that ended on the launch site (50 m rule) but comes back. The player takes off from the same runway, and the clock reaches that end while his plane rolls: the ship becomes real ahead of it.
- Nothing overlaps at that moment, so the place check has nothing to refuse. What should happen is the owner's decision: wait until the runway is free, or something else.

## ~~WAITING-SHIP-STANDS-IN-THE-NEXT-LAUNCH: after a rewind a new rocket on the pad stands inside the picture of a ship that waits there~~ [FOUND 2027-01-02 while checking the multiplayer record for the nearest landing to one's own pad; ghosts in flight, low, looks only; FIXED 2027-01-02, unit tests, lanes WSH-16 `2027-01-02_0105` (red by its own pattern, log checked again) and EVA-14 `2027-01-02_0024`]

- Should: a waiting ship on the launchpad or at the start of a runway "does not interfere visually with other launches and flights" (owner, 2026-12-31). Built that day for the Space Center view only.
- Was: a ship left on the pad and recovered, terminated or flown later stood there as a ghost in flight until then. It has no colliders, so nothing broke; the new ship stood in it.
- Fix: `WaitingShipOnLaunchSite` leaves its model out of the flight view, for the ghost whose replay ended (`ContinuationCoast`) and for the stand-in of a held ship (`ClaimedVesselHoldGhost`). The rule case by case: recorder design 14.1.
- Not covered: a ship further than 50 m from the spot is drawn, also when the new one is wide enough to reach it.

## ROUTE-PRIORITY-SAME-INTERVAL-STANDSTILL: two routes with the same interval at a depot too small for both loads, and the less important one never leaves [FOUND 2027-01-01 in the review of ROUTE-PRIORITY-AT-A-SHARED-DEPOT; supply routes, low; OPEN, follows the rule as written, the owner decides]

- Tanks too small for both loads are free in the first half of the wait for the important launch. With equal intervals (or one a multiple of the other) the less important ship always leaves in the same half, so in the second half it never leaves. Also when the important route's station is always full and its ship never leaves either.
- Worse when that route fills a second depot of the important one out of the first: then the important route waits for the second depot for good too. Seen with 800 and 200 to load, a tank of 1,000, both routes every 10 days.
- The waiting row names the route the load is kept for, and giving both the same number ends it.
- Ways: nothing is kept from a route that fills a depot of the important one; or the first launch of a less important route after each important launch counts as being in the first half. The second costs the important route up to every second launch in such a depot.

## ROUTE-PROMISED-CARGO-LOST-WHEN-A-PICKUP-IS-SHORT: a supply ship on its way loses the cargo its start depot promised it while a pickup further on is short [FOUND 2027-01-01 in the review of ROUTE-PRIORITY-AT-A-SHARED-DEPOT; supply routes; OPEN, read from a played case, not seen in a save]

- A route starts at depot D with 300 and loads 100 more at E on its way. While its ship flies, E has less than 100. Another route launches at D in that time and takes the 300; when E has filled up again the first ship finds D empty at its dock and is held.
- Cause: `RouteOrchestrator.ReserveForEarlierShips` reserves only for ships whose checks pass now (`WillFly`), and a short pickup fails the whole run, not only its load at E. So since 2026-12-24, with any priority.
- Fix to try: a pickup source that is short drops only the ship's share there, while it is still on its way; the dock judges it.

## ~~LEAVE-ANYWAY-AT-THE-ALTIMETER-KEEPS-THE-FLIGHT: the altimeter's Leave Anyway puts the game back to the last save, Parsek keeps the flight~~ [FOUND 2027-01-01 by the comparison of every way out of a flight; saves, medium; DONE 2027-01-01, unit tests; lane LVF-4 green (`2027-01-01_2100`)]

- Should: a flight left without saving follows the save (owner pick 2026-11-01, built for the Esc menu's Quit without saving).
- Was: with a kerbal on a ladder, the Space Center and Recover buttons at the altimeter show the same warning, with Leave Anyway (in every other state where KSP can't save they do nothing). Stock's `AltimeterSliderButtons.drawExitWithoutSaveOptions` then calls `HighLogic.LoadScene` with no save, like the Esc menu, but fires no `onSceneConfirmExit`. Parsek read an ordinary exit: the world went back to the last save and the flight was committed.
- Fix: `AltimeterLeaveAnywayPatch` notes the press on the dialog's buttons for `NoSaveSceneExit`, which handles the rest as for the Esc menu.
- Tests: `NoSaveSceneExitTests`, `TestCommandExitToSpaceCenterTests`.

## ~~PAD-SHIP-LOST-BY-A-REWIND-STAYS-PAID: a new ship on the pad is gone after a rewind to before its launch, its price is charged again~~ [FOUND 2027-01-01 by the comparison of every way out of a flight; career, medium; DONE 2027-01-01, unit tests; lane LVF-3 green (`2027-01-01_2112`)]

- A ship waits on the pad, never flown and never recorded, and the player rewinds to an earlier mission. The ship was launched after that moment, so it is not put back (owner ruling 2026-12-11 keeps what existed by then).
- Was: its launch price stayed in the ledger under no flight, so the clock charged it again at the launch date, for a ship nobody can get back.
- Fix: the rewind drops that row with its captured event (`LedgerRolloutAdoption.DropRolloutOfUnflownShip`), as a stock revert to the editor does.
- A ship that was flown without a recording keeps its price: the launch was used.
- Tests: `Bug445RolloutCostLeakTests`.

## ~~FORWARD-REFUSED-IN-FLIGHT: the Forward button is refused while a flight is recorded, a mission's Warp to... is not~~ [FOUND 2027-01-01 by the comparison of every way out of a flight, asked by the owner; timeline, low; DONE 2027-01-01, unit tests; lane LVF-2 green (`2027-01-01_2054`)]

- Was: "Leave the flight first, then fast-forward", and after a crash "Merge or discard your last flight first", a question that auto-merge never asks. Both came with the first rewind button (2026-03-07) as a copy of the rewind's own gate; no ruling asks for them.
- Both jumps are the same in-place clock jump (`TimeJumpManager.ExecuteForwardJump`), and the code behind the button always told the recorder about it.
- Now: a running or a waiting crashed flight does not refuse it. Left: a flight that is not ahead, one a rewind removed, a kerbal on a ladder, a far watch.

## REWIND-READS-AN-OLD-DEPARTURE: a ship without a recording leaves too early, or not at all, after a rewind in two rare cases [FOUND 2027-01-01 in the review of PR 4291, by reading; rewind, very rare, low]

- An F9 keeps the list of when unrecorded ships left the world (`LoadReconcilePolicy.DecideUnrecordedDepartures`). A ship that was destroyed or recovered, and that the F9 brought back, keeps its old date beside the real one, so a later rewind to between the two takes it out of the world.
- A ship held for a crew pickup that leaves the world by itself after the pickup: the search for its next use (`ParsekScenario.NextUseOfHeldShip`) reads the recordings and not that list, so the ship comes back real at the pickup and nothing takes it away on the day it left.

## ~~DROPPED-STAGE-ENGINE-LIT-AGAIN-AFTER-A-CUT: a stage dropped with its engine burning is noted as burning again in later pieces of the flight~~ [FOUND 2027-01-01 in the owner's save, by the recording check after his playtest; ghosts, low; FIXED 2027-01-01, live-proven by GS-14]

- Should: what left the ship does nothing on its later recordings.
- Was: a cut restates the state of every engine at the start of the second piece, and `RecordingOptimizer.BuildTransientStateSeeds` does not read `Decoupled`. So an engine whose last event is an ignition was lit again there although its stage was gone: 15 such seeds in 9 of 794 recordings of that save. No flame showed, because the part is not drawn, but its sound hangs on the camera point and not on the part, so in air it could play. Found by reading, not heard in a game.
- Fix, in playback, so flights already cut are right too: an engine or thruster event above zero on a part the ghost has lost is not applied (`GhostPlaybackLogic.IsFiringOnAPartThatLeft`; the apply line says `ignored-recorded-signal`). The recordings keep their seeds.
- Tests: `PartEventApplyCharacterizationTests.AnIgnitionOnAPartThatLeft_LightsNothing`; lane GS-14, on `dres-orbit-recorded`.

## ~~FIRST-LOAD-AFTER-AN-UPDATE-READS-EVERYTHING: the first load with a new build of Parsek takes 33 s in a career of 754 recordings and 103 saves~~ [FOUND 2027-01-01 in the log of the owner's playtest; performance, low: once per update; save files FIXED 2027-01-02, unit tests only, not seen in the game yet; recordings: not caused by the update, left as they are]

- **The save files (13.6 s), fixed.** The list of LOAD-SLOW-MANY-SAVES was thrown away when another build wrote it (`reason=other-build`). It now carries the fingerprint of the code that makes it (`SaveReferenceListFile.ReadingRules`) in place of the build's id, so an update that changes none of that code keeps it. Rules: `design-load-restores-the-save.md` 4.5.
- The update that brings this still reads every save once: the older list names no rules (`reason=other-version`).
- Still true: nothing is deleted on the list's word. A first load with a rewind point or rewind save to delete, or a quarantined file past its 21 days, reads every save first, with or without an update.
- Tests: `SaveReferenceListRulesTests` (the code changed and the constant did not; the scanner uses code the fingerprint does not see), `SaveReferenceListFileTests.ListFile_NamesNoBuild_SoTheNextBuildBelievesIt`, `ListMadeByOtherReadingRules_ReadsEverySave`, `ListOfParsek106_ReadsEverySave`.
- **The recordings (18.7 s) are not read again because of the update.** Every cold load reads them all, and nothing on that way asks for the build. Same PC and career, up to the collection: 19.5 and 20.6 s at the first load of two new builds, 13.6 s at the first load of a run with the same build, about 7 s at a second cold load in that run.
- What differs is the first opening of each small file. Measured on two copies of that folder (about 2,900 files, 25 MB): 8.5 and 11.1 s the first time, 0.3 s the second. Why a first opening costs 3 to 4 ms there is not known.
- Not skipped: a recording's content has to be in memory, and its hash is what tells that the file is the one the save names. A list of lengths and times could play a wrong flight, and unlike the save list no second look would catch it.
- Left, a decision of its own: fewer files to open (one file that holds them all, each part still checked by its hash).

## MOON-STATION-TAKEN-BEFORE-EACH-STOP: a flight to a moon's station is timed by the moon and its stations though each stop on its own would leave more often [FOUND 2027-01-01 by a comparison of this fix with main; mission loops and supply routes, medium; not fixed]

- Should: of several ways to time a flight the one that arrives first is flown (rules file, G4).
- Is: `MissionLoopUnitBuilder.LaunchMethods` asks moon-station before each-stop and takes the first that applies. How often each leaves is not compared.
- Seen on forged flights with a stage let go before the start or after the end: 42 rows left more rarely than on main, for example `docked-tilted-kerbin-station-mun-station-same-station-and-another` every 14.2 days, not 3.4; `kerbin-ground-minmus-station-base` 49.9, not 31.4; `minmus-station-kerbin-station-and-back`, second half, 49.9, not 9.4.
- Not new: main does the same with these flights when no stage came off. There the stage made moon-station refuse, so each-stop was taken by accident.
- What is bought with it: the corner at the moon's edge falls from 41 to 82 degrees to 2 to 45 on most of them. Both ways dock exactly.
- To decide: compare the two, and by what. The comparison must use the stations' recorded orbits, or each dock changes the answer (see ROUTE-STAGE-OF-THE-CLIMB-HOLDS-THE-LAUNCHES).
- Seen in the same comparison, and right: a loop of a part on the Mun alone, with such a stage elsewhere in the flight, waits for whole turns of the Mun's ground now (`mun-ground-orbit` every 6.43 days, was 0.27; also `mun-orbit-landing`, `mun-ground-to-ground` and the lander of `kerbin-mun-lander-mother-ship-and-back`). That is the rule (section 1, "Waits for whole turns of the planet") and what such a loop did without the stage.

## MOON-BIG-BURN-SHORTLY-BEFORE-THE-MOON: a flight with a big burn shortly before it arrives at a moon launches rarely [FILED 2027-01-01; mission loops and supply routes, low; no flight known to need it]

- The mirror of cause 2 above: a burn over the limit (143 m/s for Minmus) within about the last tenth of the way to the moon leaves only the short coast behind it to aim.
- Not as small as the way home: `MoonBend.EarlyBurn`, `TryAim` and the drawn segments all run forward from the moon's edge, so this one has to be flown backward from it.
- Also open: with a stage let go between the moon's edge and the burn (burn at 5,000 s, stage at 2,000 s) neither way can be aimed, and a push of 0.05 m/s switches between launches timed to the stations and none. How a ship under way is drawn then is not checked.
- The same gap just under the limit, on both ways: a burn of some 100 to 143 m/s within an hour of the edge is not kept, and such a flight leaves every 25 days or more rarely where 11 to 17 would do.

## MAP-ROUTE-LINE-STOPS-BEFORE-THE-DOCK: the map line ahead of a supply ship ends before its dock and comes in pieces [FOUND 2027-01-01 in the log of the same watch (`logs/steam-playtest-2027-01-01_1845` on the PC), proven by log, save and code; map, medium; needs a ruling, not fixed]

- Player sees: on the last orbit the line ahead ends about 107 s and 232 km before the station, and each time the ship enters its next leg a small new piece appears. The run to the dock is never shown ahead.
- Cause: a looped ship's line is made from the recordings with the same `ChainId` (`CollectChainRunMembers`). The recording that docks came from a switch in the map, so it hangs on a branch point and has no `ChainId`. Log: `drawStop=291911026.9 members=2 reason=EndOfData groupSrc=fallback:loop-unit`, the dock is at 291911133.72.
- By design so far: `design-map-lines-by-section.md` 2.6 carries the line over branch points for ships that are not looped (MAP-LINE-ENDS-AT-EVA), and says loops and routes are not extended; 1.2 and the table in 5 have them keep their own window, as ruled.
- Needs first: the owner's word that the line of a loop or a route may run on to the dock.
- Then: (1) the run's members from the loop unit's own recordings in flight order, with the ones a re-aimed landing draws on its own clock still left out (`IsDescentTriggerMember`), and only the ship's own line, not its boosters; (2) the predicted end of a recording counted as flown time, because here 36 s lie between two recordings (291911026.92 to 291911062.96) and the walk of 2.6 stops at a hole over 1 s; (3) every later piece turned for the same launch as the one it is on, or its line stands beside the station; (4) the draw stop, the bridges and the arc trims read over the longer run, with a cell for each kind of looped flight.

## EXPERIMENT-IS-NO-FIRST-CHANGE: running or moving an experiment on a ship no saved flight owns does not start its recording [FOUND 2027-01-01 while fixing EXPERIMENT-OF-A-DROPPED-VISIT-LOST-AT-A-REWIND; recorder, low, by reading, not reproduced; not fixed]

- Should, to be decided: design 5.4 lists what a first change is and names no experiment; section 12.6 counts one as a physical change of the ship.
- Today: you reach such a ship with `[` / `]`, or a parked one, run an experiment and leave. No recording starts, unless something else changed. With no recording there is no replay to come back from, so what is at risk is only that the science has no flight on the timeline.
- Cause: `ParsekFlightPostSwitchAutoRecord` has no science trigger.

## FREEZE-ON-LOAD-ONCE: the game stood still right after a large career came up in flight, once [FOUND 2027-01-01 by lane RSC-19 on the modded copy; cause unknown, high while open]

- Should: a save that loads goes on to play.
- Seen: run `2027-01-01_0347` (commit 0a8d73756b). The flight scene came up, a few frames were drawn, then nothing more was logged, and the harness ended the game after its time budget. No Parsek error, no crash, no display driver event (two errors of FreeIva about a missing airlock transform came 2 s before the last line).
- Where it stopped (read 2027-01-01 from Player.log, which goes further than KSP.log: stock writes that one in batches): not inside Parsek's ghost building. Parsek's slice of that frame ended normally, then Scatterer and the stock resource window wrote their usual lines. In the good run `2027-01-01_0439` the same lines are followed by Parsek's next slice 27 ms later. So it stopped between the end of that frame's updates and the next frame's: the rest of the frame, drawing it, or physics.
- A wait, not a loop that builds something: the game's memory stayed at exactly 16.87 GB for the nine minutes until the kill, where a running game always moves a little. The growth to 10.5 GB before it is the normal load of this career.
- Not it: Parallax's textures of the Mun's ground coming in after Scatterer's effects, which the good run `_0439` did not show. HCL-1's first load of `2027-01-02_0212` had the same order and went on. Not the PC's memory either: 6.2 GB were free, and good runs went down to 0.5.
- Parsek starts no thread and waits for none (grep of the source), so a wait between threads would be another mod's, Unity's or the graphics driver's. Not proven while there are no stacks.
- What sets it apart: it was the first load after the game's start. Such a load reads parts, textures and shaders for the first time: the first replayed ship is built 23 to 34 s after the scene change (9 to 16 s in a later load of the same game), the ground textures take 2 to 6 s (0.1 to 0.5).
- How often: one of 33 first loads of this save (six by RSC-19, three by HCL-1, 24 by HCL-2), none of 30 later loads in a running game, and one of some 160 starts of that copy in all. Never seen on a stock copy in flight (the ten boot hangs of `stock-minimal` stand in KSP's own loading, before any save).
- Built 2027-01-01: `run.py` takes the stacks of every thread, with the mods' functions named, before it ends a game that has gone silent (`harness/README.md`, "A game that stands still"; tried on a running game 2027-01-02). A second taker on the PC runs beside every lane on the modded copy.
- Flown 2027-01-02, all without a freeze, so there are no stacks: HCL-1 three times (`_0158`, `_0212`, `_0415`; 33 loads, of which three were first loads) and HCL-2 four times (`_0453`, `_0514`, `_0532`, `_0601`; 24 starts of the game, each with its first load). Not proof that it is gone: it is rarer than the first runs made it look.
- No more flights for it. Every lane on the modded copy keeps both takers on watch, and this stays open until there are stacks.
- **If it happens in play:** leave the frozen game open and do not end it; the cause is only in the running process, the log does not have it. Tell Claude, or run this from the umbrella folder in PowerShell, with no other KSP running (about a minute, changes nothing in the game or the save):
  `$k = Get-Process KSP_x64; python Parsek\harness\tools\hang_dump.py --instance (Split-Path $k.Path) --pid $k.Id --label frozen-in-play`
  Then end the game and keep `Player.log` (`%USERPROFILE%\AppData\LocalLow\Squad\Kerbal Space Program\`): the next start renames it to `Player-prev.log` and the one after that overwrites it. The result is `logs\dumps\<date>\frozen-in-play\report.txt`; it stays on the PC.

---

## KSPWHEEL-PACKS: small points left in the part packs whose wheels run on KSPWheel [ASKED by the owner 2026-12-30, go 2026-12-31; DONE for the player 2026-12-31 (PRs 4200 and 4220), lanes PP-181 to PP-184 and PP-59 green; ghosts, looks only, low; OPEN for the small points]

- Supported and flown: REKT, Recycled Parts, Retro Future, PLANA, Critter Crawler with Retracting Vectoring Engines (install `modded-wheels`).
- Not looked into: the parachute cap of `ramp` sits 1% lower, the shrouds of `rektOTAVcore2` with a part under it, the direction of `rfRadialSpike`'s flame at low throttle, the thruster flames of `PROXI-SC-body` start 2 to 3 cm aside, and two parts whose heat or thruster state builds nothing (`MNZFarDrive`, `MNZFarscape`).
- Seen, in the replay only: REKT's fins with the brakes on and still folded flare the airbrake by 60 degrees (the real one stays shut until the fold's clip has been used); after REKT's winglets fold out, the flap stays in line with the wing where the real one stands askew; a throttle clip on a part with no engine (SXT's shock cone) stands still.
- Not measured: PLANA's parts with `ModuleDepthMask`. The module throws on a part that stands alone, the real one then shows its mask as a white plate, and the sweep's repair knows only ReStock's class (`PartParityDepthMaskRepair`). The ghosts look right.
- Not Parsek's: B9 Procedural Wings throws in `SetupMeshReferences` on Retro Future's wings, so the real part and the ghost both show the default shape.
- Left out: ROCapsules (needs Realism Overhaul, which the owner left out 2026-12-16), the HL-20 kit (only on SpaceDock), B9 Aerospace Legacy's gear (not listed for KSP 1.12).
- Full history: `done/todo-and-known-bugs-v15.md`.

---

## TRACKING-STATION-LOAD-FROM-A-LATER-CLOCK: an earlier save loaded straight into the Tracking Station draws a ship at the clock of before the load [FOUND 2026-12-31 by lane WSH-7, `2026-12-31_0112` PARSEK-FAIL(anomaly); test seam only, no player path; NOT FIXED on purpose]

- What happened: at UT 386 the lane loaded a save of UT 359.5 with `LoadGame scene=trackstation`. The station got the map vessel of its end orbit although its flight begins at 365.8, so the held ship was not listed, and its line went off for three frames when the flight began.
- Cause: the Tracking Station's map vessels are made before `SpaceTracking.Awake` (`GhostTrackingStationInitPatch`), and stock sets the clock of the loaded save only in `SpaceTracking.Start` (`st.Load()` -> `FlightState.Load` -> `Planetarium.SetUniversalTime`). Until then the clock is the old one.
- No player can get there (decompiled, KSP 1.12.5): the main menu starts a game in its `startScene`, which `Game.Updated` writes as SPACECENTER except in Making History missions; the Space Center's and the flight's load menus go to SPACECENTER or FLIGHT; the Tracking Station has no load menu. Parsek's rewind and its warp back in time load SPACECENTER (`RewindLauncher`), a Re-Fly loads FLIGHT. The Space Center sets the clock, so the Tracking Station entered from there makes its map vessels at the right one.
- For lanes: `LoadGame scene=trackstation` right after boot, or to a save of about the same clock, is fine. To go back in time use `scene=spacecenter` and then `GoToTrackingStation`, as WSH-7 does now. If a load into the Tracking Station from a later clock ever becomes possible in play, read the save's clock (`HighLogic.CurrentGame.flightState.universalTime`) in that patch.

## PUSHED-STATION-LONG-STAYS: what is left where a pushed station gained time over a long stay [FOUND 2026-12-29 on computed flights; the ruling (review item S8-G6) BUILT 2026-12-30, the undock after a long stay 2026-12-31 (1.0.7), lanes FFL-166, FFL-167 and FFL-184 green; loops and supply routes, low; OPEN for what is left]

- What it is: a push changes the station's lap (about 25 s in low Kerbin orbit for 5 m/s), so it stands elsewhere on its orbit when a ship leaves after hours or days docked. A flight between stations and a tour of moons waits docked until the station is right (`StationLadderStay.WithLapOf`, `TourPlan`). Launches between planets (`Reaim`), to a moon (`MoonMeeting`) and past two moons (`MoonTurn`) time one dock of each stay and nothing at the undock.
- Fix for the long stays: the docked stay lasts longer or shorter by what the station gained, as on tours, for launches between planets and to a moon too. Size: M.
- FIXED 2027-01-02 (1.0.7, lane FFL-184 flies such a wait, green): a ship that circles beside its planned orbit right after the undock, in a recording that ends at that very instant (cut at the burn, its last seconds in samples), went over in those seconds to the place it has after the wait, 9.6 to 12.5 km off, and back. Found by the multiplayer thread. Such a recording keeps the place before the wait (`StationLeaveCoast.EndsAtTheStand`). Changes no timing rule. Test: `LeaveIntoTheNextRecordingTests.CutWhereTheShipWaits_ItStaysInItsPlaceUpToTheWait`.
- Left of the same, low, found in the review of PR #4300, no flown or made-up flight has it: where that recording holds only samples after the undock and no orbit at all (cut within a minute of it), the ship still jumps 1 to 25 km at the undock of a launch that waits. It leaves the search for a coast at "it waits beside the station" (`BesideStationPaths.Leaves.cs`).
- Some loops can be timed to their station as recorded but not to the pushed one; such a loop flies to the station as recorded, whole (`MissionLoopUnitBuilder.IsATourByItsRecordedStations`): `kerbin-minmus-orbit-station-duna-orbit` from about 15 m/s, `kerbin-station-minmus-ground-duna-orbit` from about 12, `kerbin-station-duna-ground-and-back` from about 14.4, `kerbin-duna-station-and-back` at 20.
- Of 640 computed cases at 5 m/s (165 flights, loop and route, pushed ahead and back, six launches each) 628 dock, undock and fly on within 5 m. The other 12:
  - The loops `kerbin-long-low-orbit-station` and `kerbin-long-low-orbit-station-left-and-flown-on` jump 12 to 13 m at a wait.
  - The loop `kerbin-station-minmus-ground-duna-orbit` jumps 5.5 to 7.3 km as it leaves its station, and 2.3 km with the station left alone.
  - The route `kerbin-station-mun-ground-same-station-and-another` docks 1.3 km and undocks 1.9 km from its station at one dock when that is pushed.
  - `kerbin-past-eve-burn-duna-station`, loop and route, jumps 65 to 207 m on its fourth launch. With the station left alone it jumps 864 m there, so the push is not the cause.
- Left at larger pushes: `kerbin-station-mun-station-low-orbit-same-station` as a loop, pushed back by 12.5 m/s, jumps 2.9 km on the way to its second dock at the Mun station. `kerbin-station-duna-ground-and-back` steps by 1.2 km where it leaves its station as recorded. The same loop pushed by exactly 14.0 m/s jumps 7.6e9 m at the end of a wait round the Sun on its second launch (2 m at 13.9 and 14.2; before this change too).
- Left, in the seventh or eighth launch: the route `kerbin-ground-mun-station-base-station-kerbin-station` jumps 86 m, before this change too.
- Left, visual: a ship with a burn or a dock soon after the undock, and no wait, has only that time to get back. Of the 175 ways back over the first two launches of those flights 89 are faster than 100 m/s, half are faster than 117 m/s, one in ten than 1,084 m/s, and the fastest is 5,188 m/s. After a very long stay it can also be slow: 991 km for ground, Laythe, Vall and Tylo stations takes hours. The docked stay that follows the station (above) mends both.
- Fewer launches of a route after a push of 5 m/s along the orbit, found in the review of PR #4124 over the first launches of each: Mun station, base, station, home 7 deliveries instead of 12; Mun station, base and back 5 to 8 of 12; Mun station and ground station 3 or 4 of 6; ground and a station in synchronous orbit 3 of 6; ground, Laythe and Tylo stations wait up to 14.6 times the length of the flight ("it would miss a station round one of the moons"), then go on. Farther off it can be fewer still: Mun station and Mun base leaves every 31 hours instead of every lap (43 minutes) at 10 m/s. None stops for good, and no delivery is lost or paid twice.
- Three flights between two or three stations launch less often: long stay (every 18,588 s, 86,320 s when pushed back), two stations low over the Mun (5,408 to 26,476 s), the way down after a high Mun station (37,142 to 106,953 s). The longest wait of two more grows: two Kerbin stations 6,196 to 18,508 s, Mun and Minmus stations and home 6.9 to 20.7 million s when pushed sideways.

Full history: `done/todo-and-known-bugs-v15.md`.

---

## SHIP-UNDER-WAY-STEPS-WHEN-ITS-STATION-IS-PUSHED: in rare cases a ship that is on its way is drawn somewhere else at once when the player pushes its station [FIXED 2026-12-30 to 2027-01-01 (1.0.7) but for the cases below, lanes FFL-182 and FFL-183 green; loops and supply routes, visual, low; OPEN]

- Built: the ship goes over from where it is to its new path in 5 minutes or longer, and a save keeps what it was timed by (`route-and-loop-rules.md`, "The limit"). All numbers are from computed flights with every station pushed by 5 m/s.
- Left later in the run, 5 of 300 runs of the 77 worst flights: `kerbin-sun-station-and-back` as a loop (it docks 46,000 to 260,000 km from where it was), `kerbin-three-stations` as a route pushed as it leaves the first (3.1 km at the second dock), `duna-station-ike-station-kerbin-station` as a route (2 to 8 km, and no ship for a part of the run).
- Left at the push, 10 of 1,554 cases over 259 flights and 17 of 896 moments of 38 flights: the route `duna-station-ike-station-kerbin-station` (3, several ships for each window, the launch is lost); the route `pol-station-duna-station` in the first minutes of a run (4, several ships too: `LosesItsShip` reads only one, so the ship steps 35,000 km inside Jool's reach); `kerbin-probe-duna-station` (13, up to 1.7 km: the probe it left behind is drawn past the end of its recording and has no way over, while the launch moves by 0.7 s); `kerbin-station-long-stay` halfway a stay of 60 hours (PUSHED-STATION-LONG-STAYS); in the last two minutes before a dock `mun-station-two-kerbin-stations` and `kerbin-station-long-stay` as loops whose new launches wait for the run to end (460 and 63 m); `kerbin-sun-station-and-back` early on (340 m); three routes in a climb (5 to 39 m).
- A push just before or during a wait at the edge of another planet's reach: 42 of 1,349 moments, nearly all routes, stand 1,600 to 2,000 km off at Duna (4% of its reach), because the wait gets longer or shorter and the two paths go round different bodies then.
- The route `kerbin-past-eve-burn-duna-station`: its next launch moves by 1.1 s over a load (nobody sees it).
- Loops timed by several stations (`TurnedStationsLaunch`): with the second station above 240 km 11 of 144 cases step by more than 5 m, all of them trips back to the first station, and without the way back 2 of 72 miss a later station. With both stations on nearly the same lap 42 of 144 step, 37 of them such trips back. A ship that goes back to its first station does not wait longer or shorter at the second for a push made meanwhile, so 29 of 72 end their run at a ghost of the station, and one within 50 km goes across in its last 40 s. Fix: work out again the waits a run has not begun yet. Size: M.
- Cost, low: while a route's run is finished as it left (`FinishesItsLostRun`), every new build of that route works out its launches twice, as a loop's does: 0.15 s more on the cloud box for a route over three stations, only when it is built anew.
- A loop whose stations are pushed beyond the limit twice in one run may jump once: the run being finished is forgotten when neither its new nor its kept launches are timed by a station (`FinishesItsRun`). Seen on `mun-orbit-duna-station-landing`, 46,715 km.

Full history: `done/todo-and-known-bugs-v15.md`.

---

## ~~LOOP-MISSES-A-STATION-PUSHED-WHILE-ON-ITS-WAY: a looped or supply ship on its way to a station near home, before another planet, docks beside it when the player nudges it meanwhile~~ [FOUND 2027-01-01 in the review of PR #4246, no game; loops and supply routes, visual and cargo; FIXED 2027-01-01, 1.0.7, PR #4251, lanes FFL-203 (`2027-01-01_1126`) and FFL-204 (`2027-01-01_1136`) green]

- What should happen: a loop docks with the real station while it is where the recording left it, and a push of up to 5 m/s is within that (owner 2026-12-29). A ship under way finishes as it started (owner 2026-12-23), and a route docks with the real station.
- What happened to loops: pushed while the ship was on its way to it, the station was met beside its place. By way of a round Mun station to Duna, pushed 400 and 1,500 s before the dock: 93 m to 4.7 km beside it. By way of a Kerbin station to Duna: up to 29 km, and a jump of 0.7 to 2.9 km at the dock.
- What happened to routes that start docked at one station and go on to another near home and then to Duna: a nudge of either station put the ship under way on the new launches at once. It stood up to 7,200 km from its place or was docked before it came, and a dock could pass without its delivery (the dry run of FFL-204 on main).
- Cause for loops: whether the station has left its place was asked for the END of the ship's run. Between planets that is years later, when a station nudged at all is anywhere on its orbit, so it counted as gone (or, by luck, not).
- Fix for loops: on a flight to another planet with stops near home the question is asked for the last moment the ship is at the station, its undock or the dock its flight ends with (`MissionLoopUnitBuilder.HandOver`, `AtStationUntilUT`), both for the launches (`LeftBehindByAStation`) and for the run being finished (`MarkStations`). Past 50 km there the ship docks with a ghost of the station, as before. A flight near home is asked at its undock already (`LeavesStationUT`).
- Cause and fix for routes: a launch that moved by days within its window was taken for the same ship when only the station it starts from had moved (`OnlyItsStartMoved`). The station it leaves the planet from may still be ahead of it: the ship then ends its run as it left, as near home (`FinishesItsLostRun`).
- Changes no timing rule and no launch of a flight nobody pushed. Asked for the dock alone, as the first version of this fix did, a ship that stays for hours or days docked with the real station and jumped 50 to 1,260 km ten seconds after its undock (found in the review of PR #4251). Measured on 20 made-up loops and 17 routes, each station alone pushed by 0.1 to 5 m/s between 100 and 1,500 s before every dock, saved and loaded, each ship followed to the end of its run and beside main: no jump that main has not, but the step of 1 to 7 km at the edge of a moon's pull that the same flight has without a push. Tests: `StopsNearHomeThenOnwardTests.AStationNudgedWhileTheShipIsOnItsWayToIt_IsDockedWithWhereItIs` (its 7 rows are red on main) and `AStationNudgedBeforeALongStay_IsLeftWithoutAJump` (red with the dock alone).
- FIXED 2027-01-01 (1.0.7, lane FFL-206): a route that sends several ships, as the ones to Eve do, put its ship on the new launches when they moved (1 of 16 pushes on the way from the pad by a tilted Kerbin station to Eve, 8 of 36 from a Kerbin station by a Mun station to Eve): it was gone or 2,600 to 7,200 km away. `LosesItsShip` knows one ship only. Now each ship of such a route is asked for itself (`MissionLoopUnitBuilder.RouteShips`, `KeepsShipOfSeveral`) and flies on by the launches it left by until its run is over; its launch keeps its number and its window, and what it left by is saved with it, also once the ship is there and the new launches still have one under way (before, a save then held no run, and after the load the ship flew on for up to 18 days: 7 of 84 pushes at Dres; found in the review of PR #4284). Tests: `StationsInARowTests.AStationPushedWhileTheShipOfARouteIsOnItsWay_TheShipFliesOnAndEndsItsRun`, `AShipOfARouteThatHasEndedItsRun_StaysAwayAfterALoad`. Measured beside main on nine routes, every station alone pushed before every dock: nothing worse, and no ship gone.
- Left there, low: (1) ~~the cargo of such a ship is handed over when the new launches dock, not at the dock the player sees~~ FIXED 2027-01-02: up to 15 Kerbin days early or six days late at a second Dres station, and 279 days early at Kerbin on a route from a Duna station by one round Ike, which had two ships docked there. `RouteLoopClock.DockCycleIndexAt`, which every window and its instant are read off, asks the ship as it left (`LoopUnit.ShipOnItsWay`) while that one is drawn. Lane FFL-208. Test: `RouteStationAwayTests.AStationPushedWhileTheShipIsOnItsWay_TheCargoIsHandedOverWhenItDocks`. 87 pushes on 15 routes: every cargo within one tick of the dock that is drawn. Left: a push in the last hour before a launch can put that launch in the past; the route leaves it out, and its ship is drawn all the same, without cargo (`kerbin` stations at 200 km on one orbit, then Duna). (2) A push that changes how many ships the flight needs loses the ships under way: ROUTE-LOSES-ITS-SHIPS-WHEN-A-PUSH-CHANGES-THEIR-NUMBER, below. (3) A station pushed just after a run was over, in a game loaded after that run, can show the ship under way once more for a lap: nothing remembers the run then. (4) A push of the Kerbin station by 0.1 m/s 200 s before the dock round the Mun moves the ship by 1.4 km at once, the same on main.
- Left: NUDGED-STATION-BEFORE-A-LONG-STAY, below.

## ROUTE-LOSES-ITS-SHIPS-WHEN-A-PUSH-CHANGES-THEIR-NUMBER: a push of a station by metres makes a route lose the ships under way and hand their cargo over at once [FOUND 2027-01-02 while writing lane FFL-208, no game; supply routes, visual and cargo, medium; OPEN, the same on main]

- What should happen: a ship under way ends its run as it left, and its cargo is handed over when it docks (`route-and-loop-rules.md`, "The limit").
- What happens: the route of FFL-132 (a Duna station, one round Ike, one round Kerbin) flies three ships at once. Two wait docked round Ike when the orbit of the Duna station is raised by 30 m, or moved by any amount up to 7 km either way. Both ships are gone, and the cargo of both is in the tank at Kerbin at the next tick, at least 279 days early. A turn of its plane by 0.5 degrees or a move along its orbit by 3 or 20 degrees keeps three ships, and with them everything in place.
- Why: moved, the flight finds its windows in another way and one ship is enough (the time between launches goes from 58,937,092 to 19,645,697 s). The launches are then counted from another window, and the ships under way are kept only while the route still needs several (`MissionLoopUnitBuilder.RouteShips`, `KeepsShipOfSeveral` is asked only with more than one window to a launch).
- Planned fix: a route keeps the first window and the number of ships it was switched on with while that many are enough. Size: M. Not looked at yet: a push after which the route needs MORE ships than before.

## NUDGED-STATION-BEFORE-A-LONG-STAY: a ship that stays at a nudged station for hours or days docks beside it [FOUND 2027-01-01 in the review of PR #4251, no game; loops and supply routes, visual, low; OPEN, the same on main before it]

- When: a station is nudged while a ship is on its way to it, and the ship then waits docked there until its window, by way of a Mun station and a Kerbin station to Duna for 2.5 days. A nudge of 0.1 m/s has taken the station 64 km along its orbit by the undock, 5 m/s 1,260 km.
- A loop docks with a ghost of the station, 40 m to 29 km beside the real one, and leaves in place. A route is at the real station from the dock on, so it steps over to it as it docks (0.7 to 40 km), and delivers.
- Nudged after the dock, the ship leaves with the real station and jumps to its path ten seconds after the undock.
- Why it is not simply timed anew: ship and station go round alike, so no longer or shorter wait brings the station back to where the launch leaves from. The ship has to go over to its path before the burn to the planet, or that burn has to be aimed again for the ship under way. Either is a change of the timing rules: simulator first. Size: L.

## ENGINE-SOUND-BY-PROPELLANT: a propeller plane sounds like a jet on a replay [FOUND 2026-12-28 by reading, with KERBAL-AIRCRAFT-EXPANSION; ghost sound, low; a known limit, no work planned]

- `GhostAudioPresets` picks a ghost engine's loop by its propellant and thrust from stock's clips, by design (`parsek-flight-recorder-design.md`, "Audio"). An engine that burns intake air gets `sound_jet_deep` and one that burns electric charge `sound_rocket_mini`, so the propellers of Kerbal Aircraft Expansion, Airplane Plus, Firespitter and SXT Continued never play their own sound.
- A fix would read the part's own sound (its `EFFECTS` `AUDIO` clips or Firespitter's `FSengineSounds`) and fall back to the preset. Sound mods change those clips too, which is why the design does not read them.

---

## RESCALED-SYSTEMS-SUPPORT: play in a rescaled system (JNSQ, Rescale and other Sigma Dimensions sizes) [BUILT 2026-12-28 to 30 (1.0.7) from the owner's request, lanes PP-135 to PP-138 and PP-165 to PP-168 green; OPEN: the flights below; loops and routes, medium]

- Built: ghosts above the ground, recording cuts (split rule version 5) and the speed limits of loops and routes follow the running game's planets. Measured over 406 made-up flights, each as a loop and as a route, worse than in stock: 25 in JNSQ, 4 at 2.5 times, 26 at 10 times. Plan and sizes: `docs/dev/plans/planet-mod-support-priority.md` section 6.
- The owner asked on 2026-12-29 to be reminded to clean up the JNSQ test install when it is no longer needed.
- OPEN, cause not known: Duna station and base 10 times larger (165 km); from a Mun orbit to a Duna station and a landing at 2.5 times (52 km), the same trips from the Mun in JNSQ (waits of 953 and 1,402 s at the edge); from a Duna station to a base on Ike and back in JNSQ (not in place at the station); a landing from a tilted orbit at 2.5 times (waits 14 h); a route to an Ike station 10 times larger (seen beside its place for 15 s); a rare launch (Laythe and Tylo at 2.5 times).
- Gets worse by the grown limits: a landing on Gilly at 2.5 times waits 5.8 days at the edge, as the same flight does in stock (4.2 days).
- Simulator, small, at every size: straight out of a Moho base (example 54) some windows take a path up to 84, 156 and 240 m/s dearer than the cheapest one with a corner of at most 90 degrees (`turnedOut`), and a loop from a Minmus station to a Duna station up to 18, 29 and 26 m/s (only 12 laps of the moon each side are tried); past Gilly or Ike up to 20 m/s (`settle` tries one moment per lap of the moon). No window is skipped.
- Not looked at in the game: far watch and Rewatch cameras, Space Center replays, a launch flown there.

Full history: `done/todo-and-known-bugs-v15.md`.

---

## WILD-BLUE-LOOKS-ON-REPLAYS: small things of MOLE, Pathfinder and Mk-33 that replays still show wrong [the rest BUILT 2026-12-28 to 31 (1.0.7), lanes PP-152 to PP-155, PP-185 and PP-186 green; mod support, cosmetic, low; OPEN]

What each module replays: `mod-compatibility-notes.md`, "How the looks replay".

- Logo panels show the default picture.
- A parked base whose dish follows something is not cut short at its last action (`RecordingOptimizer.IsInertPartEventForTailTrim` lets no automatic pose pass), so its recording is longer than it needs to be.
- MOLE's retired Bigby Fairing (hidden in the parts list) has its texture on replays and none on the real ship. Stock's `ModuleProceduralFairing.onVariantApplied` writes an empty texture into the variant's first material when the config names no `BaseMaterialName` and the model has no mesh called `Base`. Its successor is right.

Full history: `done/todo-and-known-bugs-v15.md`.

---

## LOOP-BIG-BURN-ARCS-MEET-1-KM-APART: where a looped flight makes a big burn round the Sun, one launch in four steps 0.9 km [FOUND 2026-12-28 on a made-up flight, computed; mission loops and supply routes, re-aim, cosmetic; OPEN]

- `kerbin-past-eve-burn-duna-station`, launch 3: 864.4 m where the two aimed arcs meet at the burn, 0 m on the other launches; loops and routes alike. The path solver stops there. Too small to see on the map, far from any planet.

---

## LOOP-BURN-PLACE-BY-ROUNDING: where a looped ship burns for the next moon can be picked by the last digits, thousands of seconds apart [FILED 2026-12-25 from the 1.0.6 release trial; mission loops and supply routes, low; computed, not looked at in the game; OPEN]

- `MoonBends.Aimed` tries several places on an orbit for the corrected burn and keeps the cheapest. On a round, level orbit they all cost about 0 m/s, so the rounding picks one.
- Seen on a made-up flight of `StationOnTheWayTests`: the first launch's piece ends at 221,101 s on Windows .NET and at 226,484 s on mono, two passes of its station apart. Both keep the rules: the ship meets its station either way.
- Partly built 2026-12-26 on main: `MoonBends` takes a later place only when its burn is 0.1 m/s cheaper. Open: `MoonWay` (`TryFlyStraight` and the two like it) still takes the stretch of the coast with the least burn, however small the difference. The same limit there may move burns of many flights, so the moon and station lanes would fly again.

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

- a station there on an orbit more than about 25% stretched (`station-off-the-turn`; 2.5% until 2027-01-01): most launches jump at the edge;
- a start at a station on an orbit more than about 25% stretched (2.5% until 2027-01-01): it leaves on whole laps, and more than half of the launches jump by the whole space of the launch planet at its edge. The same for some launches from a station tilted by more than about 60 degrees that the ship turned hard away from;
- a third station at the other planet;
- a flight that comes up from the ground to a station first and docks twice before it leaves the planet, comes down there again, has its way up and way on in one recording, or goes to a station that passes too rarely over its site: the log says which, and it keeps its older timing.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP: a looped ship steps onto its own path when it undocks from the second station of its flight [the 7 to 50 km FIXED 2026-12-25 (1.0.6), lane FFL-44 green; OPEN: the smaller steps below; mission loops, low]

- 230 to 600 m on `station-direct-recorded`, `station-phasing-recorded` and `station-trio-recorded`: the real station's orbit is not quite the recorded one, and these flights recorded nothing beside the station to spread the difference over. Rows: `LeavesB` in `SituationMatrixTests`.
- Where seconds were recorded beside the station, the ship now leaves on a coast aimed from it (LOOP-LEAVES-A-STRETCHED-STATION-ACROSS, 2026-12-27). That takes away the 0.3 to 3.2 km sideways from a station tilted by 0.1 degree (FFL-44, not flown since), the 131 km round Kerbin from a stretched second station (0.03) and the 52 to 84 km of a loop from a Bop base to a station 1,000 km over Tylo. Not measured again: 54 km round Eve (0.01), and up to 96 km from a made-up third station tilted by 20 degrees, which may cost more than the 100 m/s allowed.
- With the station moved or lost, the recorded docked pair steps by the changed stay in the middle of it (12 km on `station-trio-recorded`).
- Rare: with near-identical orbits, where no launch meets the third station, a rebuild can choose another next launch (`LadderEvaluatePin` falls back to `LadderSearchLeg`). A run in the air that lasts years can be dropped when its station is moved (`LoopTryLaunchIn` skips its era).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## HARNESS-RESULTS-TRIM: busy flight days fill the disk with old test flights' saves and pictures [FILED 2026-12-27 from the owner's question what used 40 GB in two days; test tooling only; BUILT, off until the owner switches it on; OPEN for that switch]

- `harness/tools/trim_results.py` removes the saves and pictures of archived flights that no document names, after 3 days (14 when the flight did not pass). `run.py` calls it for its own worktree only while the owner's switch file is on. Contract: `harness/README.md`, "Trimming old flights".

Full history: `done/todo-and-known-bugs-v15.md`.

---

## LOOP-MOON-TOUR-DRIFTS: a looped flight between two moons left one of them further behind on every launch [BUILT 2026-12-24 and 25, with stations and bases and from another planet, every lane green; OPEN: the limits below; mission loops and supply routes, low]

- 10 of 20 Jool tours come in from the far side of Jool (`not-inbound`): the ship arrives at the right time, but its icon jumps at the edge to the turned way in. So do a few launches of a tour's further ships.
- A tour keeps the old wait when a lap of its slowest moon does not fit between two launches (Kerbin to Bop, then a landing on Tylo), when it touches the air or ground of the planet itself, or when it starts at a moon.
- Station tours: (1) a start at a station tilted by more than a few degrees finds few launches (at 3 degrees about 1 lap in 50); a way out is to let the coast start from the station's real plane. (2) After a flight from another planet, two stations round one moon, a station and the ground of the same moon, a station round the planet itself and a third station after the destination are refused and keep their windows. (3) The later docked waits of such a run are not cut. (4) The dearer burns after 20 years without a launch are rated for 40 Kerbin years only. (5) Working out such a route again takes 0.2 to 0.4 s.
- Some tours stop launching for good once their moons are too far out of line: Laythe, Vall and Tylo after about 320 Kerbin years, Tylo to Vall, Bop and Pol after 138, all five moons of Jool after 168. The loop then shows no ship.
- Still on the old timing: a flight between a moon and the moon of a moon (Outer Planets, Tal to Polta).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-START-STILL-WAITS-AT-THE-EDGE: a few looped launches from the ground still wait beside their planet, or step at a moon on the way [FILED 2026-12-24 with step 5.1 of `plan-one-launch-planner.md`; most shapes FIXED by 2027-01-02 (1.0.7); mission loops and supply routes, low; OPEN: the rest]

- What the player sees: the ship lifts off up to a day early and stands beside its planet, just inside its edge, until the window. The owner wants no such wait (2026-12-24 11:12 and 11:15). A start straight from the ground no longer does it: it lifts off at the hour that points it the right way (`Reaim/GroundLaunch.cs`, `plan-reaim-moon-launch.md` 19).
- Fixed, each measured on made-up flights: a stop at the Mun, at Minmus or at both, stations round Kerbin and the moons first (tilted, stretched, several), stretched or tilted stations at the other planet, a stage still falling at the end, a pass by the Mun or Minmus on the way out (LP-10, FFL-10 and V32T green 2027-01-02).
- Still keeps whole days, each named in the log (`ground launch ... keeps whole days: reason=`): a flight that meets a station in orbit (`launch-station`) or passes a moon (`launch-moon`) of the launch planet where the flight is not timed for both, one with something recorded there after the ship left (`launch-data-after-exit`), and one that would skip a window for want of the day of room it needs (`no-room`). A launch that still waits for one of these keeps whole days for a falling stage too. A flight from Moho's ground with its big burn round the Sun is not aimed at all (`loop=refused reason=launch-launch-day`). The run an older loop still finishes keeps its old times by rule.

What is left, seen on made-up flights, each as it was before the fixes ("x times" is the size of the step against the size of that body's space):

- Past the Mun or Minmus on the way out:
  - a station of Kerbin tilted by a degree or more and then past the Mun to another planet: 9.9 times the Mun's space, and 1,500 km beside the station (`tour: a-station-and-more-in-one-piece`);
  - loops only, past the Mun to a station of Duna and on to an orbit round Ike, and past the Mun to a station round Ike and down to Duna: 9.9 times, the second docks 290 km beside the station;
  - a station of Kerbin and a visit to an orbit round the Mun: one step of half the Mun's space at its edge.
- From or by way of Minmus and the Mun:
  - from Minmus to Pol's ground one launch in ten as it leaves Minmus (4.3 times), and a start on Minmus to the ground of Gilly (1.2 times Gilly's);
  - from a Minmus station to Jool 2.5 to 3 times as the ship leaves Minmus, on some launches, depending on the day it was flown;
  - Mun station, a station of Kerbin tilted by 3 degrees, the ground of Minmus, Duna: launch 7 of 40 steps by the size of the Mun's space at its edge;
  - not timed at all, 760 km or more beside a station: a start at one of the two moons and by way of the other; both moons, the other planet, and a moon or a Kerbin station on the way home;
  - the ground of Minmus out of a low orbit tilted by 20 degrees;
  - a Mun station that goes round against the turn of the Mun on a tilted orbit, then the ground below it: the looped ship lands up to 96 km off and jumps there (row `kerbin-mun-backward-station-mun-ground-duna-orbit`); on a level one it leaves the station up to 4.7 km beside it;
  - a Minmus station on an exactly level orbit and then the ground of Minmus: a push of a few m/s tilts the station, the flight is then not timed at all, and the ship under way is not drawn;
  - the undock from a station round Kerbin tilted by 0.1 degrees steps by 2.4 to 2.6 km on some launches where the ground of the Mun or Minmus comes next, 6 km from a station round the Mun where its ground comes next (the ship leaves on the turned path, the station does not turn; LOOP-LEAVES-A-STRETCHED-STATION-ACROSS).
- At the other planet:
  - Duna's ground and then an orbit round Ike (1.0 of Ike's space), and the ground of Duna by way of Ike, which turn together, to Kerbin (one step the size of Duna's space at its edge);
  - three stops there (a loop misses the middle station by some 1,000 km), and a flight home again after two stations there;
  - a station there that is both stretched by more than 2.5% and tilted by more than some 1.5 degrees with a landing after it (the arrival turns with the ground, which carries no tilted orbit: `StationLap.IsFollowed`).
- Stations on orbits stretched by 0.4 and more, wherever they are.
- How often: a round trip with a stop near home leaves far more seldom than the same trip without one: Duna up to every 3,616 days against 1,845, Eve 8,135 against 2,730, Dres 20,006 against 8,549. A fix changes when such trips leave.
- From a Minmus station to Jool, the flight by way of a station of Kerbin tilted by 3 degrees, and how often the round trips leave: none of these three needs a changed timing rule. A start that waits at the edge needs the station or the moon in the choice of the hour, as the starts at two moons have it.
- Tests: `GroundLaunchTests.AStartThatCannotTurnWithItsHour_KeepsWholeDays`, `TourWayThereTests`, `StopsNearHomeThenOnwardTests`, `StretchedStationTests`, `StationsInARowTests`, `PastAHomeMoonTests`, the rows of `ForgedMatrixTests.ByWayOfAMoon.cs`.
- Full history: `done/todo-and-known-bugs-v15.md`.

---

## TWO-STATIONS-OF-ONE-MOON: some loops and routes to two stations round one moon still miss them, step or leave seldom [the fault itself FIXED 2026-12-31 (1.0.7), lanes FFL-188, FFL-189, FFL-192 and FFL-197 green; OPEN: the shapes below; mission loops and supply routes, low]

- Built: the ship waits at each stop until the next is in place (the row `each-stop`, "Where a wait goes" of `route-and-loop-rules.md`), also with a low orbit on the way home and with a stop at both moons. A Kerbin station some 10 km or less from the height of the low orbit, or a second ship beside it there, keeps the old timing.

Not timed, or not good (all on made-up flights):

- Two stations round the Mun and one round Kerbin that keeps step with them (400, 700, 1,500, 2,600 or 3,000 km up): the launches come every 7 to 150 days, now and then with up to 250 days between two, and some step by 28 to 41 km at the edge of the Mun's space. Two stations on tilts apart may leave far more seldom: of some 370 random made-up flights three leave every 600 to 4,000 days, once after 21 years. Two stations 30 and 33 km up on tilts 20 degrees apart ended after ten launches (year 64).
- A loop from a 122 km low orbit to Minmus stations at 101 and 95 km jumps by 745 km on one launch of 30, at the very end of the wait in the low orbit.
- Two Mun stations and then straight to a Kerbin station, with no low orbit on the way, as a loop leave every 4 to 84 days: nothing can wait on the way home. The rules let that coast take up to 5% longer or shorter (`route-and-loop-rules.md` section 6, "Home from the moon"); not built for these flights. Size: M.
- Two Mun stations, low orbit, and then a Kerbin station tilted by 10 degrees, both Mun stations again, or a Minmus station: still at the recorded places. Two Minmus stations, low orbit, home: every 29 to 234 days, one launch with 57 km at the edge.
- A flight that starts docked at a moon station and goes by the other moon to a second station of the first (Mun - Minmus - second Mun station): 572 km beside it, as before; Jool's moons too.
- A second station stretched by 5%: still at the recorded places, also with a stop at both moons (1% is in place).
- Changes no timing rule, size S to M: with a station stretched by 0.01 the search of a launch for two stations passes over some good times, so launches come later than they could.
- Changes no timing rule, size M: a supply route that starts docked at a station in a 500 km orbit, whose second station (stretched by 0.05) alone is pushed by 5 m/s at the start of a wait of 4 laps, steps by 372 km. One made-up flight, found in the review of the flights home from tilted stations.
- To do, size M: between two moons the ship turns by up to a right angle at the edge of the second one, for the part there turns to where its station is; where no time has that within reach for weeks, by up to 140 degrees (two Mun stations, then Minmus: every ten launches or so). A coast up to 5% longer or shorter, as section 7 has it for a station round the last moon, would meet the station with hardly a corner.
- Rare with both moons: a station round Kerbin tilted by 3 degrees or more and then a landing at home leaves every 118 to 210 days (the last way needs the station and the landing place at once; ending at the station it is 29), Mun station, Kerbin station, Mun ground, home every 642 days, one flight from the ground of the Mun to a Kerbin station and Minmus once in 1,846.
- From the ground of Duna to two Ike stations, and Kerbin station, moon orbit, second moon, home, as loops; two stations of a moon on different tilts and then another planet.
- One launch in nine from a Kerbin station to two Mun stations steps by 2.3 km at the undock: the coast aimed at the moon begins there.
- A low orbit tilted by half a degree or more that lies within some 6 km of the station's own (374 km up, station at 380): where the ship would have to go on for half a lap no circle leads there, and the next time it may go on is 50 to 109 laps later. One launch of 20 then comes 205 days after the one before (1 of 720 random made-up flights).
- A long stay in a low orbit with a burn into another plane in it (30 laps on each side): laps are left out on one side of the burn only, so a launch comes every 3 days instead of twice a day and the ship still flies the other 30. Before, laps were left out over the burn and the ship jumped by 2 to 8 km (`TourPlan.InOnePlane`).
- For 0.00001 s at the end of such a wait in an orbit the clock is past the wait and still in the piece before it: a frame that falls into it draws the ship where the wait began (100 km back in one made-up flight). One launch in some 2,000 at 50 frames a second (`TourLaunch.InThePieceBefore`; not new).
- 13.5 km as the ship leaves the second Mun station after weeks of waiting docked, with the stations pushed meanwhile (to a Kerbin station at 200 km by way of a low orbit at 195).
- 13.5 km at the edge of the Mun's space as the ship leaves for a Kerbin station (`kerbin-two-mun-stations-kerbin-station`, `mun-station-mun-station-kerbin-station`), under the measure the rules allow.

Full history: `done/todo-and-known-bugs-v15.md`.

---

## LOOP-BACK-AT-ITS-START-AND-ON: what is left where a loop or route visits two stations of one planet with a moon between or after them [FOUND 2026-12-31 with made-up flights, no game; the main faults FIXED 2026-12-31 (1.0.7), lanes FFL-193, FFL-195 and FFL-196 green; loops and supply routes, low; OPEN for what is left]

- Works: from a station to a moon, back to that station and on to a second one, with tilted and stretched stations too, and the same on the way out. Each dock and undock is in place, and a push of up to 5 m/s moves no ship under way.
- Open:
  - Mun station, Kerbin station, the same Mun station, a second Mun station is timed by nothing (1,590 km, and steps at the edge of the Mun's space).
  - A loop that begins in a low orbit under the first station (100 km, 1.3 laps) and then goes this way, with that station pushed by 1 m/s, docks 204 m beside it and steps by 763 m (827 m and 3 km for 4 m/s). As a route it does not.
  - A loop by a station round Ike to two stations round Duna, tilted, 80 and 200 km, both pushed by 3 to 5 m/s: the flight falls out of the timing by the moon and the ship under way jumps by 3,600 to 4,100 km.
  - A supply route home from the Mun to two stations at 150 and 300 km, tilted by 5 degrees, whose first station alone is pushed by 20 m/s or more in mid-run: the flight can fall out of this timing and the ship under way is drawn some 23,000 km off. A loop holds at 40 m/s.
- Small: (1) a push can bring the laps of two such stations so near to a repeat that they would wait over 1,200 laps; later launches are then timed by the first alone, as the rules say. (2) With the first station gone, the map orbit of a ship moving over to its place starts 9 to 38 km from the ship (`CirclingMapSegment` does not know `BeginsAside`). (3) Planning took 3 s for a level second station followed by a 500 km orbit.
- Tests: `TwoStationsOnTheWayTests`, `PushedStationTests`.
- Full history: `done/todo-and-known-bugs-v15.md`.

---

## LOOP-WAIT-BETWEEN-TWO-FLIGHTS-PLAYED: some looped flights with a long wait in them still launch only once in that time [mostly FIXED 2026-12-29 (1.0.7), lanes FFL-157 and FFL-158 green; mission loops and supply routes, medium; OPEN: the shapes below]

- The rule (`route-and-loop-rules.md` section 15): landed and idle about 10 seconds, one lap in a parking orbit or docked, more only where a landing, a dock or a launch window needs it. Built as the launch row `long-wait`, also where nobody recorded the wait.
- STILL LONG, as before: a long stop docked round the Mun and then home, one on the ground of Minmus and then home or to a Kerbin station, and one docked round Kerbin and then a station round the Mun (a launch every 200 to 250 days). Both ends of the way want their own time there. Each needs a coast flown up to 5% longer or shorter, or a shorter docked wait inside the meeting of two moons (`MoonMeeting`). Laps of a low orbit round Minmus cannot take it up: its orbit is tilted by 6 degrees, over the limit of 5 for the bend.
- Also as before, because a turn and a time do not have everything in place (found by the review; each would have flown with a step of up to 1,385 km or landed up to 34 km off): laps beside a station of the same body that is tilted so far that the flight is turned about its axis (from about 0.6 degrees at 50 km over the Mun; Kerbin at 250 km and 0.5 degrees is still cut), a landing on the Mun together with such a station there on one side of the wait, laps with a burn into another plane among them, a landing on a moon whose orbit is stretched (Ike, Bop, Pol: the ground there runs ahead of the turn, or behind it), laps tilted by more than 2 degrees, and a trip to Gilly that reaches it in less than a tenth of its lap (it would launch less often than with the wait).
- Kept on purpose: a loop whose interval the player set shorter than the flight sends several ships at a time already, so it keeps the wait and its ships (`launches-while-one-is-under-way`).
- Also as before: a long stay on another planet, a second long wait of the same flight, a wait while another ship of the mission flies (`ship-gone` and its kin in the log), a wait in which a probe is let go, and one whose cut would gain less than 6 hours.
- The log says why a wait is not cut: `long-wait: <reason>`.

Full history: `done/todo-and-known-bugs-v15.md`.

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

## TILTED-MOON-STATION-FEW-LAUNCHES: loops and routes to a station on a slightly tilted orbit round a moon launched once in days or weeks [FIXED 2026-12-25, seven lanes green; OPEN: the shapes below; mission loops and supply routes, low]

- ~~The map ghost of the leg that leaves is made 10.9 km to the side (`create-state-vector-done`) and put right by its next update 0.1 s later (LSD-24's log).~~ [FIXED 2026-12-30, 1.0.7, unit tests; LSD-24 and LSD-25 green 2026-12-31] The create read the recorded sample while every update reads the path the launch flies, and it put its orbit on the recorded clock. Both now ask `GhostMapPresence.DrawnStateVectorPath`, in the flight map and in the Tracking Station, and the create gets the launch's clock. Tests: `TiltedMoonStationTests.AMapVesselOnStateVectors_IsMadeOnThePathTheLaunchFlies` (31 points, 0 m off; the recorded samples are up to 533 km away), `StateVectorOrbitUpdatePhaseTests.Create_SeedsTheOrbitAtTheTimeItsIconIsReadAt`.
- A station round a moon and then the same moon's ground (`kerbin-ground-minmus-station-base`: every 50 h level, 153 h at 2 degrees, 299 h at 5). The turn into the station's orbit would have to end before the landing, in the low orbit (`LowOrbitWait`, which takes only level ones).
- A start at a station round the planet itself tilted by more than some 2 degrees (`kerbin-station-mun-station` 98 h at 5 degrees, `kerbin-station-minmus-station` 299 h from 5 on).
- Tours between two stations that are both tilted by 60 degrees and more leave every 110 Kerbin days and up. `mun-minmus-stations-and-home` leaves more seldom from 3 degrees on.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## MOON-TURN: flights between a planet and its own moon that are not timed, or step [BUILT 2026-12-24 to 26 (1.0.6), back to the same station FIXED 2026-12-30, lanes FFL-170 and LP-17 green (1.0.7); OPEN: the shapes below; mission loops and supply routes, low]

Not timed, or not exact:

- From the ground to a station round Kerbin, to an orbit round the Mun, on to one round Minmus and back to the station: 1,590 km beside it. From a Kerbin station to a Mun station, on to an orbit round Minmus and back to the Mun station: 498 km beside it.
- Between a Kerbin station tilted by 5 degrees and one round the Mun and back: a launch only about every 169 days.
- Docked at a station round Kerbin at the start, to the Mun, back to that station and on to a second one, as a loop: 270 to 1,730 km beside the stations (`the flight stops at another station on its way`: the dock back at the start is read only after the destination, `MissionTrip.ReturnDockUT`). A route on the same flight delivers to the first and is exact.
- Timed by the first dock or by the last ones alone, as before (measured 2026-12-30, no step at an edge): from the ground to a station round Kerbin, the Mun, back to that station, down to a base on Kerbin and up to the station once more (a loop 1,570 km beside it at the docks back; a route 13 to 370 km beside the base); and, begun in an orbit round the Mun, to a Kerbin station, the Mun, that station and a second one (the first dock 510 to 1,490 km off).
- From Kerbin's ground to a station, down to a base on Kerbin and up to a second station (made up, 150 and 300 km): the loop jumps 1,589 km and the route comes 1,718 km beside the second station.
- Two stations round the planet between two visits to the moon, three on one way, or two at the same height. With the first of two tilted by over some 2 degrees, or met from a tilted moon, only the first is timed.
- A second visit to the Mun with a landing on Kerbin in between; a round trip between two stations that began on Kerbin's ground or in an orbit round Kerbin; one that lands on Minmus and docks again after it is back.
- A way to a high station of the planet with no low orbit flown meets it only where it stood in the recording (from Vall's ground to a Jool station at 20,000 km first after 32 days, at 60,000 km after 79).
- Two steeply tilted stations line up only every few years; the rule's limit, the closest launch of 20 years (rules file section 3), is not built here.
- By design, on their old windows: a landing on a moon whose ground turns by itself, a moon that all but hangs over the planet's ground (Karen), and a loop that flies several ships at once from orbit.

Steps that are left:

- Rare: a route from a Mun station down to the Mun and back to it, whose recording is cut some seconds after an undock, with the station pushed by 5 m/s, steps by 68 km once on its second launch. On one recorded flight (two stations round Duna) the ship goes over within 188 s at 70 to 127 m/s, because a coast would cost more than the 100 m/s allowed.
- 50 to 78 km right after the undock on some launches from a station tilted by some 3 degrees with no level low orbit after it, or stretched by 0.3 to 0.4.
- Without a low orbit before the landing the path is bent by up to 44 degrees at the edge of Minmus' space.

Full history: `done/todo-and-known-bugs-v14.md` and `-v15.md`.

---

## BLUEDOG-DEPTH-MASKS-NOT-JUDGED: 22 pictures of Bluedog parts with an opening are taken and not judged [FOUND 2026-12-23 in PP-34; test tooling, no fault of the game seen, low; OPEN]

- The pack hides what lies behind an opening (a docking port, a nozzle, an airlock) with a module of its own, `ModuleBdbDepthMask`. The sweep photographs each part alone, as the root of a ship, where such a mask does not work and hides the inside too. For ReStock's module `PartParityDepthMaskRepair` puts that right; Bluedog's has other members (`members-missing`), so the case ends as the setup fault `depth-mask-unrepaired`.
- 20 cases of PP-34, the same in every flight since the first (`2026-12-23_0501`), and 2 of PP-35 on 2026-12-29 (`bluedog.mariner.louver`, not judged on 2026-12-25 either, and `bluedog.pioneer.mediumlouver`, which that sweep had for the first time). They are on the lanes' `notRun` lists, so a lane does not stop on them, and would not see a new fault on them either.
- Looked at by eye 2026-12-29 (21 of the 22 pictures; the 22nd is the twin of another): part and replay are alike but for the view into the opening, where the replay shows the inside and the test's part a hole or the white mask itself.
- Fix, if wanted: read the module's source for its member names and let the repair know them.

## LOOPED-FLIGHTS-LONG-FRAMES: the plan of a very long loop's launches is worked out in one frame, 2.4 to 3 s once at its start [FOUND 2026-12-29 in the `Frame gap:` lines of 392 test flights; the repeated 0.6 s FIXED 2026-12-30, the first plan halved 2026-12-31 (1.0.7); performance, low; OPEN for what is left]

- Seen in FFL-30 (nineteen ships from Moho to Eeloo): 2.37 and 2.98 s when the loop starts, before 5.7 to 6.7 s. Nearly all of it is `GroundLaunch.Settle`, 31 launch hours tried for each ship.
- Left: about 0.7 s of bend scans, 0.2 s of distances and 0.5 s around them in the cloud test. A rough scan with the quick transfer solver first would take away about 0.3 s more, but could choose another bend; not done. Spreading the plan over frames would not change a launch, since each window is worked out by itself. It is no small step: a loop's plan is a finished value that some 25 files read, so each would have to stand a loop whose launches are not known yet, as they do for flights past several planets (`MissionRelaunchSchedule.WorkOutUntil`, 4 ms in every 16). At that pace the ships would come some 10 s after the loop is switched on or the game is loaded.
- FFL-132 stops once for 0.47 s, 0.31 s of it Parsek's, in the tick of the route's first departure: which part of the plan's signature changes there is not looked into.
- Not Parsek's plan: LSD-18's 1.33 s (`2026-12-27_2328`) and V10's 1.77 s (`2026-12-26_1052`). Both have a `Log write stalled` line of the same length: the PC's disk kept the game waiting. The `playback=` number of a `Frame gap:` line includes such a wait, so look for that line first.
- Not looked into: FFL-146 3.79 s and FFL-92 2.61 s (beside `MissionPeriodicity` lines, possibly loading), LP-17 0.24 s, CLG-2 0.20 s, FFL-97 0.15 s. S1.9's 0.6 to 1.2 s is another matter: 243 made-up ghosts built at once.

Full history: `done/todo-and-known-bugs-v15.md`.

---

## HARNESS-LANE-BOOT-COST: every lane pays about 60 s outside its own work [FILED 2026-12-21; the shared boot and the faster verifiers built 2026-12-22, the daily tier uses them since 2026-12-30; test harness, low; OPEN for the nightly tier]

- A lane that joins a running KSP takes 16 to 26 s, alone 59 to 102 s (`run.py --shared-boot`, `harness/lib/sharedboot.py`).
- By design VN-7 flies again alone when an earlier lane of the boot printed a line it forbids.
- Left: the same trial for the nightly lanes that may share (`python tools/shared_boot_plan.py --tier nightly`), and a boot time on a quiet PC.

Full history: `done/todo-and-known-bugs-v15.md`.

---

## DESIGN-REVIEW-2026-12-23: the review of the design docs and gameplay rules [every question but S9-G2 ANSWERED by the owner 2026-12-29 and built, the texts too; OPEN: S9-G2 and one rare case; ghosts and ships after a rewind, low]

- S2-G1 (partial damage, recorder design 12.9.6): the piece that broke off and stays after a rewind to between the damage and the loss of its base is FIXED 2027-01-01 (held as a ghost until the loss, `VesselDestroyedRowTests`), flown green in lane CI-22 (`2027-01-01_2253`). What 12.9.6 lists as not covered stays so.
- S9-G2, postponed: a looped mission grows when its ship flies again. The ruled short wait is built (2026-12-29), so look again (plan item 9).
- S8-G2, second half: a linked route waits for a partner that is held by a full or empty station. Kept unless the owner objects (plan item 32). Since 2027-01-01 only for pairs made before 1.0.7 (ROUTE-LINK-REMOVED).
- Decided or known already, do not file again: a landed depot replaced by a newer ship (S7-G6; kept, owner 2026-12-29), the Log follows the loop checkboxes (S9-G5), no ghost switch in Basic (S12-G2), reserved money cannot pay for the same upgrade earlier (S3-G4) nor for a launch after a rewind, also when the timeline could repay it (S3-G3; owner ruling 2026-12-23: no purchase or launch takes funds below 0), and the price of a rolled-out ship that a rewind removes stays charged (X2-G3: a saved purchase is never taken off the timeline).
- Limits that stay: a flight from before the seat record names the owner of a seat when his stand-in flew, so such an old flight closes the owner's crash (X2-G1); a chain tip whose spot is taken keeps its ghost and waits (S2-G2, ruling of 2026-10-01); a rewind made with 1.0.6 or older kept no stored parts, so its ships stay as they are (X1-G2); lab payouts from before 1.0.7 carry no lab (S3-G1).
- Unit tests only, no lane: S4-G4, S4-G5, S11-G2, S14-G1, the crew of S2-G1, and X1-G1 in orbit.
- The questions, his answers and the state of each item: `docs/dev/plans/plan-design-review-2026-12-23.md`. The write-ups: project files, `design-review-2026-12-23/`.

Full history: `done/todo-and-known-bugs-v15.md`.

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
- a landing on a moon together with a station round it (`station-and-ground`: only the moon is timed), or a station and a second moon (only the moons are; near home both are since 2026-12-31, todo TWO-STATIONS-OF-ONE-MOON);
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

## ROUTES-FINISH-1-0-6: prove supply routes as a complete game mechanic [FILED 2026-12-16 from the owner's messages; every build step is in 1.0.6 and flown green; OPEN: the tests below and the owner's own play; logistics, medium]

The owner's rulings are in `docs/dev/supply-routes-index.md` section 5 and `docs/dev/route-and-loop-rules.md`. Gone through on 2026-12-29, item by item: nothing is left to build. What was not built, each with its reason, is in volume 15 under this id.

Still to test, each needs a flight nobody has recorded or a look in the game

- B8: a true linked pair, A to B and B back to A, dispatching in turn (IR-16 links two routes of one save). Low value since 2027-01-01: no new pair can be made (ROUTE-LINK-REMOVED).
- B9: routes on the modded installs beyond MC-6 and the Outer Planets lanes, and on the copy of the owner's own game.
- Really flown: a flight that qualifies only once it is trimmed, one that moves only stored parts, one with a ground dock before a launch to a station. All three are played today on made-up saves (RVR-26, RVR-33, LSD-15).
- A start station with a tank for the ship's fuel, so that the circling fuel is charged in the game; a career twin of the inter-body fixture.
- A look in the game at the Logistics rename field losing focus (D7).
- D4: rebuild the logistics design PDF on the PC (`python scripts/build-design-pdfs.py parsek-logistics-supply-routes-design`).

Limits that are final for 1.0.6: no crew delivery; one route per recorded flight; ElectricCharge is never route cargo; a deleted route loses the cargo it has taken; a run in flight cannot be cancelled; a route connects by docking port or claw only.

Done when: the list above is done and the owner has flown routes at stations, between moons and to another planet in his career without filing a new route bug.

Full history: `done/todo-and-known-bugs-v14.md` and `-v15.md`.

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

## LAUNCH-SITE-MOD-SUPPORT-PRIORITY: support launch-site, build-anywhere and colony mods, in the owner's order [FILED 2026-12-16 from the owner's request; ranks 1 and 2 (Kerbal Konstructs, KSC Switcher) BUILT 2026-12-22, lanes KKS-1 and KSW-1 green; KSC Enhanced BUILT 2026-12-28, lanes KSCE-1 and KSCE-2 green; ships built at a base (rank 3 and USI Konstruction) BUILT 2026-12-28, lanes PP-149 and PP-150 green 2026-12-29; the rest waits for the owner; mods, launch sites, logistics, medium]

- The ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/launch-site-mod-support-priority.md`. Left, in order: 4 colony mods (MKS colonies, Pathfinder, Kerbal Colonies), 5 Kerbal Konstructs facilities, 6 Ground Construction, 7 3D printing.
- KSC Enhanced (owner request 2026-12-28), on every Kerbal Konstructs site and copied building. Fix: a start names the site the ship was launched to or stands on, before the stock name a copied pad or runway writes; the price and refund of a site are filed under its name instead of as a cheat, and the extra money for a recovery near an open site has its own row; a destroyed copied building is named by its site, and reopening the site or the mod's "repair all" files the repair, so it is not knocked down again. Limits, the mod's own: a ship on a copied pad can count as standing on the stock pad.
- Not measured: a site pack with many sites (Kerbin Side Remastered has no public source, so take KSC Extended), and Real Solar System with KSC Switcher.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ROUTE-DOCKED-TIME-IN-RUN: time docked at a middle stop is replayed by a supply route and counted in one run's length and its cadence [FILED 2026-12-13 from owner ruling R15; DONE for ground stops 2026-12-23 and for stops in orbit 2026-12-27, every lane green; OPEN: the owner's question below; logistics and missions, low]

- Open, for the owner: turn also where the run ends sooner but the stop is longer than circling makes it (rules file, section 4, Open).
- Stays as it was, with the reason in the log (`afterDock=`): a first leg from the ground or from the start station (rules file, section 3, Open), a tilted next station the turned path does not meet, two stations on nearly one orbit, which pass each other too seldom (`station-stay-recorded`, `station-trio-recorded`), a stop on the ground or another body on the way, and a flight of which another ship flies on beside the docked one.
- Known limits on a path turned with the station it leaves (`TurnedAfterDock`): a nudge of the station ahead in the last 10 minutes before the dock makes the ship step once: up to 65 m for 300 m (105 m at the same moment on the recorded path); a ship too late to make its time up (about 20 s for an approach of 40 s, after a push that held the route) flies its last seconds into the stay, as on the recorded path; between moons, a nudge of the next station that carries it past the approach's limit by the time of the dock (300 m of orbit at Minmus, days ahead) is still missed, by 28 km when the ship was docked at the time (136 before) and 88 km when it was on its way (as before).
- Kept as recorded for good (2026-12-29: no recorded flight has one, and each would need its own timing rule; reopen with a recording), each with its reason in the log: a ground stop between two flights (`flight-before-and-after`), one whose run before it cannot be read (`run-before-unread`), re-aimed routes and station ladders; for looped missions also a mission that ends docked, a stop before a flight on a loop with no launch window, and a loop whose copies overlap (`overlapping-copies`). Rows `BaseStay` of the flight matrices.
- A stage dropped before a stop and still falling while the docked time is left out jumps ahead in its fall by that time.
- No flown recording has a ground dock before a launch to a station (LSD-15's fixture is derived), so the docked pair on the ground is not seen there.

Full history: `done/todo-and-known-bugs-v14.md` and `-v15.md`.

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

## LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26: the small cases that finished entries left behind [FILED 2026-12-26 from the todo tidy; each entry's full text is in `done/todo-and-known-bugs-v14.md` under its id; ghosts, map, mission loops, supply routes, low]

None of these was reported by the owner. Most were found by made-up flights or by reading the code. A line that is taken up gets its own entry.

**Replayed ships and the watch**

- LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS, to be shown to the owner one by one: a ship docked with no recorded place beside the station; the short moments at a dock, undock or EVA on the map, at the Space Center and for the further ships; the mother ship during a landing that waits for its ground.

**Loops and routes, near home**

- LOOP-WAY-DOWN-STEPS-BEHIND-SEVERAL-STATIONS (mostly gone 2026-12-31, 1.0.7): the landing is exact, but the way down begins with a step where no pass within one turn of the body has a coast of at most 100 m/s onto it: 2 of 64 made-up loops that end on the ground or at a base after stations (12 km), none of 64 routes. Steep last orbits were not measured again (before: 58 km from one tilted by 20 degrees, 94 km after a second station with e 0.2).
- GROUND-ON-THE-WAY-LEFTOVERS: two made-up loops of about 125 that land between stations. One from the ground to A and B, down, up to B and out to an orbit, with A and B on nearly the same lap (3,125.8 and 3,133 s), is refused as too rare (once in 184 million s) and lands up to 987 km off, as before. One with A at 219 and B at 228 km has one launch in 472 days. The first timing of such a loop round Moho, whose day is long, takes about 1.2 s once (0.05 to 0.15 s elsewhere). A loop between two such stations that never lands could leave twice as often with the wider limit used here (59,000 s for 117,571 s on LSD-23), but moving a station then shifted its launches by 0.1 s, so it keeps the limit it had. A route whose first station is gone altogether (not only moved) is timed to none while it waits, so a run in the air then ends at another time; it is as before when the station is back. Found 2026-12-30 and 2026-12-31.
- LOOP-SAME-STATION-TWICE-LEFTOVERS, from the review of PR 4120: a station on an orbit with e 0.05, the Mun, the same station and home jumps 86 km on the way home on the third launch; a low orbit, K tilted by 5 degrees, the Mun, K and on to station L misses L by 1,000 to 1,900 km.
- LOOP-DOCK-WITH-OWN-STATION-NOT-LINED-UP: a late ship is hidden for its last seconds (28 s on one made-up flight), and until the dock the station's recorded piece is drawn beside the live one (up to 11 km on `depot-route-recorded`).
- LOOP-DOCK-AT-A-BASE-UNTIMES-THE-FLIGHT: a route from a station round Minmus to a Mun base steps by 12.7 of the Mun's spheres.
- TWO-STATION-LAPS-BESIDE-A-LANDER: a loop from a station that lands on the way to another station is not timed (`station-not-usable`).
- ROUTE-ENDS-BEFORE-ITS-DOCK: a looped mission with one station still takes the timing error to both sides.
- MOON-TO-PLANET-STATION-ONCE-A-LAP: a flight from a moon to such a station and back (Minmus base, every 50 days) needs the same tie at both ends (`MoonRoundTrip`).
- STATIONS-OF-TWO-MOONS-SELDOM: every 42 days on average; about 5 to 9 with the circling the owner decided (at most 2% fuel, rules file section 7), not built.
- LOOP-BACK-TO-THE-SAME-STATION (fixed 2026-12-27): when the way in from the meeting to the dock is shorter than 20 s and twice the lateness together (51 s for a ship 15.6 s late), a route that ends at the second dock still stops drawing its ship short of the port. Not flown: the second launch of the flight FFL-61 flies, which that lane does not wait for.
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

**Recordings nobody has flown yet, so no lane covers the fix in the game** (looked at again 2026-12-29: each needs a flight by hand, the unit tests hold the fixes)

- ROUTE-GROUND-PAUSE-PER-DOCK: the same two ships docking twice on the ground at one stop (the archived text has the lane's steps).
- LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING: launch, dock, undock, at least one orbit on rails and a landing at home, as a supply route.
- ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED: a real push of the docked pair during the recorded flight.

Fixed or closed since then, and taken out 2027-01-01: the other lines, in volume 15.

Full history: `done/todo-and-known-bugs-v15.md`.

---

## LEFTOVERS-OF-FINISHED-ENTRIES-2027-01-01: the lanes still owed and the small cases that finished entries of 1.0.7 left behind [FILED 2027-01-01 from the todo tidy; each entry's full text is in `done/todo-and-known-bugs-v15.md` under its id; low; OPEN]

Nearly all were found by reading the code or on made-up flights, not by the owner. A line that is taken up gets its own entry. Limits that were accepted for good stand only in the archived text.

**Test flights still owed**

- REVERT-LOSES-CHAIN-SHIPS-AFTER-THE-FLIGHT: a lane for a ship that a saved flight docks to, looked at in the scenes after a reverted flight. Unit tests only so far.
- DEBRIS-GONE-UNTIL-ITS-DOCK: a flight that lets a piece go, a second flight that docks with it later, a rewind to before both. The log must show `Ghost coasts past its end for the later recording` (or `stands where it ended`) for the piece.
- DOCKED-PAIR-GOES-ON-IN-THE-WRONG-MISSION: RDK-8 passes either way, because the tanker's mission is the last one in its save. It needs that save with the tanker's `RECORDING_TREE` before the station's.
- BURSTPQS-SUPPORT: BurstPQS together with Parallax Continued, covered by GGH-2, MRW-18 and FW-34 at their next run on the copy of the owner's game.
- LAUNCH-CLAMP-REFUND-UNLEDGERED and OTHER-SHIPS-MILESTONE-TAGGED-TO-THE-FLIGHT: two career faults from the owner's playtest of 1.0.6, fixed with unit tests; no lane flies either.
- LOOP-RELEASED-SATELLITES-LEAVE-EARLY: SAT-1 is green but reads the map only early in a run; the fix shows late in one.
- USI-KONSTRUCTION-AND-MKS: Extraplanetary Launchpads' pads and survey sites on the ground.
- SHIP-STANDING-ON-A-SHIP-MOVED-OFF: a Starship on its tower's arms, and a ship on a floating ship.
- LOOP-COUNTS-FROM-0-AFTER-A-STATION-LOADS: FFL-42 with its changed log pattern.
- FAR-WATCH-DRONE-OFF-AT-WARP: no lane has a far watch at 10,000x over a stretch fixed to a turning planet. A tighter bound on the drone's `maxDevM` in FW-45 and FW-14 needs a reading flight.
- DISCARD-DELETES-OLDER-BUNDLED-EVENTS: a discarded visit to a mission whose older, cut flight holds career events. Unit tests only.
- Unit tests only, seen in no flight: MAP-STAND-IN-NAMED-AFTER-THE-LAST-FLIGHT, ROUTE-DUNA-DOCK-GOES-BACK-A-LAP, LOOP-TWO-STATIONS-ON-ONE-ORBIT-THEN-A-PLANET, LOOP-MOON-FLIGHT-THAT-BURNS-ON-THE-WAY-HOME as a loop, the refused texts and the hover of ROUTE-EVERY-COLUMN-REMOVED, a part torn off in the frame of a dock with a background station (SHIPS-LOST-UNPROVEN-SHAPES), two points of WARP-TO-REAL-LEFTOVERS (the last flight of a chain whose place is taken is tried again; the target marker on the hull), and a scoop on a ship far away during a jump (SPACEDUST-SCOOPS-NO-ROUTE).

**Recording, rewind and ships**

- REFLY-DISCARD-AFTER-A-CRASH-KEEPS-THE-DEBRIS: with the attempt in the side slot and another flight's merge dialog open at a scene exit, that dialog's Discard does not look in the side slot (rare, by reading).
- DRAINED-FUEL-BACK-AFTER-A-REWIND: a valve opened in the first second of a scene that opens on a saved ship reads as already open, so a visit with nothing else is dropped. A background ship that goes on rails near the player drains on without an event, for 100 s at most.
- DRAIN-VALVE-VENTS-NOTHING-ON-A-REPLAY: the push of a drain valve has no engine event, so the Mission Profile likely shows that stretch as a coast.
- CRASHED-FLIGHT-LOST-BY-THE-NEXT-SHIP: opening a parachute, a rotor craft lifted only by an action group or a custom axis, and a drive key held since before the switch are not taken as the first change to the other ship, so the crashed flight waits for the next change or the end of the scene (by review).
- JUMP-RIGHT-AFTER-A-SPAWN-LOSES-THE-MINING: with the ore tank already full, a drill whose ground check still misses switches off again in such a jump.
- UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT: a warp of a single step makes no checkpoint (`ShouldSkipDuplicateWarpCheckpointEvent`); it mattered only for a moved ship.
- FALSE-MISSING-SCIENCE-ON-A-SECOND-COMMIT: a second commit whose recording completed a contract or a milestone could log the same kind of false line for money and reputation; no log shows one.
- REFLY-FIRST-PIECE-STAYS: when the split fails twice (a fault in the program), a piece with older history stays whole.
- QUIET-SHIP-LEAVES-KERBAL: the ship's quiet end is still cut from under a kerbal outside from an earlier flight whom the player flew on before switching to the ship (his recording has no `EvaCrewName`), and under a second kerbal who is over 350 m away while the ship is on rails.
- SHIPS-LOST-UNPROVEN-SHAPES: a decoupler and a second seat on one key in one frame; two kerbals who leave a rover no flight records on one key (only the one with the focus is recorded).
- SEAT-LEFT-UNRECORDED-KERBAL-TWICE: a kerbal whose ship is destroyed in the very frame he is thrown out gets no recording.
- END-FACTS-NOT-SAVED: a flight that ends destroyed says nothing of what it used, and a ship whose last kerbal left has no crew list at its end.
- EXPERIMENT-OF-A-DROPPED-VISIT-LOST-AT-A-REWIND: leaving in the moment before stock empties an experiment that can be run again still drops the visit.
- OWN-SHIP-CONSTRUCTION-SHOWS-LATE: a part attached to a ship in the background is not watched for its own changes (a lamp, a panel) until the ship's next recording.
- WARP-STARTS-A-RECORDING-WITH-RCS-ON: propellant that SAS burns with RCS during physics warp still starts a recording at the end of the warp.
- DISCARD-NAMES-DELIVERIES-OF-THE-WHOLE-MISSION: a visit that writes on into a committed recording, with no switch segment of its own, logs no deliveries (log only).
- DISCARD-DELETES-OLDER-BUNDLED-EVENTS: a save an older build wrote during such a visit still loses the held-back events at a discard.
- SECOND-PIECE-STARTS-BEFORE-ITS-SECTION: in a flight saved before the fix, a ship of its own is drawn twice for that moment.
- WARP-TO-REAL-ROOM-LARGER-THAN-THE-STATION: the gate that refuses a Warp because a ship outside the group stands in the place still reads spheres, not hulls.

**Watch and map**

- WATCH-CUT-AT-A-HELD-LAUNCH: a mission with overlapping copies, and a flight whose next ship leaves before the last one is home, still end the watch at once when the next launch is held.
- WATCH-LANDED-GHOST-FAR-FROM-SHIP: at 1000x a watched looped ship can go in and out of the physics range each frame, and each change writes a `Watch focus` line (log only).
- WATCH-REFUSED-WHILE-THE-SHIP-IS-BUILT: a recording past its end that ended on an orbit at another body answers with the body of its last sample. Without effect today: only two dropped stages have that shape, and Watch takes no debris.
- MAP-BRIDGE-OVER-A-LONG-COAST: the burn after a coast starts one sample late on the map (2.8 s, 8.2 km in the case seen), because the orbit takes the point they share; the curve closes the gap.

**Loops**

- LOOP-MINMUS-MISSED-BY-A-TILTED-ORBIT: a stage that falls to the ground or is destroyed on the way still holds the ship to its recorded path; supply routes keep the old times.
- LOOP-TOUR-LEAVES-OUT-A-BIG-BURN: of two big burns between the same two planets only the stronger is kept.
- LOOP-LANDING-FROM-A-LEVEL-ORBIT-KEEPS-LAPS: laps stay when another ship of the mission is in that orbit, past a moon from an orbit stretched by more than 2%, or where the coast would cost more than 100 m/s or go lower than the ship flew.
- LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP: a way down with no coast of 30 s steps by up to 1.2 km where the wait ends, and the Space Center still draws the recorded path.
- LOOP-LEAVES-A-STRETCHED-STATION-ACROSS: over to the own path beside the station, as before, where the coast would cost more than 100 m/s, on a tour whose every launch has a path of its own, with several ships of one flight at once, and where the flight waits beside the station after its undock.
- LOOP-SLIDES-HOME-FROM-A-TILTED-STATION-IN-SECONDS: the slide TO a station begins at the ship's last burn or later, which is the rule, so a short last coast makes it faster than 30 m/s.
- LOOP-BASE-AND-BACK-WITH-A-PROBE-NOT-A-TOUR: a loop to two bases (Duna, then Gilly) and home comes to an edge about 100 spheres off; a mother ship and its lander that let the probe go on the way home miss Kerbin.
- LOOP-TILTED-MOON-AND-PLANET-STATIONS: a stage dropped on the coast to such a moon that flies on into its space drifts off its ship (37 km in 10 minutes at Minmus).
- LOOP-DIRECT-FLIGHT-JUMPS-PAST-ITS-PLANET, LOOP-SHIP-STANDS-PAST-LAST-PLANET, LOOP-SHIP-LEFT-ON-THE-WAY-STAYS-INSIDE: a stage, probe or carrier left behind on the way still stands still or jumps along its orbit round the Sun where the loop clock waits or leaves laps out (by reading).
- LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET: a flight past two or more moons, past a moon of a moon, or a launch on which moon and landing place never fit is turned for the landing alone and steps at the moon's edge.
- LOOP-OWN-SHIP-TAKEN-FOR-A-LIVE-STATION: a ghost with one sample of its own is gone for a stretch of one Minmus landing of the career, 2.8 s after an undock.
- LOOP-RUN-FINISHED-FORGETS-ITS-OWN-SHIPS: two kinds of run that only the update from 1.0.6 makes, once (by reading).
- LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT: a pair of stations waited for at their recorded places keeps its docked stay, and so does a stay before or after a leg to a moon or planet.
- SEVERAL-MOON-STATIONS-DOCKED-WAIT: two stations round one moon on a tour past another planet, a start at a moon, and a stage or probe left round the planet during the stay.
- SEVERAL-MOON-STATIONS-DOCKED-WAIT: when a push of a station makes a loop need more ships, as many launch windows stay empty as ships are added, once (2 of 9 where 4 ships become 6; 2 windows to Jool are some 2 Kerbin years). Fix: at the hand-over give the first free windows to the added ships (`AddShips`, `TryBuildShip`, `FromItsNextOwnWindow`); the archived text names the test that shows it.
- LOOP-LANE-LEAVES-BEFORE-THE-END: the career missions 36, 41, 44 and 51 get no lane until the calculated check gives their last events a time.
- LOOP-TWO-STATIONS-ON-ONE-ORBIT-THEN-A-PLANET: when one of the two was just pushed, the ship slides over to it fast on the next launch.
- LOOP-MOON-FLIGHT-THAT-BURNS-ON-THE-WAY-HOME: a flight to several moons of one planet is not covered.
- ROUTE-STAGE-OF-THE-CLIMB-HOLDS-THE-LAUNCHES (routes too): a stage let go within some 20 minutes of the edge leaves no launch method, one let go in the hours after the burn rare launches. Flights with stations do not take such a stage along on the new coast yet.

**Supply routes**

- ROUTE-SHIP-MOVES-WITH-A-PUSHED-PLANET-STATION: with several ships under way at once, the further ones still go with the station they left (visual, by reading).
- SEVERAL-MOON-STATIONS-DOCKED-WAIT: a ship on its way to the planet when a station on a steep orbit (20 degrees and more) is pushed is often drawn elsewhere between the planets at once, by up to 1.6 million km (13 of 16 computed pushes; with orbits of up to 5 degrees 58 of 256 ships).
- TURNED-APPROACH-NOT-LED-AT-A-LATER-DOCK: a flight that lands on a moon and docks in orbit round it turns its aim without the moon's uneven pace: nothing at the Mun, up to some 400 m at Minmus (by reading).
- MINER-BACK-AT-ITS-STATION-NOT-OFFERED: a miner that carried a docked rover, let a kerbal out and in again, mined and then left the rover behind loses what it mined. A flight that started docked and whose docked leg was cut when it was saved makes the depot pay for mined ore (design 19.4).
- MINER-ROUTE-HAS-NO-MINING-SECTION: fuels other than liquid fuel and oxidizer burned on the way out and made again below the launch amount are not counted.
- ROUTE-REFINED-CARGO-FRAME-RESIDUE: a route that starts at one of its own stops carries no slack for ore mined and refined after that start. No recording has that shape.
- MINED-RUN-PROOF-THROUGH-FAR-WATCH: a ship whose recording does not go on after the watch stays unproven until it does; a drill started and stopped again within 5 seconds of the return is not counted.
- ROUTE-WARP-TO-NEXT-RUN: a Send on a route with a flat schedule may still offer the warp while its one ship is on its way; the warp then ends by itself.
- ROUTE-HOLD-SAYS-THE-EXPECTED-ORBIT: a base on the ground says how far away it is, not the coordinates of its place.
- STOCKALIKE-MINING-EXTENSION: six of the pack's seven drills are not flown in a route.

**Replays, how they look**

- GHOST-STOPS-IN-A-SHORT-HOLE-BESIDE-AN-ORBIT: two cases read in the code and not measured: the attitude in a wait at the end of a recording's last orbit, and the map line of another ship on rails across a landing wait.
- REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT: a step of up to 8.9 m where a coast crosses into another sphere of influence; a ship recorded beside a neighbour on rails whose orbit holds no attitude may be drawn hundreds of metres aside (computed, not checked in the game).
- HULL-ASIDE-IN-MID-COAST: coasts more than 100,000 km from the body, re-aimed launches and flights without points beside the coast keep the small offset.
- BREAKUP-EXPLODES-THE-WHOLE-SHIP-EACH-STEP: debris still appears some frames after the break.
- CHUTE-LANDING-ESTIMATE-WHILE-OPENING: a canopy opening to half counts as half open at once; stock and RealChute canopies opening on one ship read no drag.
- TEXTURES-UNLIMITED-SUPPORT: painted parachute canopies keep the default look; a stock variant changed in flight that shows other meshes changes only its materials.
- HEAT-CONTROL-AND-FOUR-PACKS: the faint second lamp of Lithobrake's two legs stays at a fifth of its brightness.
- WILD-BLUE-MOTIONS, each cosmetic: the roof lamps of the Bison cab are white instead of slightly yellow in one picture; the cargo lift's cables, the gas turbine's smoke, the scrolling pictures of Buffalo 2's reactor and warp core and the Avatar radiator's glow and spray are not drawn; the lift's Fine Control buttons and a joint speed set in the actuator window are not recorded; a joint given a new target out of physics range (only by another mod) may turn the wrong way round; PP-160 can not unfold the Bison jump jet.
- FLEXIBLE-DOCKING-TUBE: the replayed tube has a slightly different shade; the cause was not traced.
- DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD: a frozen kerbal's seat is empty in the cabin view, and the Cryofreezer's outside doors stay shut.
- RECORDINGS-TAB-FIRST-PASSES-DRAW-EVERY-ROW: the first opening of the tab takes 59 and 75 ms once per game start; no single large part is known in it.
- G3-MAGNET-BOOTS-ON-HULLS: a flag on a hull shows on no replay and is gone after a rewind; a kerbal on a second ship beside his own can be kept against his own ship, which shows only when the second one turns.
- SUNK-WORKS-MARITIME: a tank whose vent is left open out of the water, or with its flow switched off, sprays on; foam switched in flight shows as at the start; the sounds of pumps, flooding and sonar are not replayed; gear put on or taken off shows from the next recording on.

**Unit tests**

- FORGED-FLIGHT-TIMES-BY-ROUNDING: a dozen other made-up flights depend on the last digits for when they burn; the rule for all of them would move about ten flights and their tables.

---
