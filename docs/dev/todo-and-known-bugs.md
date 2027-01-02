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
- `done/todo-and-known-bugs-v15.md`: the 1.0.7 work (loops, routes, ships after a rewind, mods), 2026-12-26 on. Archived 2027-01-01.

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
  - Flown 2027-01-02 on 7fea24440a: ten lanes PASS. SPO-1 (`2027-01-02_0619`) showed the ship beside the wreckage and the kerbal asked for, and EX-2 (`2027-01-02_0624`) a ship whose place was free; both were red by the lane and are repaired (`autotest-status/2027-01-02-ship-returns-onto-wreckage.md`).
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

## ~~ROUTE-PRIORITY-AT-A-SHARED-DEPOT: a busy supply route empties the depot, and a rare, important one never gets to run~~ [ASKED 2027-01-01 by the owner; supply routes; BUILT 2027-01-01, unit tests; flown green in H60 `2027-01-01_2254`]

- Asked: "if we have a high cadence route which takes all the fuel from a depot.. and a low cadence but important route that never gets to run.. i think priority is needed". Ruled on a card: "Always".
- Cause: each ship was checked alone against the cargo of that moment, and the priority number decided only between two runs due at the same instant.
- Fix: the depot keeps one full load of each route with a higher number; a less important ship leaves, or loads on its way, only when its cargo fits above that (`RouteKeptCargo`, `RouteOrchestrator.Kept.cs`). In tanks too small for everything the first half of the wait is free.
- The number may be negative now, and the window shows the higher one as the more important. The saved key and its order are unchanged, so no format step; a build before 1.0.7 reads a negative number as 0.
- Equal numbers, the default: the new code returns at once.
- Rules: logistics design 6.5 rule 9; `docs/dev/route-and-loop-rules.md` "Several routes at one depot"; numbers and the plan in `docs/dev/plans/plan-route-priority.md`.
- Found in its review and fixed before the merge: a ship on its way lost what its start depot had promised it while a later depot kept a load; the asking ship counted as filling the important route's station; a linked pair of an older save could stop for good. Then, from three more sides: a shortage forgotten after an F9, a rewind or a docking at the depot, and counted for every cargo; full container slots read as room; circling fuel given away; half a second for one check with 30 routes (plan section 8).

## ROUTE-PRIORITY-SAME-INTERVAL-STANDSTILL: two routes with the same interval at a depot too small for both loads, and the less important one never leaves [FOUND 2027-01-01 in the review of ROUTE-PRIORITY-AT-A-SHARED-DEPOT; supply routes, low; OPEN, follows the rule as written, the owner decides]

- Tanks too small for both loads are free in the first half of the wait for the important launch. With equal intervals (or one a multiple of the other) the less important ship always leaves in the same half, so in the second half it never leaves. Also when the important route's station is always full and its ship never leaves either.
- Worse when that route fills a second depot of the important one out of the first: then the important route waits for the second depot for good too. Seen with 800 and 200 to load, a tank of 1,000, both routes every 10 days.
- The waiting row names the route the load is kept for, and giving both the same number ends it.
- Ways: nothing is kept from a route that fills a depot of the important one; or the first launch of a less important route after each important launch counts as being in the first half. The second costs the important route up to every second launch in such a depot.

## ROUTE-PROMISED-CARGO-LOST-WHEN-A-PICKUP-IS-SHORT: a supply ship on its way loses the cargo its start depot promised it while a pickup further on is short [FOUND 2027-01-01 in the review of ROUTE-PRIORITY-AT-A-SHARED-DEPOT; supply routes; OPEN, read from a played case, not seen in a save]

- A route starts at depot D with 300 and loads 100 more at E on its way. While its ship flies, E has less than 100. Another route launches at D in that time and takes the 300; when E has filled up again the first ship finds D empty at its dock and is held.
- Cause: `RouteOrchestrator.ReserveForEarlierShips` reserves only for ships whose checks pass now (`WillFly`), and a short pickup fails the whole run, not only its load at E. So since 2026-12-24, with any priority.
- Fix to try: a pickup source that is short drops only the ship's share there, while it is still on its way; the dock judges it.

## ~~CREW-SEATS-NAME-A-STAND-IN-AS-HIS-KERBAL~~: the view through a kerbal's eyes can go over to his stand-in when both are aboard [FOUND 2027-01-01 reading the code; FIXED 2027-01-01 (1.0.7); watch, visual, low]

- What the player sees: a kerbal comes back to a ship where a stand-in holds his place, so both are aboard. In the cabin view both are called by the kerbal's name, and when one of them changes cabin or climbs out the view can go with the other.
- Cause: the recorded seats (`Recording.CrewSeatings`) and the ship snapshots write a stand-in under the name of the kerbal he stands in for. The snapshots keep the pair (`PARSEK_SEATED_STANDINS`), the seats kept nothing.
- Fix: the seats keep a stand-in's own name too (`CabinSeat.StandsInFor`, new optional keys `standIns` and `standIn`, no format bump), and the cabin view and the follow go by own names (`CrewOwnNames`). A stand-in's view is now called by his own name.
- Limit: a flight recorded before this has the names but not whose seat is whose. With both aboard the stand-in gets the first of the two seats.
- Tests: `CrewSeatingTests`, `WatchKerbalFollowTests`; lanes IVA-2 `2027-01-01_2229` and EVA-30 `2027-01-01_2232` green. Design: `docs/parsek-flight-recorder-design.md` 4.15, `docs/dev/design-far-watch.md` 7.12.

---

## ~~LOOPED-SHIP-DRAWN-TWICE-IN-A-WAIT~~: a looped or route ship that waits where two of its recordings meet is drawn by both [FOUND 2026-12-31 in FFL-196's log; FIXED 2027-01-01 (1.0.7); mission loops and supply routes, visual, low]

- What the player sees: a looped ship waits in orbit for its next start, for 6 hours in lane FFL-196. Its lamps light twice as bright. The hulls cover each other. The Space Center has the same fault.
- Cause: the end of a recording is inside its window and inside the next one's (`GhostPlaybackLogic.IsLoopUTInMemberWindow`), which is right for a clock that runs on, but a launch can wait on that very moment. In FFL-196 it is a place where the optimizer cut one flight. The map chooses the later one by itself.
- Fix: each window names the recordings that take its ship over (`MemberWindow.TakenOverBy`, `MissionLoopUnitBuilder.WithSeams`), and a ghost whose clock stands at its end goes off once they are drawn (`GhostPlaybackLogic.IsTakenOverAtItsEnd`), in flight and at the Space Center. A watch goes on to the next recording when the wait begins; where it cannot, it stays and the watched ghost with it.
- The dry replay had it for 22,800 s of launch 0 of FFL-196's flight, rows 8 and 9; now row 9 alone. Lane FFL-196 green `2027-01-01_2237`. Tests: `SeamHoldMatrixTests.AShipThatWaitsWhereTwoRecordingsMeet_IsDrawnOnce`, `SeamCarryTests`, `WatchAcrossDockTests.LoopUnit_WaitAtTheVeryEnd_*`, `UnitMemberPlaybackCharacterizationTests.UnitMember_AtTheVeryEndOfItsWindow_*`.

---

## ~~LIVE-FLIGHT-AT-A-REWIND: a Re-Fly drops the flight being flown, a Rewind refuses it, a Warp to time saves it in any state~~ [FOUND 2027-01-01 by the owner's question on a Re-Fly started in mid-flight; rewind, high; DONE 2027-01-01, unit tests; lanes LVF-1 (`2027-01-01_2107`), LVF-2 (`2027-01-01_2054`) and WTT-3 (`2027-01-01_2122`) green]

- Owner, 2027-01-01 20:48: "save it, but same limitations as stock game puts on exiting / switching during flight or while driving etc. with the same dialog / notifications about crashing etc." 20:49: "compare the scenarios exhaustively, maybe we need a common solution". On the card, 21:07: "Refuse, in KSP's words".
- Was: a Re-Fly loaded its rewind point over the running flight, which was gone, launch cost and all. A Rewind said "Leave the flight first, then rewind". A Warp to time left the flight whatever it was doing, so a ship in the air was saved with a crash as its end.
- Now one rule for the three (`LeaveFlightSettle`): where stock refuses to switch ships (in the air, under thrust, moving on the ground, about to crash, on a ladder) nothing starts and the message is stock's own ("Cannot rewind while flying in atmosphere."). Else the flight goes on the timeline as flown so far, or is dropped when it holds nothing. It is asked at the click and again after the question, because the game runs on behind it. The question names the saved flight, and a course that ends in the ground.
- A crashed flight that waits is saved first by a Rewind too; "Merge or discard your last flight first" is left for auto-merge off.
- Order: gate, stock, the empty flight, whether the save would close the picked separation, the commit, then `persistent.sfs`, then the rewind. The write comes after the commit because a rewind carries over the Parsek node of that file. When the trip does not start after the save, the ship flies on in its saved mission.
- Unchanged: a running Re-Fly is never saved by this rule (its Merge or Discard is the player's), and a Rewind after a crashed attempt still ends the attempt. Restart leaves only the attempt.
- Left: a Mission Rewatch starts at the Space Center only, so it meets no live flight.
- Tests: `LeaveFlightSettleTests`, `RewindFromFlightTests`, `ReFlyStartWaitingFlightTests`.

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

## ~~REWATCH-STOPS-BEFORE-THE-LATER-MISSIONS: a Mission Rewatch of a flight saved as several missions ends before its dockings~~ [FOUND 2027-01-01 by the owner (log on the PC, `logs\steam-playtest-2027-01-01_1705`); missions and rewatch, medium; FIXED 2027-01-01, lane MRW-35 green]

- Should: a flight is one flight, however many missions an older version saved it in. The Missions window lists it once, and a Rewatch plays it from the launch to its last end.
- Was: each mission had its own row, and the Rewatch of the launch ended where its first mission ended, before the ship docked.
- Built, the rows (missions design 7.7): one row per such flight, the launch's; loops and selections made before keep what they fly. `MissionFlight`, `JoinedFlight.GroupsOf`, the optional key `flightTreeId`. Tests: `MissionFlightTests`.
- Built, the visit (rewatch design 17): the launch's row is asked, entered and watched as the whole flight. A later mission's greyed Rewatch says where its launch is; it said that the ship flew before Parsek recorded it. Tests: `MissionRewatchJoinedFlightTests`.
- Built, the watch between two missions: the saved flights hold no link there, so nothing told the watch that the ship goes on. It now asks the joined view (`JoinedFlight.SeamAfter`, `TakenOverBy`): the ship coasts, the camera stays on it, and no real ship comes at the first mission's end, in a Rewatch and in an ordinary watch. Tests: `JoinedFlightSeamFollowTests`, `JoinedFlightReplayTests`.
- Also fixed: the row and the Log of a ship that was already flying when its recording began said `Launch`.
- Fixed before it landed (review): the parts were matched by vessel number too. A ship a replay put back and the player flew on has another one, so the flight fell apart again and a loop of it flew only its first mission. The launch id alone decides now.
- Fixed before it landed (first flight of lane MRW-35): a ship with no tank and no battery stores no cargo manifest, and that read as "cargo unknown", so its missions were never joined, also not for a supply route. The ship itself now says that it carries nothing. Test: `AShipThatCarriesNothing_IsJoined_AndOneThatCarriedNothingBeforeIsNot`.

## ~~MAP-STAND-IN-NAMED-AFTER-THE-LAST-FLIGHT: the map shows a waiting ship under the name and on the orbit of the ship that takes it last~~ [FOUND 2027-01-01 in the same log; map, low; FIXED 2027-01-02, 1.0.7, unit tests]

- Seen once: in the visit a depot that a miner docks with much later had the map row `Ghost: <the miner>` on the miner's last orbit, built before the first docking (`Chain map stand-in built before the first claim: ... evidence=recorded`).
- Cause: the chain's map stand-in was built from the chain's last recording. Before the first docking that is another ship on another orbit. Where the rewind holds the ship, its own hull and row are shown and no stand-in is built (`ShowsHeldShipOfChainOnMap`), so this needs a ship that exists by a recording only and that nothing else draws.
- Fix: until the first claim the stand-in takes the name and the orbit of the ship's own last recording (`ParsekFlightSpawnHost.ResolveChainStandInRecording`); at the first claim it gives way to the tip's. Where that recording left the ship in no orbit, or the ship has none and the tip is another ship, nothing is drawn until the claim (`Chain map stand-in waits`).

## REWIND-READS-AN-OLD-DEPARTURE: a ship without a recording leaves too early, or not at all, after a rewind in two rare cases [FOUND 2027-01-01 in the review of PR 4291, by reading; rewind, very rare, low]

- An F9 keeps the list of when unrecorded ships left the world (`LoadReconcilePolicy.DecideUnrecordedDepartures`). A ship that was destroyed or recovered, and that the F9 brought back, keeps its old date beside the real one, so a later rewind to between the two takes it out of the world.
- A ship held for a crew pickup that leaves the world by itself after the pickup: the search for its next use (`ParsekScenario.NextUseOfHeldShip`) reads the recordings and not that list, so the ship comes back real at the pickup and nothing takes it away on the day it left.

## ~~SPACEDUST-SCOOPS-NO-ROUTE: cargo gathered with SpaceDust's scoops never makes a supply route~~ [FOUND 2027-01-01 on the owner's question about SpaceDust and SpaceDustNext; logistics, mod support, medium; FIXED 2027-01-01, unit tests; lane MINE-25 green `2027-01-01_2217`]

- Should: cargo the environment gave the ship during the recorded flight is mined cargo, whatever gathered it (supply routes design 19.2.2, item 3).
- Was: a flight that scooped gas and delivered it was refused, "Cargo gained with no recorded source". Parsek opens a harvest window for a `BaseConverter` only, and `ModuleSpaceDustHarvester` is none. A Parsek time jump gave a running scoop nothing, because it keeps no clock to catch up.
- Fix: `GasScoops.cs` names the module's members and reads its switch, its rates and its heat; the recorder opens, closes and samples a window for it like for a drill; while it is on the gases have no limit in `PlausibleRates` (a resource a refinery aboard makes too keeps its limit where the scoop finds none of it) and their read rate goes to `UncappedRates`, for the edge slack; `ConverterJumpPolicy` lets the mod's own code gather for the time of the jump. `SupportedModTable` checks the members, so an update of the mod that renames one is reported.
- Far Future Technologies' atmosphere and exosphere scoops carry the same module and are covered. SpaceDustNext and SpaceDust Unbound are configs and need nothing.
- Tests: `GasScoopTests`, `RouteAnalysisEngineTests.AnalyzeTree_ScoopRun_HarvestOrigin_DeliversAllItGathered`, lane MINE-25 on `modded-nertea`.
- Limits: a flight recorded before this has no window for its scoop and stays refused; a ship far away during a jump is unit-tested only.

## ~~ROUTE-EVERY-COLUMN-REMOVED: a route says how often it runs in its details only, as a time~~ [ASKED 2027-01-01 by the owner; supply routes; BUILT 2027-01-01, unit tests; flown green in RVR-30 `2027-01-01_2129` and GUI-25 `2027-01-01_2135`; the refused texts and the hover are unit-tested only]

- Asked: "i think the Every column is not useful and we should remove it; we let Every in the dropdown area of the route - and I think we should show it there in Basic also; but we need to clarify what 2x, 10x etc. means; because it can be misinterpreted as 10x more often". Of the wordings offered: "Show the time only". On priority: "we should probably show it also in Basic UI mode".
- Built: the column, its sort and the seam's sort token `interval` are gone. `Runs every:` in the details (`LogisticsWindowUI.Detail.cs`, `DrawCadenceStepper`) holds the text field the column had, so a time can still be typed; on launch windows it names the windows. It and `Priority:` draw in Basic too; `LogisticsRouteTuning` keeps Runs, Unlink, Flights used and the manual-looping clause.
- Found on the side and fixed: on a list of launch windows (`ZeroDriftSchedule`) the old `2x (every 2nd window)` was wrong. There the setting is the least time between two runs, and a route at 2x could still take every window. The line says `window` and `at least 4h 0m apart`.
- Found in GUI-25's pictures and fixed: a paused route on launch windows named the old time between two runs for about a second after a click, because its row reads the launches of the last look and the next look waited for the route tick. `RouteCadence.ApplyMultiplier` now looks at once (`RouteStaySwitch.SwitchIdle`).
- The time box takes one form only, `1y 3d 2h 4m 5s` with any part left out (`RouteCadence.TryParseDurationText`), keeps no other characters (`SanitizeDurationText`), is centred, and has the line's hover, which says the form. Before, a number without a unit read as seconds, and the box had no hover.
- The saved keys are unchanged, so no save format step.
- Rules: `docs/parsek-logistics-supply-routes-design.md` section 0.9 ("Default N = 1").

## ~~ROUTE-LINK-REMOVED: no more linking of two supply routes into a round trip~~ [ASKED 2027-01-01 by the owner; supply routes; BUILT 2027-01-01, unit tests; flown green in GUI-25 `2027-01-01_2033`]

- Asked: "do we really need it? usually supply runs are limited by available resources and trip cadence", then "ok, remove it".
- Gone: the `Link round-trip...` button of a route's details, its partner window (`LogisticsWindowUI.LinkPicker.cs`, `PickerWindowLayout.cs`), its rows in the Esc table and the Basic close set, and the seam's `UiAction op=picker`, which had nothing else left to open.
- Kept: a pair an older save holds takes turns as before and has `Unlink` (Advanced) and its note. The partner gate, the saved key `linkedRouteId`, the hold reason and the Trim rule for linked routes are unchanged, so no save format step.
- Lanes make a pair with `RouteCommand action=link` (GUI-25, IR-16). Without `partner=` it takes the first other route with no partner (`TestCommandRouteCommand.FirstUnlinkedPartner`).
- Rules: `docs/parsek-logistics-supply-routes-design.md` section 9.

## ~~QUIET-SHIP-LEAVES-KERBAL: on a replay the ship goes from under a kerbal who is still outside~~ [FOUND 2027-01-02 in the pictures of lane EVA-33, `2027-01-02_0029`; recorder, medium; FIXED 2027-01-02, unit tests; lane EVA-34 PASS `2027-01-02_0213`]

- Seen: Valentina stands, golfs and jumps on the hull of Kerbal X until UT 491. On the replay the ship goes at UT 433.9 and she does the rest alone in space.
- Cause: a ship that only coasts has its quiet end cut 10 s after the last thing it did (`RecordingOptimizer.TrimBoringTail`), so that the real ship is there soon. The cut looks at the ship's own recording alone, not at who is still recorded beside it. The real ship then came 45.6 m further back, because the player's own ship was in its place (`OrbitSpawnClearance`).
- When: only a ship whose end orbit is a recorded one is cut (`TailMatchesTerminalOrbit`), and only its time on rails records one: time warp while the kerbal is outside, or a kerbal flown over 350 m away (stock `VesselRanges.orbit.pack`). With neither, as on a ladder at 1x, the cut is never due.
- Not the boots: any kerbal outside in orbit, and a ship that has just undocked from a station. Without another ship in the way the real one comes in the same place, so it is seldom noticed.
- Fix: the quiet end stays for as long as another recording of the flight is beside that ship, by its Relative sections or, for a kerbal outside, by both recorded places (2.5 km), then goes with it (`RecordingOptimizer.RecordedBeside`, read by `CommittedListOptimizer.TrimBoringTailsForOptimization`). Rules: recorder design 9A.5.
- Price: a station or a probe that a ship of the same flight has just left becomes real when that ship is out of range (2.5 km), not 10 s after the undocking.
- Flights committed before this keep their short ship: a committed recording is not changed.
- Left, low: a kerbal outside from an earlier flight whom the player flies on, before switching to the ship, has a recording without `EvaCrewName` (`SwitchSegmentBuilder`), so only a Relative section ties them together. The ship's segment is the younger one and no section can name it, so its quiet end is still cut.
- Left, low: the same for a second kerbal (the one tied to the ship only by both places) who is over 350 m away while the ship is on rails: the ship has no samples to read its place from then, so it is kept until she passed 350 m.
- Lanes: EVA-34 (no mod, the flight ends in time warp). Its first flight ended at 1x on the ladder and EVA-33's fourth (`2027-01-02_0110`, `_0116`, b7847bc4) never came to the rule: both PARSEK-FAIL on its log line with the ship in every picture. EVA-34 was changed to reach it; EVA-33 takes each end. EVA-34 `2027-01-02_0156` (e8d7b3a5) then showed the fix at work: the ship was cut at UT 461.3, where the kerbal's recording ends, and not at about 434. Still PARSEK-FAIL, on the lane's own two patterns, which asked for an uncut ship; the ship's recording runs 0.2 s longer than hers. Both patterns are corrected, a moved cut has its own log line, and `2027-01-02_0213` (c8df2322) is PASS: cut at 461.3 instead of 433.9. EVA-33 `2027-01-02_0224` (c8df2322) is PASS too: cut at 491.1 instead of 433.9.
- Tests: `TailTrimBesideTests`.

## ~~G3-MAGNET-BOOTS-ON-HULLS: on a replay a kerbal in magnetic boots keeps the pose he had before he stood on the hull~~ [2027-01-01, the owner installs the mod and asked what it needs from us; recorder, medium, looks only; FIXED 2027-01-01, unit tests; lane EVA-33 PASS `2027-01-01_2243` and `2027-01-02_0029`]

- The mod: G3 Magnet Boots 0.8.2 lets a kerbal stand, walk, golf, weld and jump on a ship's hull in space. What it does and how Parsek sees it: `docs/dev/mod-compatibility-notes.md` -> "G3 Magnet Boots".
- Should: what the kerbal did is what the replay shows (recorder design 4.16).
- Was: the mod's three states of `KerbalEVA` were unknown to `EvaMotionRules.ByState`, so nothing was recorded on the hull and his ghost floated on with waving arms. Welding from a hull was recorded as welding afloat, because he is not landed there. His place was right: it is kept against the ship near him, also while that turns or burns.
- Fix: the three states are recorded as standing, walking (in the direction he walks) and jumping, and the stock construction states he enters from a hull as those of a kerbal on his feet (`EvaMotionRules.IsOnHull`).
- Also fixed, a flag on a hull (an option of the mod, off by default, which it calls work in progress): it stays a vessel of its own and goes round with the ship, but was recorded as a flag at a spot over the ground, which a replay would have left standing in the sky. No flag event is recorded for a flag that moves over the ground (`ParsekFlightSurfaceCapture.HasNoFixedPlace`).
- Corrected 2027-01-01: the mod has code that makes the flag a part of the ship with `Part.Couple`, and this entry said that it does. Its 0.8.2 clears the mark that code waits for just before (`docs/dev/mod-compatibility-notes.md`). Parsek is ready for a release that mends it: that coupling is no docking and no flag event (`ConnectionProducerClassifier.IsFlagSetOnShip`, `FlagIsPartOfShip`).
- Also blocked, asked for by the owner 2027-01-01 ("block that action in parsek if you can"): taking down a flag that is part of a ship. No such flag comes from 0.8.2 (see above); the guard is for a release that mends it, or another mod. Stock's `FlagSite.PickUp`, the one end of `Take Down`, `Pick Up` and a failed planting, calls `vessel.Die()`, which here is the ship with everyone aboard. `FlagPickUpCapturePatch` refuses it when the flag's vessel has more than one part (`FlagPickUp.RefuseAsPartOfShip`), with one message. Flags on the ground and the rest of the mod are left alone.
- Left, low: a flag on a hull shows on no replay, and after a rewind it is gone. A kerbal on a second ship beside his own can be kept against his own ship, which shows only when the second one turns.
- Flights recorded before this keep the floating pose: their recording does not say he stood.
- Tests: `EvaMotionRecordingTests`, `CoupleEventRecordedVesselTests`, `SurfaceCaptureUnitTests`; lane EVA-33.

## ~~SUNK-WORKS-MARITIME: the parts of Sunk Works Maritime replay as in the real flight~~ [asked by the owner 2027-01-01, "yes" to full support in 1.0.7; BUILT 2027-01-01, unit tests; lanes PP-190 to PP-193 on the new install `modded-sunkworks`, green 2027-01-01]

- Sunk Works Maritime 1.4.4 with its WildBlueCore 1.7.1, read from source. None of its code, models or pictures are in Parsek: the bubble's look and the gear are read from the installed mod at run time.
- Was: a player-shaped boat hull would have stood in its default shape and colours, the supercavitator without its bubble and jets, a reversed engine with its jet the wrong way, the thruster's screw still, a ballast tank without its vent, divers without fins, tanks and breathing packs.
- Boat hull (`WBIModuleProceduralHull`): a kind of its own in `ProceduralPartShape` / `ProceduralPartCopy`, drawn by the mod's own mesh builders on a copy of the part. Its colours are `WBIModulePartSubvariants` choices. The spawn check and the standing-ship note read its real size.
- Recorded as poses of `ModPartModuleTable`, no new event type: reverse thrust, the bubble's size (`SupercavityModule`, negative while the player hides it), the venting of a ballast tank. The screw (`WBIAquaticRCS`) follows the recorded thruster, so old flights have it too.
- Divers' gear (`WBIModuleWearableItem`, WildBlueCore's, so any mod that uses it): `GhostWornGear`, from the inventory in the snapshot, on the same bones, with stock's packs hidden where the mod hides them (never the jetpack).
- Also WildBlueCore's `ModuleParafoil`, a stock parachute by another name: its saved state is read like one.
- Under water nothing new was needed: a flight that ends there comes back at its recorded depth, never below the sea floor (`ResolveSplashedSpawnAltitude`, SUB-1), and the swimming clips of kerbals are recorded. The mod puts its ballast back from the save by itself.
- Tests: `SunkWorksTests`, rows in `GhostSeamHandoverStateTests` and `ProceduralPartShapeTests`; the in-game cells `SunkWorksGhostTests`.
- Left, low: a tank whose vent is left open out of the water, or with its flow switched off, sprays on in the replay (the mod stops the spray, not the vent); foam switched on or off in flight shows as it was at the start; the sounds of pumps, flooding and sonar are not replayed; gear put on or taken off during a flight shows from the next recording on, as stock's packs do.

## ~~ROUTE-WARP-TO-NEXT-RUN: warp to the start of a supply route's next run~~ [ASKED 2027-01-01 by the owner, to check routes by watching them from start to end; supply routes; BUILT 2027-01-01, unit tests; flown green in RVR-37 `2027-01-01_1915`]

- Asked: a button `Warp to next...` among a route's details buttons ("put it under Rename / Delete"), "a soft time warp like we use for Rewatch, stopping at 1x right before the route run starts"; then `Watch` follows the run.
- Before: the details named the next run's date, and the player warped there by hand and had to slow down in time.
- Built: `RouteRunWarp` (driver, `Controllers/`), on the rewatch jump's own drive (`RewatchJumpDrive.DecideTick`), ticked by `ParsekScenario.Update`, so it works in every scene the Logistics window opens in. `RouteRunWarpPlanner` (pure) says where it stops. `RouteRunWarpHooks` (`Logistics/`) is the window's way to it. The next launch comes from one place, `RouteOrchestrator.TryGetNextLaunchUT`, and is read again twice a second, so a launch that moves moves the stop.
- Rules: `docs/parsek-logistics-supply-routes-design.md` section 8, "Warp to next...".
- Found on the side and fixed: a warp key the game ignores (a dot typed into a text field, a lock of another mod) ended Parsek's own warp and left its rate on. Both this warp and the rewatch jump now end only on a key the game acts on (`ParsekWindowWarpKeys.StockReadsAWarpKeyNow`).
- Known small case: a Send on a route with a flat schedule may still offer the warp while its one ship is on its way; the warp then ends by itself with `the route has no next run any more`.
- Tests: `RouteRunWarpTests`. Seam `RouteCommand action=warp-next`. Lane RVR-37.

## ~~NEAR-CAMERA-50KM: the near camera followed a replayed ship up to 200 km from the player's own~~ [OWNER RULING 2027-01-01: "i think we can be conservative with always 50km and if i need a greater limit i will say so"; watch; BUILT 2027-01-01, unit tests; its re-timed lanes flown green 2027-01-02, GS-8 red only on SECOND-PIECE-STARTS-BEFORE-ITS-SECTION]

- Should: up to 50 km from your ship the near camera, past it the far watch. When your ship cannot be left alone the watch ends there and says why. W steps through the ships within 50 km of the one you watch.
- Was: near to 190 km, and to 200 km when the far watch was refused. The far watch handed back at 150 km. W looked within 200 km of the active vessel. In the near camera the ground, the light and the precision are those of the player's own ship, which is what leaned the picture in WATCH-LANDED-GHOST-FAR-FROM-SHIP.
- Built: takeover 50 km, hand-back 30 km, the near watch's own exit 55 km (`FarWatchDecisions`, `WatchModeController`), `design-far-watch.md` 8.4. Docks are seen by the near camera as before, which has the ship from 30 km.
- A replayed ship that only flies past yours keeps the far watch down to 5 km (30 km before, `FarWatchPass`), else the view would change hands twice on every pass.
- A far watch costs a supply run with mining nothing either: MINED-RUN-PROOF-THROUGH-FAR-WATCH.
- Tests: `FarWatchStep3Tests`, `FarWatchPassTests`, `FarWatchGroundViewTests`, `FarWatchTakeoverGateTests`, `FarWatchOverlapCopyWTests`; 36 lanes re-timed and the new MINE-26 (`autotest-status/2027-01-01-near-camera-50km.md`).

## ~~MINED-RUN-PROOF-THROUGH-FAR-WATCH: a supply run that has mined lost its proof to a far watch~~ [FOUND 2027-01-01 while building NEAR-CAMERA-50KM; watch and supply routes, medium; FIXED 2027-01-01, unit tests; proven in game by MINE-26 `2027-01-02_0013`]

- Should: watching a far ship costs a supply run nothing (owner ruling V1 of 2026-11-28, `design-far-watch.md` 7.4).
- Was: the hand-over voided the run's manifest, because nothing measured what the drills make while the ship waits.
- Fix: the manifest and the open harvest window are held in memory over the watch (`FarWatchRunCarry`) and given back to the recorder that goes on with the same recording on the same ship, with the window open over the whole watch. Nothing is read at the return then, so what stock works off for the time away falls inside the window. With no drill running at the hand-over, one started right after the watch is counted from the return, for a run that had not mined before too. The recording and the save say unproven all the while, so a switch, leaving the scene, a dock, a lost part, a quit or a crash leaves the run as before.
- Left: a ship whose recording does not go on after the watch (nothing on it changes) stays unproven until it does. A drill started and stopped again within the 5 seconds after the return, before the recording goes on, is not counted.
- Tests: `FarWatchRunCarryTests`, `RouteRunManifestCaptureTests`; lane MINE-26, which ends with a route from the mining site.

## ~~WATCH-REFUSED-WHILE-THE-SHIP-IS-BUILT: Watch on a ship that has just come near took it to be at the planet or moon it came from~~ [FOUND 2027-01-02, lanes V7M (`2027-01-02_0328`, `_0331`) and V17M (`_0320`, `_0323`) INVALID(driver-gate); watch, low; older than PR #4279; FIXED 2027-01-02 (1.0.7), unit tests; green in V7M `2027-01-02_0428` and V17M `_0425`]

- What happened: a replayed ship nearer than 50 km is drawn, and its parts are built over several frames when it comes near, so for a part of a second after a time jump, a warp or the crossing of 50 km it is near but not there yet. For that moment Watch read the body the ship had when it was last placed, far away: the log has `sameBody=F evidence=cache-current ghostBody=Jool activeBody=Vall ... hidden=F` at 11.9 km. A player who pressed Watch then got the far watch for a ship next to him, or a greyed button where his own ship cannot be left alone. The lanes press it 0.02 to 0.1 s after the jump and were refused.
- Cause: the cached body counted as current for every ship the distance does not hide; it is so only once the ship is built and placed.
- Fix: `WatchModeController.IsGhostNotPlaced`: a ship that is hidden by distance or has no mesh yet answers from its own path, as one hidden by distance does since WATCH-REFUSED-ON-STALE-BODY-50-120-KM. The far watch's horizon reads the same rule. Seen in review, left: a recording past its end that ended on an orbit at another body answers with the body of its last sample; only two dropped stages of 1,050 fixture recordings have that shape, and Watch does not take debris.
- Older than the 50 km limit: on main the same press after a jump to less than 50 km was refused too. The lanes never showed it, because they watched from 110 to 180 km, where the ship is hidden by distance. V7M's third press was "already watching" on 2026-12-26 because the near watch of its second launch ran on; since the limit its first two launches are far watches that the lane itself ends, so the third is a new watch.

---

## ~~FAR-WATCH-STOPS-THE-DRILLS: after a far watch the drills of the player's own ship stand still~~ [FOUND 2027-01-02 in the first flight of MINE-26 (`2027-01-01_2318`); watch, medium; FIXED 2027-01-02, unit tests; proven in game by MINE-26 `2027-01-02_0013`]

- Should: the ship is as the player left it when a far watch ends. Running drills run on.
- Was: all four drills of the rover ran when the far watch took over and were off when the rover came off rails again. Nobody had touched them, and nothing said so.
- Cause: the ship is unloaded for the watch and loaded again beside ground that is still being built, and a drill whose raycast misses the ground on a step of normal length switches itself off (stock `ModuleResourceHarvester.PrepareRecipe`, decompiled 1.12.5). The same check stops the drills of a ship Parsek spawns (`SpawnedHarvesterRestore`). That the raycast missed here is concluded from the code and from those flights: the log of the first flight does not hold the drill's own message. In the second one the rover was put away with all four drills on, all four were off after the return, and the fix, which takes only drills stopped for want of ground contact, started all four.
- Fix: the drills that run when the far watch takes over are noted, and the ones that lost the ground are started again once the ship has stood for 2 s, with their clock put back to where they stopped, so no time is lost. One that lost the ground in the frames before the unload is marked running in the unloaded ship, or stock would skip the whole time away for it. A drill that stopped for heat, power or want of ore stays off, and so does one the player stops himself.
- Left: stock does the same to any ship it loads or takes out of warp while the ground is not there yet (MINE-19 on the owner's miner). That is stock's and not touched.
- Tests: `SpawnedHarvesterRestoreTests`; lane MINE-26 (0.783 Ore over 445 s, the drills' full rate, 313 s of it with the rover put away).

## ~~WATCH-LANDED-GHOST-FAR-FROM-SHIP: a watched ship on the ground, far from the player's own, is shown with a leaning, turning picture and no real ground~~ [FOUND 2027-01-01 by the owner, pressing Watch on a harvester route on Minmus from a depot in orbit; watch, high; FIXED 2027-01-01, unit tests; lanes FXC-1 `2027-01-01_1724` and PP-74 `2027-01-01_1741` and FFL-43 `2027-01-01_1759` PASS, near and far watch level in all three; FW-25 `2027-01-01_1831` PASS for the refused case]

- The log is on the PC, `logs\steam-playtest-2027-01-01_1744\` (17:34:40). The miner stood on Minmus. The player sat in a depot in a 50 km orbit, 50 to 170 km away, so the near watch was used and the far watch (from 190 km) never was.
- Should: the horizon camera is level at the ship you watch, and a ship on the ground stands on the ground.
- Was, the picture: stock reads the frame of its horizon camera from the active vessel (decompiled 1.12.5 `FlightCamera.GetCameraFoR`, `FlightGlobals.GetFoR`), in a near watch the player's own ship. Up at the depot is not up at the miner: up to 139 degrees off on so small a moon, and turning as the depot goes round.
- Was, the ground: stock builds the real ground round the active vessel only (`PQSMod_CelestialBodyTransform.OnPreUpdate`, `PQ`), and switches it off with that vessel high up. Under the miner there was only the flat far picture of Minmus.
- Fix, the picture: while the camera is on a ghost the horizon is read at the ghost (`WatchCameraHorizonPatch`, `WatchModeController.ReadWatchCameraFrame`), and every place that turns a view into camera angles reads the same frame.
- Fix, the ground: a watched ghost under 10 km over the ground and 40 km or more from the player's ship is followed by the far watch, whose camera drone has the real ground with it (`FarWatchGroundView`, `design-far-watch.md` 8.4). It goes back to the near watch within 30 km of the ship, like any far watch since NEAR-CAMERA-50KM. A ship standing on the ground keeps the far watch also while the player's ship passes over it, if never nearer than 5 km. When the far watch is refused (the player's ship is not safe on rails), the near watch goes on as before, and it is not asked again until the ghost has been higher or nearer or Watch is pressed: asked each second, the view would have jumped by itself the moment the player's engine stopped.
- Tests: `WatchGhostHorizonTests`, `FarWatchGroundViewTests`, `FarWatchTakeoverGateTests`, `RouteRunManifestCaptureTests`, the dry flight of `ReplayLaneSpecTests`. Lane FFL-43 is the owner's case (the player in a station 50 km over the Mun, a ship landing at a base 78 to 93 km away) and now asks for the far watch for the ground and a level picture. FXC-1 and PP-74 watch a splashdown 50 to 76 km from the pad, so the far watch takes their last kilometres now. FW-25 has a ship that cannot be left and a low ship 114 km away: refused once, not asked again.
- Left: at 1000x a watched looped ship can go in and out of the physics range each frame, and each change writes a `Watch focus` line (17:38:13 to 15 in the same log). Only log noise.

## ~~OWN-SHIP-CONSTRUCTION-SHOWS-LATE: a part a kerbal attaches to a ship of his own flight shows on the replay only when he boards~~ [FOUND 2027-01-01 in the owner's playtest (drain valves put on his station); recorder and ghosts, medium, looks only; FIXED 2027-01-01, unit tests; flown green in EVA-32 `2027-01-01_1736`, EVA-11 `2027-01-01_1652` and EVA-25 `2027-01-01_1654`]

- Should: EVA construction changes the replayed ship at the moment it happened (recorder design 13.10 item 6).
- Was: four drain valves, one of them taken off and put back: all six changes were refused (`Foreign construction change not recorded: reason=ChangedVesselIsTreeMember`). On the replay each valve vanishes from the kerbal's hand and all four stand on the station when he boards, 29 to 64 s late.
- Nothing was lost: the real station, the saves and the next recording of the station have the valves, and a ship nobody boards gets its end snapshot taken again at the commit (`TryRefreshStableTerminalSnapshot`).
- Cause: the gate of 2026-10-15 was made for claims. A ship the flight records needs no second claim, and its end snapshot carries the change, so it was left alone. The ghost-shape event of CONSTRUCTION-GHOST-NEVER-CHANGES-SHAPE (2026-10-16) was then added only behind that gate. A taken-off part with a joint of its own did go on time (its `Decoupled` event); one without (a drain valve) did not.
- Fix: the ship's own recording gets the same ghost-shape event, with no cargo partner and no claim, also while the kerbal waits for his first change. A part put back can be recorded as breaking off again (`ForgetDetachedPart`; cargo partners had the same gap).
- Also fixed, the part in his hand: 13 of 14 holds began with a sample 0.9 to 2 km away, where stock builds a part taken from an inventory before the pointer is near the kerbal, so a replay drew the valve flying in. The recorder waits until it is within construction range, and playback skips such samples in older flights.
- Also fixed, for a recording cut in two around the work (`RecordingOptimizer`): a part attached after the cut was drawn from the start of the first piece, and one taken off and put back before it was gone in the second.
- The flight that showed it keeps the late valves: its recording never noted the moments. The fly-in is gone from it too.
- Left, low: a part attached to a ship in the background is not watched for its own changes (a lamp switched, a panel opened) until the ship's next recording starts.
- Tests: `ForeignInventoryTransferTests`, `HeldPartTrackTests`, `BackgroundPartEventAuditTests`; lanes EVA-32 (new) and EVA-11 (held part near him).

## ~~DROPPED-STAGE-ENGINE-LIT-AGAIN-AFTER-A-CUT: a stage dropped with its engine burning is noted as burning again in later pieces of the flight~~ [FOUND 2027-01-01 in the owner's save, by the recording check after his playtest; ghosts, low; FIXED 2027-01-01, live-proven by GS-14]

- Should: what left the ship does nothing on its later recordings.
- Was: a cut restates the state of every engine at the start of the second piece, and `RecordingOptimizer.BuildTransientStateSeeds` does not read `Decoupled`. So an engine whose last event is an ignition was lit again there although its stage was gone: 15 such seeds in 9 of 794 recordings of that save. No flame showed, because the part is not drawn, but its sound hangs on the camera point and not on the part, so in air it could play. Found by reading, not heard in a game.
- Fix, in playback, so flights already cut are right too: an engine or thruster event above zero on a part the ghost has lost is not applied (`GhostPlaybackLogic.IsFiringOnAPartThatLeft`; the apply line says `ignored-recorded-signal`). The recordings keep their seeds.
- Tests: `PartEventApplyCharacterizationTests.AnIgnitionOnAPartThatLeft_LightsNothing`; lane GS-14, on `dres-orbit-recorded`.

## FIRST-LOAD-AFTER-AN-UPDATE-READS-EVERYTHING: the first load with a new build of Parsek takes 33 s in a career of 754 recordings and 103 saves [FOUND 2027-01-01 in the log of the owner's playtest; performance, low: once per update; not fixed]

- 18.7 s went into the recordings and 13.6 s into reading all 103 saves again: the list of LOAD-SLOW-MANY-SAVES is thrown away when another build wrote it (`SaveReferenceListFile`, `reason=other-build`).
- Later loads of the same build read only the saves that changed.
- On purpose so far: what the scanner collects may change with a build, and a list written by other rules could let a kept file be taken for unused. So it costs this once after each update.
- Fix idea: key the list on a version of its own that moves only when what it holds or how it is read changes, with a test that fails when the scanner changes and the version does not.

## ~~BIG-SHIP-SNAPSHOT-HITCH: recording a ship of about 180 parts stalls 25 to 28 ms every 10 s~~ [FOUND 2027-01-01 in the log of the owner's playtest; performance, low; FIXED 2027-01-01 (owner, 23:14 Romania, on a card: "Stop it"; it replaces his pick of 2026-12-12 to leave the copy alone, made on ships where it took 3.5 ms); lanes MINE-2 and CX-7 green]

- Should: recording a large ship costs no visible stutter while nothing happens.
- Was: every 10 s of game time the recorder copied the whole ship (`RefreshBackupSnapshot`, "periodic") in one call on the main thread. Measured in that log: 36 copies of 25 ms or more in one session, up to 56 ms, no garbage collection in any; mean 27 ms at 182 to 186 parts, 18 at 127, 17 at 107, 5 to 7 at 36 to 52. About 0.15 ms a part, 97% of it stock's `BackupVessel` and `ProtoVessel.Save`. Another cause than RECORDER-SNAPSHOT-BACKUP-SPIKES (`done/todo-and-known-bugs-v12.md`), which was garbage collection.
- For a ship nothing read the copy. It is the end snapshot of a recorded vessel that is gone when the capture is built, and only a kerbal who boards gets there (`VesselSwitchDecision.ChainToVessel`). A destroyed ship takes its own copy in `OnVesselWillDestroy`, a dock copies both ships before they join, every other stop copies the ship that stands there.
- Checked too: the copy is never written to a save (after F9 or a crash the ship comes from the save's vessel list and the recorder takes a new start copy); a packed ship got no timed copy before either; a split copies both halves from the live ships; a ship that breaks up part by part had its last timed copy replaced by the one at its destruction already.
- Fix: the timed copy is taken only for a recording that started as a kerbal (1 part, under 1 ms), or while there is no copy yet (`PeriodicBackupIsNeeded`). What is recorded is the same.
- Left: should the copy at a destruction fail (never seen: 0 of more than 1,100), the end snapshot is the one of the recording's start, not one at most 10 s old.
- Tests: `FlightRecorderExtractedTests.PeriodicBackupIsNeeded_OnlyForAKerbal_OrWithNoCopyYet`; lanes MINE-2 (a ship: `periodic=0`) and CX-7 (a kerbal who boards: one or more).

## ~~REWIND-STRIPS-AN-EARLIER-LAUNCH: a rewind takes a real ship out of the world because the same craft was launched again later~~ [FOUND 2027-01-01 in the owner's Mission Rewatch of a Minmus miner (Steam, main 74dfce2f6a; log on the PC, `logs\steam-playtest-2027-01-01_1705`); rewind, high; FIXED 2027-01-01, lane RLH-12 green]

- Should: the rewound world holds every ship that stood in it then. A station a later flight docks with is held and drawn until that docking (recorder design, ghost chains).
- Was: the launch save held the depot in orbit, pid 4128370813. The strip removed it "via holder-replays" on account of a transporter launched 2,000,000 s later from the same craft file, which carries the same pid. The miner flew up to an empty place; the chain logged `not loaded in scene - nothing to ghost`.
- Cause: KSP bakes the pid into the craft file and gives a new launch another one only while a ship in the world has it. The depot had got a new pid at an undock. `ResolveRewindSpawnStripScope` put the later flight's stamp in the strip set by the number alone; its save-stamp pass and the owner strip already asked for the launch.
- When: (1) an earlier launch stands in the launch save, (2) it later left its number (recovered, terminated, destroyed, docked or undocked under a new pid), (3) the same craft was launched again after that and its flight is committed, (4) a rewind to a launch between. Every plain rewind, Warp to a date and Mission Rewatch goes this way.
- What it cost: after a Mission Rewatch nothing, the save comes back whole. After a plain rewind the ship was gone for good when no later flight uses it, else until the end of that flight's replay, which puts it back.
- Fix: such a stamp strips the save's vessel only when it can be that recording's launch (`RewindSpawnScope.SaveVesselIsAnotherLaunch`: launch guid, link rows, end snapshot; unknown keeps the strip, so no second copy is left). A recording of the earlier launch itself now also keeps its spawn state.
- The owner's career lost none: 13 craft numbers in it were flown by more than one launch, and every such ship that is not in the world was recovered, terminated or docked.
- Checked the other way: the keep side already asks for the launch (`SaveHoldsVesselOf`), and so do the vessel holds and the ghost chains.
- Tests: `RewindStripOtherLaunchTests`. Lane RLH-12 green 2027-01-01_1621; WSH-12 green on the same build, 2027-01-01_1628.

## ~~ROUTE-STAGE-OF-THE-CLIMB-HOLDS-THE-LAUNCHES: a stage dropped on the climb, long before a route begins, takes every launch rule from it~~ [FOUND 2027-01-01 in the owner's log and save of a Minmus to Kerbin supply route (`logs/steam-playtest-2027-01-01_1845` on the PC); supply routes and mission loops, high; FIXED 2027-01-01, unit tests; lane FFL-207 green 2027-01-01 (`2027-01-01_2323`)]

- Should: the path turns with the moon and the ship docks with both real stations (rules file, section 6, "Home from the moon straight to a station round the planet").
- Was: the route from his Minmus depot to his lab at Kerbin left every 11.94 days as recorded. It jumped at the edge of Minmus' space and docked up to 1,495 km beside the lab. The cargo was booked all the same.
- Cause 1: `CollectLoopRiders` gave every launch rule all dropped stages of the flight. Three of them came off on the climb from Kerbin, 27 days before the route begins, and no launch draws them. To `MoonTrip` they were a flight that starts at the ground of Kerbin, so no rule for a start at a moon station fitted.
- Fix 1: a stage counts when a launch draws it, by the engine's own rule (`GhostPlaybackEngine.IsRiderOutsideShownParent`): it came off inside the shown part of the recording it is linked to. One not linked yet counts when it came off while any member is shown. It sits in `CollectLoopRiders`, so all 16 readers have it: moon turn and meeting, stations, ground between them, low orbit, landing and orbit arrival at a planet, air pass, stay cuts. A stage let go near the end that falls on past it still counts.
- The same cause, seen on the way: a loop to Duna with a stage let go after its shown end stood aside by up to a radius of a space there, because its launch fell back to whole laps (`launch-data-after-exit`). Now it flies as without that stage.
- Cause 2: without the stages the route was timed right, but its ship burns 205 m/s for home 3,800 s after the edge. Only the 3,800 s before the burn were aimed, which are too short, so it left after 210, 259, 686 and 908 days.
- Fix 2: `ReadMoonMeeting` keeps such a burn and aims the coast after it (as loops with no station do since LOOP-MOON-FLIGHT-THAT-BURNS-ON-THE-WAY-HOME) where the burn comes in the first 7.5% of the way home and the ship then has 8% of it to itself (`MoonBends.KeepsAnEarlyBurn`, from the recorded flight alone); else it aims the coast before it. The other way is tried only where the first has no launch. His flight rebuilt leaves after 33, 45, 83, 95, 133 and 145 days; 0 m off at both docks, no step at the edge, as a route and as a loop.
- A ship under way when the game is updated from 1.0.6 finishes as it left; later launches follow the new rules (`LaunchSettings.LeavesOutStagesNotDrawn`, `KeepsEarlyBurns`). Flights with no such stage and no such burn launch as before.
- Found in the review of the first version and fixed with it:
  - The burn was always kept. A stage that a launch draws and that parts between the edge and the burn, or right after it, then left nothing to aim: no method, docks 1,487 km off. Now such a flight is aimed before its burn: 0 m, first launch after 210 days.
  - The clock of a longer or shorter coast could change before the kept burn (`MoonBends.TryFindHold` counted from the moon's edge). Such a launch was listed but not drawn on its new coast, and stepped 120 or 411 km. Now the clock changes after the burn, and `MoonBend.TryAim` refuses a coast that could not be drawn.
  - Before or after the burn was chosen by how often the launches come with the stations as they go round now. A dock nudges its station, and 0.05 to 0.2 m/s changed the choice: a ship under way kept its launch and was drawn on the other path, 1,691 to 2,887 km off (a loop from a Minmus station that ends in a low Kerbin orbit, burns at 3,000 and 5,000 s). It also worked out every plan twice and more: 600 ms a build for the loop and 260 for the route on mono, up to 7 times a second while a ship docks at the depot. Now the recorded flight says it (fix 2): no step, about 130 ms and 60. Over burns from 500 to 18,900 s after the edge, with and without a stage let go after them, no case leaves more than two days more rarely than the better of the two ways (630 forged rows: the same launches as before this change). Where both ways work, a burn that is kept leaves as often, but may have its first launch later (33 days against 9). And where a ship under way is aimed from another place on all the same (an update, a changed part list), its run is handed over (`AimsAlike`, `LosesItsShip`).
  - The same kind of choice in `MeetStations` (turned with the moon up to the station at home, or to the station alone: the one that can fly more hours of a lap) does flip with nudges from 0.05 m/s on where both can fly next to none (`kerbin-tilted-station-mun-station-second-station-duna-orbit` as a route, `kerbin-mun-station-tilted-station-home`). It moves no ship: the two dock at different instants, so the run is handed over. Checked with 568 nudges on those two, and with the answer forced over on nine flights, both ways round: no step at the rebuild, at most 2.3 m to the end of the run. Left as it is; the launches after that run are others.
  - The further ships of a flight that has several under way read the stage of a left-out ship as "not linked yet" and counted it: Moho to Eeloo fell from 19 or 20 ships to 1, and ships to Jool and Eeloo turned unlike the first. A ship's row now reads the recorded link (`IsNeverDrawn`).
- Not better than before: a stage let go within some 20 minutes of the edge still leaves no method, and one let go in the hours after the burn rare launches. Flights with no station take such a stage along on the new coast (`MoonBends.Rider`); flights with stations do not yet.
- Tests: `EarlyBurnKeptTests` (nudged stations, a save and load, the hand-over, one way worked out a build), `StagesLetGoOnTheWayTests` (a stage round the burn, the clock, the further ships), `StagesNotDrawnTests` (a stage before the start and after the end on seven flights, each equal to the flight without it; `HomeFromMinmus`, the owner's flight rebuilt), `RouteTimelineLaneTests` (FFL-207), `LaunchPlannerTests.TheSettings_TellALoopFromARoute`.
- Left open: MOON-BIG-BURN-SHORTLY-BEFORE-THE-MOON, MOON-STATION-TAKEN-BEFORE-EACH-STOP.

## MOON-STATION-TAKEN-BEFORE-EACH-STOP: a flight to a moon's station is timed by the moon and its stations though each stop on its own would leave more often [FOUND 2027-01-01 by a comparison of this fix with main; mission loops and supply routes, medium; not fixed]

- Should: of several ways to time a flight the one that arrives first is flown (rules file, G4).
- Is: `MissionLoopUnitBuilder.LaunchMethods` asks moon-station before each-stop and takes the first that applies. How often each leaves is not compared.
- Seen on forged flights with a stage let go before the start or after the end: 42 rows left more rarely than on main, for example `docked-tilted-kerbin-station-mun-station-same-station-and-another` every 14.2 days, not 3.4; `kerbin-ground-minmus-station-base` 49.9, not 31.4; `minmus-station-kerbin-station-and-back`, second half, 49.9, not 9.4.
- Not new: main does the same with these flights when no stage came off. There the stage made moon-station refuse, so each-stop was taken by accident.
- What is bought with it: the corner at the moon's edge falls from 41 to 82 degrees to 2 to 45 on most of them. Both ways dock exactly.
- To decide: compare the two, and by what. The comparison must use the stations' recorded orbits, or each dock changes the answer (see the entry above).
- Seen in the same comparison, and right: a loop of a part on the Mun alone, with such a stage elsewhere in the flight, waits for whole turns of the Mun's ground now (`mun-ground-orbit` every 6.43 days, was 0.27; also `mun-orbit-landing`, `mun-ground-to-ground` and the lander of `kerbin-mun-lander-mother-ship-and-back`). That is the rule (section 1, "Waits for whole turns of the planet") and what such a loop did without the stage.

## MOON-BIG-BURN-SHORTLY-BEFORE-THE-MOON: a flight with a big burn shortly before it arrives at a moon launches rarely [FILED 2027-01-01; mission loops and supply routes, low; no flight known to need it]

- The mirror of cause 2 above: a burn over the limit (143 m/s for Minmus) within about the last tenth of the way to the moon leaves only the short coast behind it to aim.
- Not as small as the way home: `MoonBend.EarlyBurn`, `TryAim` and the drawn segments all run forward from the moon's edge, so this one has to be flown backward from it.
- Also open: with a stage let go between the moon's edge and the burn (burn at 5,000 s, stage at 2,000 s) neither way can be aimed, and a push of 0.05 m/s switches between launches timed to the stations and none. How a ship under way is drawn then is not checked.
- The same gap just under the limit, on both ways: a burn of some 100 to 143 m/s within an hour of the edge is not kept, and such a flight leaves every 25 days or more rarely where 11 to 17 would do.

## ~~DISCARD-NAMES-DELIVERIES-OF-THE-WHOLE-MISSION: the log line about route deliveries during a discarded flight lists every delivery since the mission's first launch~~ [FOUND 2027-01-01 in the log of the owner's playtest (18:19:11 and 18:42:17); log only, low; FIXED 2027-01-01, unit test]

The teardown of a resumed mission measured its window over all its recordings, also the committed ones, which stay. **Fix:** only the recordings that are discarded count (`RouteDiscardObservability.SelectDiscarded`), as the two other discards already did. Left: a visit that writes on into a committed recording, with no switch segment of its own, now reports nothing.

## ~~DISCARD-DELETES-OLDER-BUNDLED-EVENTS: discarding a visit in which nothing happened also deletes older career events of that mission~~ [FOUND 2027-01-01 in the log of the owner's playtest (18:19:11); career record, medium, nothing lost in the game; FIXED 2027-01-01, unit tests, not flown]

- Should: a discard removes what the discarded flight captured and nothing older (recorder design: committed value only grows).
- Was: V looked at his station for 36 s. The discard of that visit deleted two events of an earlier flight (Kerbin/StationConstruction and Kerbin/Docking, manned) and the milestone bundle that held them.
- Cause, two halves. (1) A save bundles a flight's events before the flight is cut into pieces, and the cut moved only the events in the live list, so bundled ones kept the id of a piece that ends before them. (2) The discard purged every event of a resumed mission past its recording's end, with no question whether the discarded flight had captured it.
- What it cost: nothing the player sees. Each of the 65 such events left in his save still has its ledger row, and the ledger carries the funds, science and milestones. The bundles are read by the Timeline for events with no ledger row, and by the contract adoption of a career that was played without Parsek for a while; a deleted accept would also have taken its contract snapshot.
- Fix: the restore attempt remembers, when it starts, the events the stores already hold past their recording's end (`CommittedTreeRestoreAttempt.IsStoredBeforeAttempt`). Those are history: a discard keeps them, a save during the visit writes them, they are not filed a second time, and no award of the visit is folded into one. So old saves are safe as they are; nothing in them is rewritten. The purge still takes what the attempt captured, also from a bundle made meanwhile.
- Fix, new cuts and joins: the bundled events move with the live ones (`MilestoneStore.RetagBundledEvents`).
- Every way to drop such a visit uses the one purge. A Re-Fly on the original recording does not: its own discard removes by the ids of the attempt.
- Left: a save written by an older build DURING such a visit holds its held-back events as the visit's; a discard after loading it still removes them. A save made by an older build during such a visit, with an older event both bundled and held back, keeps only the bundled copy on load.
- Tests: `RestoreAttemptKeepsStoredEventsTests`, `SwitchSegmentDiscardScopeTests` (the scoped discard itself), `OptimizerSplitCommitAttributionTests`. The lanes that fly a scoped discard (S0.13, S0.16, S0.17) and its sibling on a resumed mission (RC-7) hold no event of an older, cut flight, so none of them shows this.

## ~~ROUTE-HOLD-SAYS-THE-EXPECTED-ORBIT: a route that waits for a moved station does not say which orbit to put it back on~~ [ASKED 2027-01-01 by the owner, after a docking raised his station by 3 km; supply routes, text only; DONE 2027-01-01, unit tests; the message read in game in LSD-5 `2027-01-01_1645` (green) and LSD-6 `2027-01-01_1658` (its one red line was a fault of the spec, corrected)]

Before: the Status cell said "station moved off its orbit", the hover, the details and the message how far off it was, and apoapsis and periapsis were named
only for a station round the same body. No inclination anywhere, and nothing about the orbit the station is on now.

Done: `StationOrbitShape` reads the recorded orbit from the meeting point (the orbit on which the recordings leave the station, else the one at the dock) and the live
one from the station's elements, both in stock's numbers. The Status hover and the route's details show both, the paused message the expected one, and the
log line `Station route reading changed:` has `expectedOrbit='...' orbitNow='...'`. LAN and argument of periapsis are named where a wrong one could
take the station farther off, or to another speed, than a push of 5 m/s can. The hover and the details read the orbit now at each refresh. No rule reads any of it. Tests: `StationOrbitShapeTests`, and
`PushedStationTests.APushFartherThanTheShipReaches_HoldsARoute` on computed flights (the named orbit is the one before the push).
Not done: a base on the ground says how far away it is, not the coordinates of its place.

## ~~MAP-BRIDGE-OVER-A-LONG-COAST: the map draws a second, straight line beside the orbit of a replayed ship where a coast of days ends in a burn~~ [FOUND 2027-01-01 by the owner, watching a supply route from Minmus to Kerbin (`logs/steam-playtest-2027-01-01_1845` on the PC); map, medium; FIXED 2027-01-01, unit tests; not flown]

- Should: one line per stretch. The short curve that closes the gap between an orbit and a burn lies on the orbit (`design-map-lines-by-section.md` 3.6).
- Was: a straight line of 2,278 km from the burn back into the coast, up to 40 km beside the orbit, on the whole way in to Kerbin. Log: `Seam bridge drawn: ... join=1 gapKm=8.2 joinLenKm=30.8`, so 31 km were wanted.
- Cause: the curve can only join the orbit at one of its samples, and the samples follow the length of the coast. This one lasted 185,170 s, so they stood 1,029 s apart, and the first one was 2,278 km away. The longer the coast, the farther, at its start and at its end: computed over the committed flights, a coast of 1.3 hours round the Mun joins at 3 times the wanted length, one of 2 days round Kerbin at 120 times.
- Fix: when no sample is near the wanted length, the orbit is sampled again close to the seam (`ResolveBridgeSpanHalvings`), and if that fails no curve is drawn. An orbit line Parsek draws itself now ends at the join also between two of its samples (`TrimArcToJoinPoint`). Short coasts keep their samples.
- Tests: `SeamBridgeCurveTests` (`LongCoast_*` with the numbers of the flight, both ends; short coasts; a conic of 660 laps; the trim; a source gate on the order of the draw).
- The samples of an orbit are kept between frames, and what they were kept under left out the argument of periapsis, the inclination, the mean anomaly with its epoch and the body. The turn of a loop's launch on an orbit over the equator is all in the argument of periapsis, so a later launch could get the curve of an earlier one. All of them are in the key now (`BridgeConicKey`), rounded, so one launch keeps its samples from frame to frame; 64 sets are kept instead of 32. Test `BridgeConicKey_TellsTwoLaunchesOfALoopApart_OnAnOrbitOverTheEquator`.
- Left as it is: the gap itself. The last recorded point before the burn has the same instant as the end of the orbit and is given to the orbit (`IsInsideAnyOrbitalInterval` takes both ends), so the burn's line starts one sample later, here 2.8 s and 8.2 km. Giving it back to the burn changes more than the line: the same test splits a flight into what the map draws as an orbit and as a path (`ChainAssembler`), and who draws the icon at that instant. The curve closes the gap.
- Lane: `V49M-minmus-duna-player-loop`, extended for it, green `2027-01-01_2339`: one line at Kerbin in its picture, join at 18.6 km for 18.2 wanted. It has nearly the same coast (Minmus to a burn low over Kerbin, 183,781 s; a gap of 4.5 km, samples 1,829 km apart at the burn, halved 11 times). New stop at 195,892 s after the launch, 300 s before that burn: a picture and a `DumpMapGeometry` from over Kerbin, a required `Seam bridge drawn: ... side=start ... body=Kerbin ... halvings=[1-9]` and a forbidden `no join near the wanted length`. Worked out headless on both launches (`V49MsStopBeforeTheKerbinBurn_BridgesACoastOfDays`).

## MAP-ROUTE-LINE-STOPS-BEFORE-THE-DOCK: the map line ahead of a supply ship ends before its dock and comes in pieces [FOUND 2027-01-01 in the log of the same watch (`logs/steam-playtest-2027-01-01_1845` on the PC), proven by log, save and code; map, medium; needs a ruling, not fixed]

- Player sees: on the last orbit the line ahead ends about 107 s and 232 km before the station, and each time the ship enters its next leg a small new piece appears. The run to the dock is never shown ahead.
- Cause: a looped ship's line is made from the recordings with the same `ChainId` (`CollectChainRunMembers`). The recording that docks came from a switch in the map, so it hangs on a branch point and has no `ChainId`. Log: `drawStop=291911026.9 members=2 reason=EndOfData groupSrc=fallback:loop-unit`, the dock is at 291911133.72.
- By design so far: `design-map-lines-by-section.md` 2.6 carries the line over branch points for ships that are not looped (MAP-LINE-ENDS-AT-EVA), and says loops and routes are not extended; 1.2 and the table in 5 have them keep their own window, as ruled.
- Needs first: the owner's word that the line of a loop or a route may run on to the dock.
- Then: (1) the run's members from the loop unit's own recordings in flight order, with the ones a re-aimed landing draws on its own clock still left out (`IsDescentTriggerMember`), and only the ship's own line, not its boosters; (2) the predicted end of a recording counted as flown time, because here 36 s lie between two recordings (291911026.92 to 291911062.96) and the walk of 2.6 stops at a hole over 1 s; (3) every later piece turned for the same launch as the one it is on, or its line stands beside the station; (4) the draw stop, the bridges and the arc trims read over the longer run, with a cell for each kind of looped flight.

## ~~FAR-WATCH-DRONE-OFF-AT-WARP: the far watch's camera craft is off by physics ticks of the planet's turn at time warp, and at the next launch goes to another ship's place~~ [FOUND 2027-01-01 in the log of a watched supply run from a station at Minmus to one at Kerbin; watch, loops and supply routes, medium; FIXED 2027-01-01, unit tests; no lane flown]

- Seen 1: a tick moves the drone to where the ship is at the tick's own time, but the ship's place on a loop was read with the stamps the last frame gave its ghost. Where the samples are fixed to a planet that place is turned back by the stamped time less the replay's, so it came out short by the planet's turn since that frame: 435 to 438 m for one tick at 100x in a low orbit of Kerbin, 1,373 m for three ticks, 1,791 km for one tick at 10,000x 30,700 km up. Each frame put it back.
- Fix 1: the follow brings the stamps to its own tick first (`GhostPlaybackLogic.StampForTick`, from `ParsekFlight.StampTickForFarWatch`): the live time, and in a wait the shift that grows with it. It leaves the shift alone where the clock does not give the drawn one: a flight between planets, whose shift is read at the recorded time itself, and the ship on its approach to a station. A dropped stage takes its parent's.
- Mirror cases, measured over every row of the loop and route matrix at 2 s and 200 s a tick (`FarWatchTickTests` keeps the rows with the largest turn, and a dropped stage at Moho): the read is within 1 m of the next frame on Kerbin, Duna, Eve, Jool, Mun, Vall and Tylo, and in both waits of a route (the one in orbit was 440 m off too). Nothing changes where nothing turns: ground stretches, and every Minmus flight of the matrix.
- Seen 2: in the ticks between a launch and the frame that takes the watch off the ship whose run ended with it, the clock is at the next ship's start already. Read there the ended recording gave its own first point: the drone was sent 11.7 km off, 3.5 km on another run.
- Fix 2: a follow whose clock went back while a newer launch is up holds the drone as past the recording's end (`FarWatchGapDecisions.IsClockOnTheNextLaunch`, line `the loop launched again before the watch left the ended ship`). Neither sign is enough alone: a clock goes back inside one launch that flies its last orbit once more, and an older ship of overlapping launches flies on beside newer ones.
- Lanes: FW-45 (waits, docks; `2027-01-01_2345`) and FW-14 (a loop's wrap; `2027-01-01_2354`), both green. Both forbid a jump of the followed ship (`kind=SameBody`, which carries `targetJumpM`) and ask for `followJumps=0` at the end of the watch. That line is written from 1 km and 50 m/s^2 times the tick squared on, 1.2 km at 100x, so a planet's turn of one tick at 100x (435 m) stays under it; `maxDevM` of the drone's tick line shows it, and a tighter bound there needs a reading flight. No lane has a far watch at 10,000x over a stretch fixed to a turning planet.

## ~~WATCH-CUT-AT-A-HELD-LAUNCH: the watch of a supply run ends in the frame of its dock, with no hold and no countdown, when the next launch is held~~ [FOUND 2027-01-01 in the log of a watched supply run from a station at Minmus to one at Kerbin; watch, supply routes, medium; FIXED 2027-01-01, unit tests; lane RVR-38 green `2027-01-01_2335`]

- Seen: the route launched back to back, so launch 58 was due at the instant run 57 ended. It was held (the station was full), the scene draws no ship of a mission whose launch is held, so the mission's loop was gone in the frame after the dock and the watch ended at once: `left the loop unit (its mission flies no copy now)`. No 3 s at the end, no countdown, and the warp stayed where it was.
- Should: what every end of a run has (`design-far-watch.md` 13, items 16 and 31). The ruling "if we're watching it and it disappears, we just reset the camera to the original anchor" is for a route that is paused, stopped or deleted (`route-and-loop-rules.md`).
- Fix: while the watch is on the run that ended, the flight scene keeps its loop, standing in the wait after that run (`WatchedRunEnd`, `EndedRunLaunches`; lines `ended run kept for the watch` and `ended run let go`). The end hold, the hold beside the station, the countdown and the far watch's hand-back then run as at any end. A launch that leaves meanwhile takes the camera, as before. Only the watched mission is kept, only in flight, and no ship of the held launch is drawn. The same holds when a launch is held during the hold of a run that ended a few seconds before it.
- Unchanged: a route that is paused, stopped or deleted ends the watch at once, and so does one whose launch is held while the watched ship is still under way.
- Left: a mission with overlapping copies, and a flight whose next ship leaves before the last one is home, still end at once when they are held: there is no moment at which the run alone stands.
- Tests: `WatchedRunEndTests`. Lane RVR-38 (green; `WatchedRunFillsItsStationLaneTests` runs its steps without the game): a back-to-back route whose station is full as the watched run docks. The log must show `waitingForLaunch=1`, `ended run kept for the watch`, `watch end countdown: start reason=loop-ended` and `ended run let go ... because the watch left it`, and no `left the loop unit`.

## ~~SEAT-LEFT-UNRECORDED-KERBAL-TWICE: a kerbal who leaves an outside seat of a ship nothing records yet is replayed twice, and gets a rewind point~~ [FOUND 2027-01-01 by lane SEAT-4, run `2027-01-01_0910` on main 15389d6e88 (in the run archive on the PC); recorder, high; FIXED 2027-01-01, unit tests; flown green in SEAT-5 `2027-01-01_1003`, DKN-15 `2027-01-01_1008`, SEAT-4 `2027-01-01_1012` and SEAT-1 `2027-01-01_1016`]

- Should: a kerbal leaving a seat is one EVA, never an undock, and an EVA never gets a rewind point (recorder design 5.4; owner rulings 2026-10-24 and 2026-09-27).
- Was: after a switch to a ship the flight follows, nothing records it live until its first change. A kerbal who left its seat then got two recordings from the same instant. The replay drew him twice to the end (109 frames) and not at all for 4 frames, and the mission got a rewind point for him.
- Cause: two roads both took the event. Stock takes him out with `Part.Undock`, so the background recorder's split check found a new vessel off a background ship and wrote an Undock branch with a rewind point. `HandleKerbalLeftVehicleUndock`, with nothing recording, then started the EVA route, which branched him off the ship's new leg. The ship's recording ended on the Undock, so the seat-to-EVA handoff of the replay did not hold his part (`reason=not-eva-split`): the missing frames.
- Older than the recorder fixes of 1.0.7: both roads were there before PR 4209, and PR 4233 added only the case of a second kerbal while another vessel is recorded. SEAT-4 met it by chance: the first-change watch of a kerbal who boards within its 5 s wait never starts a recording.
- Fix, the flown ship: his EVA branches off the ship's background leg at once and the split check leaves him out (`TryBranchKerbalOffBackgroundSeat`, the road of the second kerbal on one key). The late start also steps back when the flight already records him.
- Fix, a ship nobody flies: a kerbal a bump throws out of his seat, or a claw lets go of, is still recorded by the background recorder, now as an EVA with his name and no rewind point (`BranchKerbalsWhoLeft`).
- Fix, something else leaves the ship in the same frame: a kerbal no longer shares the ship's split check. The check his own joint break scheduled is dropped, so the other piece gets one of its own with the right cause, and his EVA branches off the leg the ship has after it. The first-change watch waits until both are written (`HasPendingDepartures`).
- A flight recorded before the fix keeps its two recordings: committed recordings do not change.
- Tests: `SeatDismountEvaTests`, `BackgroundSplitTests`; lane SEAT-5 (the watch off, so nothing records when he leaves, every time, and he stands on the ground before he boards); DKN-15 cells `unrecorded-seat`, `thrown-off-seat`, both again with a probe that undocks in the same frame, and `two-thrown-off-front`. `SeparationPieceRecordedOnceTests` has the shared check.
- Left, older: a kerbal whose ship is destroyed in the very frame he is thrown out gets no recording (logged as a warning).

## ~~COMMNET-ANTENNAS-EXTENSION: support the mod CommNet Antennas Extension~~ [ASKED 2027-01-01 by the owner (answered "yes" to a short test and the list in the README); mods, ghosts and CommNet, small; BUILT 2027-01-01, flown green in PP-187 `2027-01-01_2218`]

- Read in full at 2.1.9, with RemoteTech Redev Antennas 0.1.1, which it needs. Configs and models only: six antennas on stock's modules, or on Near Future Exploration's transmitter when that mod is installed.
- Range and motion need no code of ours. What each module does and the small gaps are in `mod-compatibility-notes.md`, "CommNet Antennas Extension".
- First flight of PP-187 (`2027-01-01_2131`, commit 99fea15f): every range right, folded and out, with Near Future Exploration installed; one dish wrong, by a rule of this branch. A review had read from stock's code that `RTGigaDish1`, whose model is built open, stands open until its first use, and the replay was made to. The real one stands folded, as the replay did before, so the rule is taken back (the notes say what was read and what was seen).
- Built: two pins on the install `modded-parts` (`gamedataRootIsFolder` is new in `provlib`: a repository that is itself the mod's folder), the in-game cell `ModAntennas`, lane PP-187, green on its second flight (`2027-01-01_2218`).
- Not in this: CommNet Antennas Consumptor, a plugin by the same author. What it would need is in the same note.

## ~~AWARD-RIGHT-AFTER-AN-EVA-FILED-UNDER-NO-FLIGHT: a flag planted within 5 seconds of stepping out pays its world first under no recording~~ [FOUND 2027-01-01 by lane WF-1, run `2027-01-01_0646` on main 15389d6e88; ledger, medium; FIXED 2027-01-01, unit tests; lane WF-1 flew green 2027-01-01]

- Should: what a flight earns is that flight's (game actions design 3.14, flight recorder design 5.4 row 3: the flight records the ship in the background while it waits, so waiting loses nothing).
- Was: the reward of Kerbin/FlagPlant (UT 61.3) was paid once, which is right, but its ledger row named no recording. Such a row stays when a Re-Fly merge replaces the flight that earned it.
- Cause: after an EVA the kerbal waits for a first change, and on the ground the comparison starts after 5 s. In that time the flight has no active recording and no recorder, so the event had no tag and went straight into the ledger. A kerbal standing on the pad waits like this since PR 4122; before it his first step started the recorder at once.
- Wider than the report: the same held for science and contracts, and for the whole wait of any ship of the flight switched to without a click, in space too, not only for 5 s.
- Fix: with no live tag, an event in flight takes the recording of the ship or kerbal the player flies, when the flight tracks it in the background (`ParsekFlight.GetWaitingFlownRecordingIdForTagging`, asked by `GameStateRecorder.ResolveCurrentRecordingTag`). A Re-Fly attempt still comes first. The clock-cause scopes now open during the wait too, or another ship's milestone would have been lent to the kerbal. What counts as a first change is unchanged.
- Discard: unchanged. Stock has paid the reward, so a discarded flight's row stays under no flight by design.
- A row already saved without a recording stays as it is.
- Tests: `WaitingShipAwardTagTests` (red without the tag, and the mirror cases red without the scope change); lane WF-1 `2027-01-01_0740` PASS with the flag inside the wait, and EVA-31 `2027-01-01_0744` PASS (the wait for a first change is as before).

## ~~REFLY-STARTED-WHILE-A-CRASHED-FLIGHT-WAITS: a Re-Fly started in flight right after a crash goes on in the wrong mission's tree~~ [FOUND 2027-01-01 while fixing REFLY-DISCARD-AFTER-A-CRASH-KEEPS-THE-DEBRIS, reproduced in a unit test; Re-Fly, medium; FIXED 2027-01-01, PR 4275; unit tests, lane RDC-2 green]

- Should: a Re-Fly started while a crashed flight is still undecided saves that flight first, as a Switch To and a Jump do (recorder design 5.4 game rule 11), and then flies in its own mission.
- Was: fly a ship and crash it, so its finished flight waits in the pending slot. Stay in flight and start a Re-Fly of another mission from the Parsek window. Nothing saved the waiting flight. The rewind point's load then kept the waiting finished tree (`TryRestoreActiveTreeNode`, #290d) and skipped the tree of the rewind point, and the Re-Fly exception for finished trees (`ShouldAcceptFinalizedPendingTreeForReFlyRetry`) gave the Re-Fly the waiting one. When the waiting flight belonged to the re-flown mission itself, a Discard dropped its new part with the session.
- Fix: `RewindInvoker.SettleWaitingFlight`, run by `StartInvoke` after its gate and before the game before the Re-Fly is written: the save a Switch To makes (`TrySaveWaitingFlight`), and what that declines (auto-merge off, a live merge journal) the slot's own backstop commits or parks (`KeepFlightWaitingInSlot`). The gate is asked again afterwards, because the saved flight can close the separation. A Retry runs it too, for another ship's flight that ended during the cancelled attempt.
- Tests: `ReFlyStartWaitingFlightTests` (both cases of the first one red before the fix, the crashed mission in the slot); lane RDC-2.
- A flight that is still being flown when a Re-Fly starts is saved first too, or the Re-Fly is refused: LIVE-FLIGHT-AT-A-REWIND.

## ~~ROUTE-OFFER-GONE-AFTER-ANOTHER-PIECE: a flight's route offer vanishes when another piece of it is flown or re-flown afterwards~~ [FOUND 2026-12-31 by the same review (finding E2); routes, medium; FIXED 2026-12-31, unit tests]

- Should: a flight is offered as soon as it is saved, also while a piece of it can still be re-flown (logistics design 5.3).
- Today: dock, deliver, undock, then re-fly the booster or deorbit a stage left behind, and the flight reads "Did not end with an undocking". The Trim window of a route already made from it is refused too.
- Cause: the route is read back to the launch from the piece flown last (`RecordingTree.ActiveRecordingId`). A Re-Fly merge and a later Fly both move that pointer to the other piece, whose line has no dock.
- Fix: when that line has no undocked dock, the line of the latest undock is read (`RouteAnalysisEngine.SourcePath.cs`), one place for the analysis, the visits, the build and the trim offer. A line through a recording that a Re-Fly replaced or a rewind retired is never read, so a delivery that was re-flown and crashed is not offered. A last piece with its own dock gives the same result as before.
- With no active piece (the player switched ships before the commit) every recording was read, and the docks of two ships of one flight made one run. Now one ship's line is read.
- A flight that has a route is not offered again when another piece's line, or the saved row instead of the appended piece, is read now (`RouteCandidateFinder.TreeBacksRoute`, also for each mission of a joined flight), and the Trim window of that route keeps the line it was made from (`RouteAnalysisEngine.AlongLineOf`). Before, a booster that docked later took the Trim window over.
- Tests: `RouteSourcePathTests`, `RouteOnePerFlightTests`.

## ~~END-FACTS-NOT-SAVED: where a flight landed (biome) and what it used (fuel, cargo, crew) are not saved for a flight that ends normally~~ [FOUND 2026-12-31 by the code review after the Minmus supply route report (finding A-2, checked twice); recorder, low, display only, nearly every flight; FIXED 2027-01-01, unit tests; lane CX-6 flew green `2027-01-01_2150`]

- Should: the Timeline says "Landed at Midlands on Mun", the End column and the Structure list name the biome, and the Status hover says what was used and carried.
- Was: they named the body only, and the hover had no such part. Of 69 landed recordings in the committed saves none has an end biome.
- Cause: leaving the ship stops the recorder with no capture (`ForceStop`), and `EndBiome`, the start and end resources and inventory and `EndCrew` were copied from a capture only. After a quickload the start amounts were those of the reload.
- Fix: the start amounts go onto the tree recording at its birth (`AdoptStartAmountsAtBirth`, the run manifest's own birth test). The finalization takes the end facts once every ending is final (`EndFacts.TakeForFinalizedTree`): the biome at the recorded landing place, never a Relative-frame point, and the amounts from the end snapshot, only when this finalization took it. The hover of a flight cut into pieces compares the last piece with the first (`EndFacts.StartOf`). An ending taken back (the ship flies on, a predicted landing turned into a loss) takes its facts with it.
- Flights already saved stay as they are: a committed recording is not changed.
- Tests: `EndFactsTests`, `FlightCutShort_TakesTheCargoAndCrewOfTheSavedShip`.
- Left: a flight that ends destroyed says nothing of what it used. A ship whose last kerbal left has no crew list at its end, so the hover does not name the crew it lost.

## ~~SPLIT-RIGHT-AFTER-A-BRACKET-SWITCH-STARTS-A-MISSION: undocking or decoupling within a second after `[` or `]` onto a ship of a saved mission starts a second mission for it~~ [FOUND 2026-12-31 by the same review (finding F3, checked twice); recorder, low, rare; FIXED 2027-01-01 with PR 4264, unit tests; lane SWK-3 green 2027-01-01_2144]

- Should: the ship goes on in its own mission (design 5.4, row 1).
- Today: with nothing being recorded, the separation was a first change and started a new tree; the ship's own mission was never looked for again.
- Cause: the restore ran once a second and a switch did not reset its timer (`nextCommittedSpawnedRestoreRetryAt`); the watcher's `StartFreshRecording` asks for a saved owner only while a tree is live.
- Fix: `OnVesselSwitchComplete` makes the restore due on the next frame (`ParsekFlightSwitchContinuation.NoteVesselChange`, PR 4264, which met the same gap from the supply routes), on a real change of ship only: the missed-switch recovery repeats that call every frame with the same ship. A restore inside `StartFreshRecording` would come after the split, when the ids may have changed.
- It also closes the same gap for anything else done in that second, such as an experiment.
- Tests: `CommittedSpawnedRestoreSuppressionTests`.

## ~~CUT-SHORT-FLIGHT-RUN-MANIFEST-HAS-NO-END: a flight ended by a crash or a killed game keeps a run manifest with no end amounts~~ [FOUND 2026-12-31 by the same review (what is left of finding B1); recorder, low, no lost route shown; FIXED 2027-01-01, unit tests; lane QL-23 flew green `2027-01-01_2224`]

- Should: the same ending as leaving for the Space Center at that moment (`docs/dev/design-load-restores-the-save.md`), which fills the end half.
- Was: `TakeEndingFromSavedShip` gave the recording its ship and situation, not the end half of `RouteRunManifest`.
- It cost no route that could be shown: a flight that landed and took off has no whole manifest either, and the mining start needs none.
- Fix: the end half comes from the saved ship, over the manifest's own parts, when it has a start half and is not voided (`RouteProofCapture.CompleteRunCargoManifestFromSavedShip`). A flight set aside and brought back gets it the same way. A wreck that lost every recorded controller gets none.
- Test: `FlightCutShort_TakesTheCargoAndCrewOfTheSavedShip`.

## ~~EXPERIMENT-OF-A-DROPPED-VISIT-LOST-AT-A-REWIND: science data taken, sent or processed during a visit that is otherwise idle is undone by the next rewind~~ [FOUND 2026-12-31 by the same review (finding F4); recorder, low; FIXED 2027-01-01, unit tests; lane LAB-16 green 2027-01-01_2137]

- Should: a visit in which science data came aboard or left is not idle (design 5.4, "No-op auto-discard").
- What was found: the case first filed here, a stock experiment run and kept, was kept already (`PartEventType.ScienceExperimentRun`, since 1.0.4). Lost were the visits with no run: a result taken, stored, sent, thrown away or put into a lab, and a run that a mod (For Science!) puts straight into a container. The visit was dropped, and a later rewind put the ship back from the older snapshot: a taken or sent result was aboard again.
- Cause: `SwitchSegmentNoOpClassifier` did not read `Recording.ScienceDataMoves`, where those are recorded.
- Fix: both checks of the classifier count such a move (`ScienceDataMoved`). The tail check counts only moves later than the resume, because a shortened ending puts its later moves exactly on the end the flight is resumed from. The tracker checks once more right before a visit is judged (`ScienceHoldingsTracker.CheckBeforeTheVisitIsJudged`), since a kerbal's Take Data fires no event and the last second could be missing.
- Left: an experiment that can be run again is emptied by stock a moment after its data went (`resetExperiment`), and the tracker writes the move only then. Leaving inside that moment still drops the visit. A ship no saved flight owns: EXPERIMENT-IS-NO-FIRST-CHANGE.
- Tests: `ScienceVisitKeptTests`.

## EXPERIMENT-IS-NO-FIRST-CHANGE: running or moving an experiment on a ship no saved flight owns does not start its recording [FOUND 2027-01-01 while fixing the entry above; recorder, low, by reading, not reproduced; not fixed]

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
- How often: one of nine first loads of this save (six by RSC-19, three by HCL-1), and one of about 130 runs on that copy. None of 30 later loads in a running game. Never seen on a stock copy in flight (the ten boot hangs of `stock-minimal` stand in KSP's own loading, before any save).
- Built 2027-01-01: `run.py` takes the stacks of every thread, with the mods' functions named, before it ends a game that has gone silent (`harness/README.md`, "A game that stands still"; tried on a running game 2027-01-02). A second taker on the PC runs beside every lane on the modded copy.
- Flown 2027-01-02: HCL-1 three times (`_0158`, `_0212`, `_0415`), 33 loads (18 into flight, 15 at the Space Center), no freeze, so no stacks. That does not show it is gone: only three of them were first loads.
- Next: HCL-2, the same career as the first load of a fresh game, six starts a flight. At one in nine, four flights (24 starts) would show it with about 94%. After that this stays open until there are stacks.

---

## ~~TWO-TEST-GAMES-WRITE-ONE-STOCK-FILE: a test game stands still while it starts when another one starts at the same moment~~ [FOUND 2027-01-01 by lane QL-23, run `2027-01-01_2154`; test tooling only; FIXED 2027-01-01, unit tests]

- Should: test games on several KSP copies start side by side without touching each other.
- Seen: QL-23 on `stock-minimal` stood still in KSP's loading screen and ended INVALID(boot-hang). Its Player.log has the reason, KSP.log does not (stock writes that one in batches): `IOException: Sharing violation on path ...\GameData\Squad\KSPedia\squadcorefx.ksp`, thrown by the loader of KSPCommunityFixes (`FastLoader.LoadAssetDefinitionsAsync`), and with it the loading ends for good.
- Why: every KSP start writes `squadcorefx.ksp` anew and opens it for itself alone. The `Squad` folder of every copy is a junction to the same folder of the dev install, so all copies write one and the same file. `stock-minimal-2` (lane LAB-15) came to that step 25 ms before it, at 23:55:12.77 and 23:55:12.80. The 15 s between two starts (`slots.DEFAULT_LAUNCH_SPACING_SECONDS`) do not help, because a start beside others takes 24 to 35 s to get there.
- Not the cause of FREEZE-ON-LOAD-ONCE: that game ran alone and was past its loading.
- Not checked: the older boot hangs, whose Player.log was not kept.
- **Fix:** a start now waits, beyond the 15 s, until every game started shortly before it has logged the step (`AssetLoader: Loading bundle definitions`, in KSP.log or Player.log). The step lasts 0.2 to 1.2 s and a new game needs at least 7 s to get there (417 runs), so the two cannot meet. Normally a boot is there within 15 s and nothing is added. No wait when the two copies share no stock folder or that game is gone, and never past 90 s after its start (`run._wait_for_previous_boot_file_step`, `slots.BOOT_FILE_STEP_MARKERS`). Left: a worktree without this change neither waits nor tells others about its start, so it has to merge main first.

---

## ~~WARP-STARTS-A-RECORDING-WITH-RCS-ON: after Real Spawn Control's Warp a recording of your own ship starts by itself when RCS and SAS are on~~ [FOUND 2026-12-31 by lane SPW-11, run `2026-12-31_1505`; recording start, medium; FIXED 2026-12-31, lane SPW-11]

- Seen: nothing was being recorded and nobody touched the controls. 0.35 s after the jump the ship was back in physics and swayed by about 1.3 degrees. SAS stopped that with RCS in about 2 s, and the watch that starts a recording at the player's first change took the firing for the player ("trigger=SustainedRcsActivity"). In the game since the watch is armed on a load (PR 3513). JUMP-STARTS-A-RECORDING covered attitude, orbit and place after a jump, not the thrusters.
- Rule (owner, 2026-11-01): only real player movement counts as a change.
- Fix: after a time jump, while SAS alone steadies the ship, the RCS firing, the propellant it burns and the orbit it moves are no change (`ParsekFlightPostSwitchAutoRecord.StepJumpSteadying`). It lasts 5 s, longer while the thrusters still fire. It ends at the player's first steering: a turn or a push by key, stick, trim, a changed SAS mode or an autopilot mod, or an open throttle. What fires from then on starts the recording as before. A ship the recorded flight already follows, a kerbal and a ship on the ground are left as they were.
- 2027-01-01, by reading: a load and the end of a time warp set the ship down in physics the same way, so both open the same window now (`ArmSteadying`). After a warp everything is compared once first, so what the player burned or turned under physics warp still starts a recording (his first steering under warp is where the turn is measured from, `NoteWarpFrame`), and a player who steers in that moment gets no window. Lane SPW-11 reads both, green `2027-01-01_0451`.
- Left as it is: propellant that SAS burns with RCS while physics warp runs still counts at the end of the warp. The watch does not look during a warp, so it cannot tell it from the player's.

## ~~STOCKALIKE-MINING-EXTENSION: support for the parts pack Stockalike Mining Extension~~ [ASKED 2027-01-01 by the owner ("short test and add to list of supported"); mod support, low; built 2027-01-01, lanes MINE-24 and PP-188 green, one fault found and fixed; DONE 2027-01-01]

- What it is: version 2.0.0.2, 39 parts on stock modules (drills, pumps, refineries, legs, wheels, claws, small engines), no plugin. Parsek reads stock's drill, animation, wheel and engine modules on any part, so only one small fix was needed (below); what each part uses is in `docs/dev/mod-compatibility-notes.md`.
- Test install: `modded-wheels`, which gets the mod pinned beside the other wheel packs.
- PP-188: every part as built, folded out, in motion and at work beside its ghost, then the in-game batch `MiningParts`: each of the seven surface drills folds out, stands still, turns while it mines and stops (the sweeps do not photograph the turning).
  - Flown 2027-01-01 (`2027-01-01_2114`, commit d84dbec049): the batch and every gate passed, all 28 parts of the cell right. Parts as built 39 of 39 pass; folded out 24 pass, 8 warn, 1 fail; in motion 26 pass; engines and thrusters 5 pass.
  - The fail, FIXED 2027-01-01, unit tests and a second flight: the 2.5 m drill (`SMX.2mStackDrill`) opened one of its three flaps on a replay. Its model holds each flap under a piece called `HousingBase`, and the walk along a clip's path took the first child of a name and gave up there. Now it tries every child of that name (`GhostVisualBuilder.FindByPath`). A path that was found before still leads to the same piece, so another part changes only where its log said `unresolved path`. The `MiningParts` cell now checks the three flaps too.
  - The 8 warns are wheels and legs folded out, at most 1.2% of the picture: in space the real wheel hangs a little lower in its suspension and the foot of a leg tilts. Not modelled, as with stock's gear (owner ruling 2026-11-22); nothing to do.
  - Flown again with the fix 2027-01-01 (`2027-01-01_2146`, commit d14ebe04ad): PASS, and the 2.5 m drill matches folded out and in motion. Pass / warn / fail: 38/0/1, 25/8/0, 23/1/2, 5/0/0. Four other cases read differently than in the first flight. The replay of the two measured below is the same in both flights to the last digit; the differences are the real part's or the measure's:
    - The two air condensers in motion (fail, curve 0.356 against 0.006): the clip jumps from half to full in its last frame. At that sample the real part reads 0.942 of the way, before it 0.952, and the measure leaves out what is above 0.95. No fault.
    - `SMX.RadialPillarLeg` in motion (warn): the real leg's strut is its suspension, 2.2 m long, and this time it sprang back into the housing once the leg was out. Suspension is not modelled.
    - `SMX.Radialklaw` as built (fail, colour only, 1925 px): folded, its pistons point along the part's own up, so stock's look-at leaves their roll to chance. This time a flat piece of the real one stuck out through the housing. The replay's roll is as much chance.
- MINE-24: MINE-5b's flight with four of the mod's small drills: mine, dock with a depot, move the ore, undock, commit, create a route that starts at the mining site, send it once. Green on its first flight, `2027-01-01_2045`: 3.064 Ore mined by four drills in 29 minutes, as with the stock ones, and the route delivered all of it.
- Limit of the test: the other six drills are not flown in a route, and no whole mission with the pack is recorded.

## KSPWHEEL-PACKS: the part packs whose wheels run on KSPWheel, beside Kerbal Foundries [ASKED by the owner 2026-12-30, go 2026-12-31; recording and ghosts, low; DONE for the player 2026-12-31 (PRs 4200 and 4220), unit tests, lanes PP-181 to PP-184 and PP-59 green; only the small points under "Open" are left]

- KSPWheel's last release is of 2019, but it runs on KSP 1.12 and living packs need it. Parsek has replayed its wheels since 1.0.6 for a part of any mod (USI-FOUNDRIES-PARTS), but only Kerbal Foundries was flown.
- Five more packs, read 2026-12-31 from their part configs and sources: REKT 0.4.9.1, Recycled Parts 0.2.5.2, Retro Future 0.3.1, PLANA 1.2.5, Critter Crawler and Retracting Vectoring Engines 1.3.6.2. Of KSPWheel they use what is replayed already, but for one module.
- That module is `KSPWheelAnimation`: a clip the wheels play while the part stands on them. Critter Crawler's six legs walk with it. Before, they slid over the ground without moving.
- Fix: `KspWheelSpec.driveClips` reads it, `KspWheelDriveClip` plays it from the recorded path, with the library's own speed rule (the mean speed of all wheels over the base's top speed). Nothing is recorded for it. Folded, folding or broken, the legs stand at the clip's start.
- Install `modded-wheels`: the five packs and their plugins on modded-restock. Lanes PP-181 (stowed), PP-182 (deployed, then the `UsiParts` cells), PP-183 (motion), PP-184 (effects).
- Flown 2026-12-31 on one copy (run ids in `docs/dev/autotest-status/2026-12-31-kspwheel-packs.md`). All 18 parts with KSPWheel roll, steer and press right, Critter Crawler's legs walk, and the wheels cost 2.32 us per part and frame (stock wheels 1.89). Of the 964 cases of the four sweeps 845 pass and 12 are small colour or speed warnings.
- Found in the pictures and FIXED 2026-12-31 (PR 4220), unit tests and the same four lanes again on one copy: every part below now matches in the pictures, PLANA's swing wings but for the white plate described under "Not measured". SXT's folding wing (`SXTWingSmallFolding`) matches too, folded and through all 17 frames of its motion (PP-59, `2026-12-31_2334`).
  - A part whose own animation stands beside a control surface had its fold neither recorded nor replayed: REKT's fins and winglets (`rektOTAVairFins`, `rektOTAVwingletPort`, `rektOTAVwingletStbd`), Farscape's wings, PLANA's swing wings, and SXT's folding wing before them. The recorder took the surface for the animation's own handler. Now a surface is none (`HasFixedDeployHandler` / `HasDeploySurface`): the fold is recorded under its own module, and on the ghost fold and surface are two clips (`DeployClipModule.surface`).
  - `PROXI-SC-body` (PLANA's shuttle): the bay doors were not recorded. Its cargo bay names module 0, the thrusters. Stock takes only an `IScalarModule` there; else the part's first animation is the door now, for the recorder as for the ghost (`FlightRecorder.BayDoorIndex`).
  - `PROXI-DCY-VAC`: the nozzle did not extend in the vacuum mode. `ModuleMultiStateEngine` names its clip in `EngineAnimationName`; the row reads it, and `OpenJet` / `ReverseThrust` stay for the parts that name none.
  - `RetRCSBlock`, `RetRCSBlockC`: the thruster block stayed down in its housing. `AnimatedRCS` (BDAnimationModules) has a row: up while its RCS is on.
  - `PWR210`, `pwr185p`, `kumoJet`: Firespitter's `FSanimateThrottle` moves the nozzle petals with the throttle and stops the heat clip of the same layer. The ghost does both (`GhostFirespitterThrottle`).
  - `critterCrawler`: the hatch of its engine stayed shut, because the part has a leg too. An engine clip now joins the part's other clips (`JoinModEngineClip`).
- Known limits of these: a flight recorded before the fix holds no fold or shuttle door events, so the part stays as its snapshot has it. In the game a surface stands still while the fold's clip, once loaded and never used, still holds it; the replay moves it (REKT's fins with the brakes on and still folded: the replay flares the airbrake by 60 degrees, the real one stays shut). After REKT's winglets fold out, the flap of the real one stands askew, probably at the angle it has when folded; the replay's stays in line with the wing. A throttle clip on a part with no engine (SXT's shock cone) stands still.
- Open, small, not looked into: the parachute cap of `ramp` sits 1% lower, the shrouds of `rektOTAVcore2` with a part under it, the direction of `rfRadialSpike`'s flame at low throttle, the thruster flames of `PROXI-SC-body` start 2 to 3 cm aside, and two parts whose heat or thruster state builds nothing (`MNZFarDrive`, `MNZFarscape`).
- Not Parsek's: B9 Procedural Wings throws in `SetupMeshReferences` on Retro Future's wings (`rFpWing1`, `rFpSurface`, `rFpCtrlSrf`, `rFpWingtip`), so the real part shows its default shape, and the ghost the same.
- Not measured: PLANA's parts with `ModuleDepthMask`. The module throws on a part that stands alone, the real one then shows its mask as a white plate, and the sweep's repair knows only ReStock's class (`PartParityDepthMaskRepair`). The ghosts look right.
- Left out: ROCapsules (needs Realism Overhaul, which the owner left out 2026-12-16), the HL-20 kit (only on SpaceDock), B9 Aerospace Legacy's gear (the pack is not listed for KSP 1.12).

---

## ~~WARP-TO-REAL-LEFTOVERS: rare ghosts beside the player that Real Spawn Control lists but cannot warp to~~ [FOUND 2026-12-31 by the two reviews of PR 4205, by reading; Real Spawn Control, low; FIXED 2027-01-01, unit tests; lanes RSC-21 and RSC-22 flown green, runs 2027-01-01_0429 and _0415]

Each was checked against the code and the design first; two turned out to be another fault than the one noted.

- ~~A ship that another ship's flight still damages, or takes a kerbal out of, reads `Later` with a greyed Warp.~~ Fix: its row and its Warp go to that moment (`GhostPlaybackLogic.BecomesRealAtUT`; for a ship only a rewind's hold brings back `RewindVesselHold.ReleaseUT`, with a stand-in recording for the jump to read). The hold waits until the jump has put the player down. `Later` stays where no date is known: a ship held by a running Re-Fly, or kept on for a flight of its own after the hit. Lane RSC-21.
- ~~An alarm that stops the jump at a moment the ship's flights recorded only relative to another ship refuses the move (`Degenerate`).~~ The recorder writes the place over the ground beside every relative one, so that was not it. The refusal came when the alarm rang while the ship used its engines or RCS, or between two sections (`not-coasting-at-t0`), as in a docking. Fix: the two places recorded around that moment, at most 3 s apart (`TimeJumpPlacement.TryFindManeuverPair`). Lane RSC-22.
- ~~A chain's last flight whose end was never drawn and whose spawn is blocked has no row.~~ With nothing drawn there is nothing to stand beside, so no row is right. The fault was behind it: the ship was given up after 5 s until the next scene load, against design 13.5. Fix: it is retried for as long as its place is taken (`RetryGhostlessSpawns`). Unit-tested only.
- ~~The target marker of a ship that waits beside another launch of the same craft sits on its orbit, not on the hull.~~ Fix: `GhostHullMarkerPass` finds the map vessel by launch, not by vessel number alone. Unit-tested only.
- Not a fault, known limit: a flight whose record shows no coast for a while (a long docking) says nothing about its orbit in between, so a burn inside it counts as a departure at the end of the last coast that is known.

## ~~WARP-TO-REAL-ROOM-LARGER-THAN-THE-STATION: a player parked close beside a station is moved tens of metres away by Warp to Real, also where nothing would overlap~~ [FOUND 2027-01-01 by lane RSC-19, runs 2027-01-01_0439 and _0541; Real Spawn Control, medium; FIXED 2027-01-01; lanes RSC-3, RSC-23, RSC-24 and OSC-1 green the same day, RSC-19 on 2027-01-02]

- In that run the ship stood 14.7 m from the middle of a station of more than a hundred parts. Warp moved it 35 m along the orbit and the station became real 42.6 m away. The move itself was exact, so the player flew the rest again.
- Cause: the station was a cube with its whole reach as half its side (20.3 m), the player's ship another, with 5 m around both and 5 m more after the slide. The check at the spawn kept 5 m around the station's box as well, so a shorter slide alone would have moved the station.
- Fix: both read the ships part by part (`SpawnRoomCheck`, `SpawnCollisionDetector.ReadOrbitShape` / `ReadLiveShape`), with open solar panels, antennas, radiators, legs and bay doors open and a Sun-following panel's whole turn. 2 m of air at the click, 1 m at the spawn, 5 m after a slide; no slide where nothing is in the way. The direction is unchanged (ruling Q7b). Rule and limits: `design-realspawn-time-jump-move.md` 4.4.
- The case it was found in, flown again (`2027-01-02_0142`): 122 parts, no slide, the station real 14.6 m away, drift 0.0 m.
- Not changed: the gate that refuses a Warp because a ship outside the group stands in the place still reads spheres.

## ~~ESCAPE-END-SHIP-NOT-SHOWN-WHILE-IT-WAITS: a ship last seen leaving the Sun's reach is not shown until its next flight~~ [FOUND 2026-12-30 by reading; flight, map and relays, very rare, low; FIXED 2027-01-02, 1.0.7, unit tests; lane WSH-17 green]

- The owner's rule of 2026-12-30 asks for a ghost from the end of one flight to the start of the next. A ship whose recording ends on an open escape from the Sun had none. Its end is written as SubOrbital, because an open orbit is no closed one, and flight, map and relays each asked for a closed one.
- Fix: one shared answer, `EscapingEnding.HoldEnding`. An escape from the root body (no parent, so no sphere of influence ends there) reads as an orbit wherever the question is "where is the ship after its recording": the coast and its two releases, the holds, the far watch's gaps, the map vessel and the Tracking Station row, and the relay. An escape from a moon or a planet goes on around the next body, which its last orbit does not say, and stays as it was. The stored ending and the words on screen do not change.
- The map's end orbit came from `RecordingEndpointResolver.TryGetEndpointAlignedOrbitSeed`, whose walk reads closed orbits only. For a ship a planet's pull threw out of the Sun's reach it gives the ellipse from before; the map now takes the stored terminal orbit first for such an end (`GhostMapPresence.TryResolveGhostProtoOrbitSeed`).
- Stock draws an open orbit without bounds from one asymptote to the other (`OrbitRendererBase.UpdateSpline`, e >= 1), so the map needs nothing of its own.
- Lane WSH-17: a relay probe leaves the Sun, is terminated later, and waits until then in flight, on the map, in the Tracking Station and as a relay. Its teleport is the new seam op `CheatTeleport op=escape-direct`.

## ~~SHIPS-LOST-UNPROVEN-SHAPES: event shapes that may leave a ship without a recording~~ [LISTED 2026-12-30; recorder, low to medium; FIXED 2026-12-31, 1.0.7, unit tests; flown green in DKN-15 `2026-12-31_1617` and DKN-16 `2026-12-31_1429`]

Suspects left over from the search for ships that vanish. All were real by reading; the first one only in some docks, see there.

- ~~Two real ships nobody recorded dock by their magnets after a Tracking Station Fly.~~ A close look says when: at 1x the pull of the magnets changes a light ship's orbit by more than the watch's 1 mm/s, so the recording started just before the dock and knew both. Under physics warp, in which the watch waits, or with ships too heavy for the pull to show, the first change came after the dock and started a recording that knew only the joined ship (by reading; DKN-15 proves the start by the dock, a magnet dock under warp was not caught in a flight). After a rewind the ship that was absorbed stood there as a real ship beside the replay that already carried it. Fix: a dock of the watched ship is a first change of its own. The recording starts inside `onPartCouple`, while the two are still apart (`ParsekFlightPostSwitchAutoRecord.TryStartAtDockOfWatchedVessel`), and the normal dock path then writes a Dock branch that names both. A ship that left the watched one before it, in the same frame or under the same warp, is branched off that recording too, unless it is the ship that docks: the Dock branch names that one.
- ~~A dock, an EVA or a boarding in the very frame of another split.~~ A split is finished one frame later and its recorder is parked until then, so the event armed nothing. Fix: the event finishes the waiting split first (`ParsekFlightSplitBrancher.SettlePendingSplitFor`). A claw's grab does it before it moves the focus (`ClawGrabScopePatch.SettleWaitingSplit`), because `ModuleGrappleNode` switches ships before it couples. The mirror case is fixed too: an undock or an EVA after a dock and before the Update that writes the dock (`SettlePendingDockFor`).
- ~~A claw on a background ship lets go of an asteroid.~~ The scan after a background split left out every space object. A rock now counts as a piece when stock itself named the ship it left (`BackgroundRecorder.IsKnownToHaveLeft`, from `onVesselsUndocking` or the decouple origin). A rock stock spawns in the same instant stays out. A ship half that carries a rock is no longer left out either.
- ~~A crew transfer that empties one half before an undock.~~ Settled by reading, no loss: `ShouldRecordAsOwnBranch` is asked at the undock. A half with a command part is recorded with or without crew; a half without one and without crew gets its own recording since UNDOCKED-DEPOT-NOT-RECORDED.
- Tests: `CoupleEventRecordedVesselTests`, `SeparationPieceRecordedOnceTests`, `PostSwitchStructuralSplitTests`.
- ~~One action-group key makes two kerbals leave their command seats in the same frame; the second got no recording.~~ `HandleKerbalLeftVehicleUndock` took the parked recorder for "nothing is recording", and its deferred start then found the recorder running. Fix (2027-01-01): the second kerbal's `onPartUndock`, while he still sits on the seat, finishes the first one's branch (`KerbalPartLeavingSeat`). Only the second kerbal of one key goes this way: one a bump throws out of a background rover gets no focus and stays with the background split check. The ship is a background leg then, and his EVA branches off that leg (`TryBranchKerbalOffBackgroundSeat`). Lane DKN-15, cell `two-seats`, green `2027-01-01_0434`.
- ~~A decoupler that fires after a dock and before the Update that writes the dock; the stopped recorder did not see the joint break.~~ Fix (2027-01-01): `onPartDeCouple`, or `onPartJointBreak` with a force, on the joined ship writes the dock first (`ParsekFlightSplitBrancher.OnPartDeCouple` / `OnPartJointBreak`) and hands the event to the new recorder, which is no receiver of an event that is already running. The breaks without force that `Part.Couple` makes itself are left alone. A break the background recorder has taken already, on the partner's leg, stays there. Lane DKN-15, cell `decouple-after-dock`, green `2027-01-01_0434`.
- ~~A part torn off by force in the frame of a dock with a station that is a background leg.~~ The piece was recorded, but its breakup replaced the station leg's `ChildBranchPointId`, which named the dock (both have the same UT). Fix (2027-01-01, unit tests, not flown): a branch at the same time that ends the recording keeps the link (`ShouldKeepEndingBranchLink`), and the leg keeps its own end snapshot instead of the joined ship's. The piece still hangs on the station's ended leg.
- Left, very rare: a decoupler of the same ship and a second seat on one key, all in one frame; and two kerbals who leave a rover no flight records on one key (only the one with the focus is recorded).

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

## ~~ROUTE-DUNA-DOCK-GOES-BACK-A-LAP: a supply ship about to dock at Duna is put one lap back when a station it left long ago is nudged~~ [FOUND 2027-01-01 while testing the entry above, no game; supply routes, visual, low, rare; FIXED 2027-01-01, 1.0.7, unit tests]

- From a Mun station by a Kerbin station to one round Duna (`mun-station-kerbin-station-duna-station`), the Kerbin station pushed by 0.1 or 1 m/s: 400 and 1,500 s before the dock at Duna the ship flies up to the station, goes back 2,681 s of its flight (2,980 km) at the dock's time, and docks a lap later. Pushed by 0.1 m/s a day before, it docks a lap later with no step. Pushed by 5 m/s, nothing happens.
- Cause: the nudge makes the docked wait near home longer or shorter, and with it the run, by whole laps of the station at Duna. The launch itself stays within its window, so the ship was taken for the same one, and when its run was over the new timing had it on its way again for one more lap.
- Fix: a ship is also lost when its run would end at another time, or when it would be at another time of its flight now (`MissionLoopUnitBuilder.RouteRun`, `IsLostIn`), and when its run is over but the new timing has the same launch on its way again. It then ends its run as it left. Changes no timing rule. Measured: 27 pushes of five launches, none bad (6 on main). Test: `StationsInARowTests.AStationPushedWhileTheShipOfARouteIsOnItsWay_TheShipFliesOnAndEndsItsRun`.

## ~~LOOP-TWO-STATIONS-ON-ONE-ORBIT-THEN-A-PLANET: a loop by way of two stations that share an orbit, or docked at a Mun station and on to a second one, and then another planet docks beside them~~ [FOUND 2027-01-01 while testing the entry above, no game; loops, visual, low; FIXED 2027-01-01, 1.0.7, unit tests]

- Two stations on one orbit, 810 s apart, and Duna after them: 1,200 to 1,500 km beside both round Kerbin, 250 to 480 km round the Mun with the second tilted by 0.1 degrees. Nobody pushed anything. Two that share an orbit keep their distance, so a launch that meets one meets both.
- A flight that starts docked at a Mun station 50 km up, goes to one 120 km up and then to Duna: 89 to 624 km beside the second.
- Cause: between two stations that share an orbit no turn and no wait brings the next one nearer, so every way to read the flight found one thing out of place and it was timed for the planet alone.
- Fix: a flight that lacks a little in every reading is flown by the launch that lacks least (`TourPlan`, `TourLaunches`, `TourAim.Lacks`): both stations are met to the metre when they kept their distance. Changes no timing rule. Tests: `StationsInARowTests.EveryStopIsMet`, row `kerbin-two-stations-on-one-orbit-duna-station` of `ForgedMatrixTests`.
- Left, low: when one of the two was just pushed, the ship slides over to it fast on the next launch.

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

## ~~KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP: welding two docked ships with USI Konstruction reads as a separation, so the replay loses one half~~ [FOUND 2026-12-28 by reading the mod's source and decompiled KSP, never seen in the game; mod support, low; owner go 2026-12-28; FIXED 2026-12-28, lane PP-147 green 2026-12-29]

- Why: `NodeUtilities.SwapLinks` gives the part behind the second port its new parent, then calls `PartJoint.DestroyJoint`, which fires `onPartJointBreak` before anything else. The recorder found a parent and the part's own attach joint, and wrote a Decoupled event, which hides the part and everything behind it.
- Fix: the mod's weld is one call, so both recorders know a break inside it is no separation (`JointWeld`, as for Dock Rotate), and they write how far the weld moved the far half. The rule and its limits: `dock-undock-recording-structure.md` 2.3.
- Flights already recorded with a weld stay as they are: the wrong event is in them.
- Kaboom!'s glue is a copy of this weld and had the same fault: KABOOM-GLUE-HIDES-HALF-THE-SHIP.

## ~~KABOOM-GLUE-HIDES-HALF-THE-SHIP: a part blown up with Kaboom!'s glue on reads as a separation, so the replay loses everything behind it~~ [FOUND 2027-01-01 by reading the mod's source, never seen in the game; mod support, low; owner go 2027-01-01; FIXED 2027-01-01, lane PP-195 green 2027-01-01]

- Should: the ship stays whole on the replay, the part explodes, and what was behind it moves up as it did.
- Was: with its glue on, Kaboom! copies Konstruction's weld (KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP), on two docked ports and also on one ordinary part between two others. The recorders wrote a Decoupled event for the part behind it, which hides it and everything beyond. Without glue the mod calls stock's `Part.explode`, which was recorded right.
- Fix: `KaboomWeldPatch` opens the same `JointWeld` scope. New beside Konstruction: the ghost finds the way of the move for one ordinary part (`JointTurn.TryFindGluedPart`), and a second glue before the same part goes on from where the first ended (`JointWeld.MovedSoFar`). Rule and limits: `dock-undock-recording-structure.md` 2.3.
- Flights already recorded with the glue on stay as they are.

---

## ~~LOOP-MOON-FLIGHT-THAT-BURNS-ON-THE-WAY-HOME: a looped Minmus landing and back leaves years apart and still passes beside Minmus~~ [FOUND and FIXED 2026-12-27 with LOOP-OWN-SHIPS-READ-AS-STATIONS; mission loops, medium; computed, not looked at in the game]

- One Minmus landing of the owner's career had no foreign ship any more, but no method that turns or aims it fitted: it left on whole periods, first some 3,270 Kerbin days ahead, and passed 0.4 to 0.9 of the radius of Minmus' space beside its recorded way in. Now it leaves 13 days ahead and then about every 23, and meets Minmus exactly.
- Cause: 1,140 s after it leaves Minmus' space the ship burns 166 m/s, more than the 143 m/s a new burn on the way may cost, and then coasts home for 175,000 s. Only the coast next to the edge was aimed again, and 1,140 s are too short to turn anything.
- Fix (`MoonBend.EarlyBurn.cs`, `MoonBends.BurnSoonAfterTheEdge`): where the last burn dearer than that limit comes within the first tenth of the way home, the coast after it is the one aimed again. The ship leaves the moon as recorded, flies on to the burn with the moon's motion of that launch, burns at the recorded instant, and the burn itself is what changes. Its change counts as the new burn and has the same two limits (143 m/s for Minmus, 44 degrees). Tried only when nothing else turns the flight, so no other flight changes: launches of 46 committed fixtures and 249 forged flights are the same.
- Also: a vessel left on the ground, on record with its place alone or with gaps between its sections, counts as standing (`StandsOnTheGround`), no longer as one that "flies on beside" the landing.
- Neither is used by a run that left on the timing of 1.0.6 (`LaunchSettings.KeepsEarlyBurns`, `KnowsLoneStands`). Supply routes have both from their date on.
- Stations at the ends: since 2027-01-01 (ROUTE-STAGE-OF-THE-CLIMB-HOLDS-THE-LAUNCHES).
- Not covered: a big burn shortly before the ship arrives at a moon (MOON-BIG-BURN-SHORTLY-BEFORE-THE-MOON) and a flight to several moons of one planet.
- Tests: `MoonAimTests.ABurnSoonAfterTheMoon_Stays_AndTheCoastAfterItIsAimed`, `AFlightThatCanBeAimedFromTheEdge_KeepsNoBurnApart`, `LandingAfterLapsTests.AVesselLeftAloneOnTheGround_StandsThere`, `LaunchPlannerTests.TheSettings_TellALoopFromARoute`.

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

## LOOP-START-STILL-WAITS-AT-THE-EDGE: a few looped launches from the ground still wait beside their planet, or step at a moon on the way [FILED 2026-12-24 with step 5.1 of `plan-one-launch-planner.md`; flights with a stop at a moon first FIXED 2026-12-29 (1.0.7, PR #4083), lanes FFL-155 and FFL-156 green, a station of the launch planet first FIXED 2026-12-30 (1.0.7), unit tests; several stops near home FIXED 2026-12-31 (1.0.7), lanes FFL-176 and FFL-177, also with tilted stations 2027-01-01, lane FFL-201 green; stations on stretched orbits FIXED 2027-01-01, lane FFL-202 green; a stage still falling at the end FIXED 2027-01-01 (1.0.7), lane LP-6 green; mission loops and supply routes, low; OPEN: the rest]

- What the player sees: the ship lifts off up to a day early and stands beside its planet, just inside its edge, until the window. The owner wants no such wait (2026-12-24 11:12 and 11:15). A start straight from the ground no longer does it: it lifts off at the hour that points it the right way (`Reaim/GroundLaunch.cs`, `plan-reaim-moon-launch.md` 19).
- Left, each named in the log (`ground launch ... keeps whole days: reason=`): a flight that meets a station in orbit (`launch-station`; a base on the ground is none since 2026-12-25, nor a probe of its own since 2026-12-26) or passes a moon (`launch-moon`) of the launch planet where the flight is not timed for both (see OPEN below), one with something recorded there after the ship left (`launch-data-after-exit`), and one that would skip a window for want of the day of room it needs (`no-room`). A flight from Moho's ground with its big burn round the Sun is not aimed at all (`loop=refused reason=launch-launch-day`). The run an older loop still finishes keeps its old times by rule.
- FIXED 2027-01-02 (1.0.7, lanes LP-10, FFL-10 and V32T re-pinned, flights owed), flights that pass the Mun or Minmus on the way out. Loops and supply routes. Before: on to Gilly, in orbit, docked or landed, a step of 9.9 times the size of the Mun's space at its edge, and 4 to 17 days at Eve's edge (the flown flight `eve-gilly-recorded` too); past the Mun or Minmus from a station or an orbit round Kerbin 0.4 to 3.1 times the size of its space; to Ike at the end 0.06 to 0.18 of Ike's space; a stop at the Mun or Minmus and then Gilly or Pol 42 to 277 times the size of the last moon's space. Causes: the flight to a moon of the other planet was timed without the Mun (`MissionLoopUnitBuilder.TimeByTour` refused it as direct); the moon passed near home was aimed at only on a start from the ground (`TourPlan.MoonPastTheLaunchSite`) and never with a second ship of the flight there; and a launch whose way in leads past the last moon was taken for want of a comparison (`TourAim.StepsAtAMoon`). Now the search also looks at the other ways in to the planet, 5 degrees apart, and takes the nearest from which one burn leads to the moon (`TourSearch.FromTheNearestSide`). Of two launches the one that steps at no moon it is aimed at goes first. Measured on 84 made-up loops, 12 launches each, beside the version before: 34 that stepped are exact, none is worse, every dock and landing within 5 m; 3 of 8 supply routes the same. Some launch more seldom than when they stepped, because a window without such a way has no launch: by way of an orbit round the Mun to the ground of Gilly up to every 2,058 days (1,405 before), from Minmus' ground to Laythe's 4,390 (2,775), and with a second ship let go on the coast to the Mun once in 1,346 days where it was 706 (the mean is 768, before 679). The ship under way at the update finishes as it left. Changes no timing rule. Tests: `PastAHomeMoonTests`.
- OPEN, left of it, as before: (1) a station of Kerbin tilted by a degree or more and then past the Mun to another planet (9.9 times the Mun's space, and 1,500 km beside the station; `tour: a-station-and-more-in-one-piece`). (2) Past the Mun to a station of Duna and on to an orbit round Ike, and past the Mun to a station round Ike and down to Duna, loops only (9.9 times; the second docks 290 km beside the station, its route is exact). (3) Duna's ground and then an orbit round Ike (1.0 of Ike's space). (4) From Minmus to Pol's ground one launch in ten as it leaves Minmus (4.3 times Minmus' space; before three in ten), and a start on Minmus to the ground of Gilly (1.2 times Gilly's).
- FIXED 2027-01-01, lane LP-6 green (`2027-01-01_0337`): a flight with a dropped stage that still flies when the mission ends (`fall-past-span`), loops and supply routes, from the ground, from an orbit, from a moon or a station. It kept whole days for the sake of the stage, with the wait and a step at the edge; with a station round Kerbin first it also docked 1,490 km beside it. The reason was that the falling ship of an older launch is not drawn while a launch is held; a launch timed by its hour is never held (`GhostPlaybackLogic.DrawsOlderLaunches`). A dropped stage is drawn for each launch until its fall ends or the next ship leaves, as before. The owner does not ask for more ("we don't care about what debris does", 2026-12-30). Measured on 16 made-up flights with 1 to 4 such stages: the launches of the same flight without the stage, no wait, no step, every stage drawn. The owner's flight to Moho (`moho2-landing-stock`) stood at Kerbin's edge for up to 5.7 hours, now not at all. A ship under way at the update finishes as it left (`LaunchSettings.LeavesItsStagesFalling`). Only a launch that still waits at the edge for another reason keeps whole days for a falling stage. Tests: `FallingStageStartTests`.
- FIXED 2026-12-29, a flight that lands or docks at the Mun or Minmus and then goes on to another planet (in the log `tour=Kerbin+stands@Minmus-...` or `+docked@`). It was timed for the other planet alone, so the ship stepped to the moon and back at its edge: by 10 times the size of the Mun's space, 41 of Minmus', and by up to 4 of Minmus' with a station there; some were not timed at all and stepped by 850. Now the way to the moon is a small flight of its own (`Reaim/TourWayThere.cs`), timed backwards from the way on: the ship waits at the moon, on the ground or docked. So is a plain orbit round Minmus on the way (`TourPlan.MoonPastTheLaunchSite`). Measured on 27 made-up flights to Duna, Moho, Eve, Jool and Eeloo: no step left on any edge, every dock and landing exact, a launch at every window. The ship under way at the update finishes as it left.
- FIXED 2026-12-30, a flight that docks with a station round Kerbin first and then goes to another planet, there and back too (in the log `tour=Kerbin+docked@Kerbin-...`). It was timed for the planet alone: the ship docked 1,590 km beside its station, stayed docked for up to 5 million seconds, and stepped by 864 times the size of Duna's space at the edge. Now the flight is split at its last dock at home, as at a stop at a moon: the way up is timed backwards from the way on, and the ship waits docked at the real station (`TourPlan.HomeStop`, `TourWayThere.Split`). Measured on Duna and Eve, with a landing there, back to an orbit, the ground or a second station round Kerbin: every dock and landing exact and no step on any edge.
- FIXED 2026-12-31, two or three stations round Kerbin first, or a station round Kerbin and then a station, a base or the ground of the Mun or Minmus, and then another planet (in the log `tour=Kerbin+docked@Kerbin-Kerbin+docked@Minmus-...`). Before: docked 1,600 to 2,000 km beside the stations and a step of up to 864 at the edge. Now each stop is the end of a way of its own (`TourWayThere.Before`), and the ship waits at each until the next is in place. Measured on 40 made-up flights to Duna, Eve, Moho and Jool, from the pad or docked, there and back: every dock and landing exact, a launch for every window (up to 245 days off the best one where a station of Kerbin, the moon and its station have to fit). A landing on the Mun after a station there was 3.9 km off, turned with the tilted station; it is exact now.
- FIXED 2027-01-01, a stop at the Mun and one at Minmus, in either order, on the ground or docked, and then another planet, loops and supply routes (in the log `tour=Kerbin+docked@Mun-Kerbin+docked@Minmus-...`). Before: docked 760 to 830 km beside the stations, or a step of 41 times the size of Minmus' space at its edge with the two grounds. The way between the two moons is the one of TWO-STATIONS-OF-ONE-MOON (`TourPlan.BetweenTwoMoons`), now aimed in such a flight as well (`MissionTour.AimsFromMoonToMoon`), and the station at the moon it is aimed at counts as met (`TourPlan.ReadBetweenMoons`). Measured on 16 made-up flights to Duna and Eve, from the pad or by way of a Kerbin station, there and back, on 10 to 14 launches each: every dock and landing exact, no step, as often as with one stop near home. With a second station at one of the moons there are weeks in which Minmus is in reach at no time; the ship then takes the time that asks least (`TourSide.Last`, as `First` does near home), where the review found a step of 16 to 40 times the size of Minmus' space on one launch in ten: none left on 230 launches of six flights. Pushed by 5 m/s, saved and loaded: 168 of 168 in place. Still as before, not timed (760 km or more beside a station): a start at one of the two moons; both moons, the other planet, and a moon or a Kerbin station on the way home. Tests: `BothMoonsTests.ThenOnToDuna_EveryDockIsMet`, `ThenOnward_WhereMinmusIsInReachAtNoTime_NoLaunchJumpsAtItsEdge` and `OnToDuna_TheShipUnderWayAtTheUpdate_FinishesAsItStarted`.
- FIXED 2027-01-01, lane FFL-201 green (`2027-01-01_0455`): several stops near home and then another planet where the stations go round in different planes, or a station of Kerbin comes after a stop at a moon. Loops and supply routes. Before: timed for the other planet alone, the ship docked 600 to 1,700 km beside its stations and stepped by up to 864 times the size of Duna's space at its edge. The same after a push of one of two stations of a moon by 5 m/s, which tilts its orbit a little (pushes up to 5 m/s must not stop a route, owner 2026-12-29). Cause: the small turns and single burns by which the ways between such stations fit near home (`TourPlan.MayTurnALittle`, the burns of `MissionTour`) were only allowed on flights that stay there. Now a flight that goes on may use them too, up to its last stop near home; but only where no reading without them has all in place, or a flight from a tilted Mun station down to the Mun and on to Duna would leave every 4,800 days instead of every 915; the last try also turns what is flown at the moon freely (`TourPlan.TurnsFreelyAtItsMoon`). Measured: 159 made-up flights with two to four stops to Duna, Eve, Dres and Jool, 5 to 8 launches each, every liftoff, landing, dock and undock in place (70 of the 96 to Duna were wrong before); 96 of them as routes too; 192 pushes of one station. 119 more at random against main: 32 wrong before, none now, and none that worked changes its launches. Tests: `StopsNearHomeThenOnwardTests`.
- FIXED 2027-01-01 with it: a ship that goes up from the pad to a tilted station lifted off up to 750 m beside its pad on later launches, also on flights that stay near home. What it flew from the ground to the station was turned about the axis of the station's orbit, not of the planet (`TourPlan.TurnAboutWhatItLeaves`). Test: `UpToATiltedStationFirst_ItLiftsOffFromItsPad`.
- FIXED 2027-01-01 with it: the speed of a station could not be read from an approach recorded at the lowest density (a place every 8 s), because the reader looked 5 s either way. Without it no push is allowed for, so a Minmus station pushed by 5 m/s was missed by 830 km from the next launch on. It now looks 8.5 s either way where it found one place alone (`StationMeetingPointMath.TryRobustSampleVelocity`).
- OPEN, found 2027-01-01, each also on main before it: (1) from a Minmus station to Jool the ship steps by 2.5 to 3 times the size of Minmus' space as it leaves it on some launches, depending on the day it was flown. (2) Mun station, a station of Kerbin tilted by 3 degrees, the ground of Minmus, Duna: launch 7 of 40 steps by the size of the Mun's space at its edge. (3) A round trip with a stop near home leaves far more seldom than the same trip without one: Duna up to every 3,616 days against 1,845, Eve 8,135 against 2,730, Dres 20,006 against 8,549. None of the three needs a changed timing rule; (3) would change when such trips leave.
- FIXED 2027-01-01, lane FFL-202 green (`2027-01-01_0818`, and `2027-01-01_0916` after the review): a station on an orbit stretched by more than about 2.5% (as 40 by 60 km round the Mun) and another planet, loops and supply routes. Before: with such a station round the Mun or Minmus on the way the flight was not timed by it, docked 510 to 840 km beside it and stepped by 860 times the size of Duna's space at its edge; with one round Kerbin, Duna or Eve the ship stepped by 1.0 to 1.5 times the size of their space at the edge. Two causes. (1) `StationLap.MaxMissShare` is now 0.5, an orbit about 25% stretched (1.0.6 had 0.05, `MaxMissShareOf106`, by which a loop that runs at the update finishes its ships). (2) With a coast that nothing aims at the station, the ship closed what was left in the last minute, 10 to 300 km at up to 4,000 m/s. Now it slides over before the dock as near home: in the last 5 minutes, at 30 m/s at most, so for a larger gap it starts earlier, also in an earlier recording of the ship (`StationArriveSlide`, `BesideStationPaths.Arrives.cs`). On a stretched orbit the station also goes at another speed than recorded: the ship takes that up in the last 10 minutes and goes until then by where the station is at the meeting, so it swings less far past it (48 km at Duna at a stretch of 0.05 and 114 km at Eve, 71 and 250 by the plain difference; 42 to 85 m/s at Duna at 0.02 to 0.05). It stays above the air where the station is much lower now, also from a low waiting orbit: it is as much lower all round the planet, where a step straight across would take it down once a lap (to the ground of Duna and Kerbin at 0.2). On the way from a stretched station of Kerbin to a moon the launch is aimed at, the way back to its own path goes on over the burn (`StationLeaveCoast.turnOfAll`; it was dropped there, 30 to 660 km at once). And a ship that docks with a station of Kerbin after its low orbit, and goes on to a moon and a planet, waits docked instead of in that orbit, as with a round station: the wait turned it to another plane than a tilted station has (up to 27 km at once; `TourPlan.DocksBetween`), and where the ground of the moon came next it missed the station by 1,217 km. Two stations round Kerbin that go round in nearly the same time, one of them stretched, are each the faster one for a part of every lap: the search for when both are in place ran off and such a flight launched once in years or never; it is looked for step by step now (`TourSide.TryLookForBoth`). Where the two are on other tilts as well (0.1 degrees and more), the path may hardly be turned, and the search in steps of the mean time between two meetings passed by all the good ones: now each lap of the one station is gone through (`TourSide.TryNextOfBoth`), which finds a launch for every window to Duna (32 made-up pairs, up to 40 degrees apart, 13 of which never launched before; the first version of the search left 1 of them and 7 of 91 random pairs that never launched or stopped, and the 11 such flights tried again all launch) and takes some 30 ms instead of up to 1.4 s. Where no time of a window has both in place, the one that lacks least is flown, and the ship slides over (up to 300 km, at 30 m/s, above the air). In the last 10 minutes before the meeting the way over is drawn in arcs of at most 20 s, so the ship does not fly by the station and back. Two stations near home one after the other, and a Kerbin station after a Mun station, where the launch flies orbits of its own home, go over without a jump too; so does a burn over which such a launch is drawn on an orbit. Measured on 88 made-up flights with stations stretched by 0.02 to 0.7 round Kerbin, the Mun, Duna and Eve, as loops and as routes, 4 to 5 launches each: before all 88 wrong, now 83 right (docks within a metre, no step). Some 300 flights to round and tilted stations launch to the second as before. Stations pushed by 5 m/s before, during and after the slide, saved and loaded, one station alone: all in place. No timing rule changes, but flights to such stations, wrong before, leave at other times from the next launch on. Tests: `StretchedStationTests`, `StationTurnTests`.
- FIXED 2027-01-01 (1.0.7, lane FFL-205): a station of another planet on a stretched or tilted orbit, and after it another station of that planet, a station round its moon or its moon's ground; also a second station that is stretched or tilted. Loops and supply routes. Before: the first was met and the next one missed by 500 to 1,030 km; a loop on to Ike also missed the first one and jumped at the edges of Duna and Ike (110 to 810 km). The ship waited docked by parts of a lap, and on such an orbit that leads to another height. Now it waits whole laps of the station it is at (`OrbitWaitArrivalAim.InWholeLaps`), at most 200, until the next one is in place within 5 km, which the last coast takes up. It is turned back to its own path there but for 0.00001 degrees (`LeftOverDeg`): 0.01 as on other windows put it 150 to 320 m out of the plane of a tilted Jool station 10 s after it left. Measured over 20 launches each, loops and routes, round Duna, Eve and Jool: every dock and landing exact. Changes no timing rule. Test: `StationsInARowTests.EveryStopIsMet`.
- Left there, as before: three stops at the other planet (a loop misses the middle station by some 1,000 km), and a flight home again after two stations there.
- FIXED 2027-01-01: a looped flight with two stops near home that hardly line up never launched (from the pad to a station 150 km over Kerbin, one 120 km over the Mun and a station of Dres). A loop must never stop: after 20 years without a launch that has all in place (30 on a flight to Dres or farther) its search flies the one that lacks least (`TourLaunches.lacksLeast`). Changes no timing rule. 21 made-up flights that worked keep their launches.
- Left there, rare: stations on orbits stretched by 0.4 and more, as before; and a station at another planet that is both stretched by more than 2.5% and tilted by more than some 1.5 degrees with a landing after it (the arrival turns with the ground, which carries no tilted orbit: `StationLap.IsFollowed`). Changes no timing rule.
- Left there, rare: a Mun station that goes round against the turn of the Mun on a tilted orbit, then the ground below it: the looped ship lands up to 96 km off and jumps there, as before (row `kerbin-mun-backward-station-mun-ground-duna-orbit`). On a level one it leaves the station up to 4.7 km beside it, before 91 km.
- Left there, rare: a Minmus station on an exactly level orbit and then the ground of Minmus. A push of that station by a few m/s tilts it, the flight is then not timed at all, and the ship under way is not drawn.
- Still open there, seen on made-up flights: the undock from a station round Kerbin tilted by 0.1 degrees steps by 2.4 to 2.6 km on some launches where the ground of the Mun or Minmus comes next, 6 km from a station round the Mun where its ground comes next (the ship leaves on the turned path, the station does not turn; LOOP-LEAVES-A-STRETCHED-STATION-ACROSS). Each as before: a station of Kerbin and a visit to an orbit round the Mun (one step of half the Mun's space at its edge); the ground of Minmus out of a low orbit tilted by 20 degrees; and the ground of Duna by way of Ike, which turn together, to Kerbin (one step the size of Duna's space at Duna's edge).
- Fix: the first needs the station or the moon in the choice of the hour (as the starts at two moons have it), the last a stage that falls on past the end of the mission.
- Tests: `GroundLaunchTests.AStartThatCannotTurnWithItsHour_KeepsWholeDays`, `TourWayThereTests`, the rows of `ForgedMatrixTests.ByWayOfAMoon.cs`.

---

## ~~LOOP-COUNTS-FROM-0-AFTER-A-STATION-LOADS: a loop between planets counts its launches from 0 once you visited its station~~ [FILED 2027-01-02, lane FFL-42 red (`2027-01-02_0012`); CLOSED the same day as harmless, the lane takes every number, its flight owed; mission loops]

- What happens: while a looped ship is on its way, the player loads a station it docks with. The loop says `its launches changed with its stations`, finishes the ship as it left and counts its next launches from 0. Ship, launch times and docks stay right: in FFL-42 all three runs leave when they did on 2026-12-26 and the third docks at 0.00 and 0.01 m.
- Why no tolerance: loading turns the station's orbit by a hair, and the dock it is timed to was recorded long ago. In a test without the game a push of 0.1 mm/s puts the station 14 s (some 10 km) elsewhere at that dock, so the arrival has to be aimed again, and a ship under way must end as it left. That is the hand-over of a pushed station, at its smallest.
- Why it is harmless: no window shows the number and no save keeps it, a loop does nothing once per run by it (only supply routes do, and they keep their own count, `RouteOrchestrator.HandOver.cs`), and both scenes rebuild a ghost whose run is another one, also where both have the same number (`GhostPlaybackLogic.MembersHandedOver`), which is what a watch follows.

---

## SECOND-PIECE-STARTS-BEFORE-ITS-SECTION: a probe or lander's flight cut where it leaves the air has a second piece that starts a moment before anything in it can be drawn [FOUND 2027-01-02, lane GS-8 red (`2027-01-02_0230`), not from PR #4279 which flew it; OPEN; recordings and replay, low]

- What happens: for up to one sampling gap (here 0.14 s, at most about 0.5 s) the second piece counts as under way and is hidden as `coverage-retired` (`no-covering-section`). The first piece still runs for that moment, so nothing should be missing on screen; not checked close up, in GS-8 both pieces are 81 km away and hidden by distance.
- Cause: when a probe recorded in the background leaves the air, its new section opens at the moment of the change (UT 162.76) but takes the sample before it along (`Boundary point seeded: ... ut=162.62`). The cut is at 162.76 and the optimizer puts an interpolated sample there, then rebuilds the flat list from the sections, which brings the 162.62 sample back, and `StampExplicitBoundsFromPayload` takes it as the second piece's start. A piece of a ship that came off another is only drawn inside its sections.
- Older than this find: the green GS-8 `2026-12-26_0538` has the same hole (starts 162.46, section from 162.52, the same `recorded-relative-retired` line). It lasted one or two frames there and the census did not look in them. Whether the lane is red hangs on where the last sample falls before the edge of the air.
- To do, in a PR of its own: the second piece of a cut starts at the cut. Flights already recorded keep their bounds, so the replay should also not count such a piece before its first section. GS-8's list of allowed reasons stays as it is.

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
- Open, not from this fix: a supply route home from the Mun to two stations at 150 and 300 km, tilted by 5 degrees, whose first station alone is pushed by 20 m/s or more in mid-run: the flight can fall out of this timing and the ship under way is drawn some 23,000 km off. A loop holds at 40 m/s.
- The same on the way out, loops and supply routes, from a docked start and from the ground (FIXED 2026-12-31, lane FFL-196 flown, run `2026-12-31_2133`): from a tilted or stretched station to a second one and then to a moon. A docked start had no launch times of the moon at all and one from the ground was timed by the first station alone, so the ship passed up to 1,800 km beside the second. Now the ship waits twice: at the first station for whole laps, as on the way home (`StationHop.WaitAtTheSecond`, `TryComeToTheSecondBefore`), and at the second until the turned way to the moon begins. From the ground it meets the first station beside its recorded place, up to 17 km ahead or behind, and moves over during the laps (`LowOrbitWait.TryMakeUpToThePlace`, `LoopInsert.BeginsAside`). That wait is counted in laps of the recorded orbit there, so a push of the first station moves no ship under way. A flight that circles in a level low orbit between the second station and the moon waits for the moon in that orbit, in its laps. A launch keeps both numbers of laps, also in the save. Not for a run that keeps the launches of 1.0.6 (`LaunchSettings.WaitsAtEachStop`).
- Measured, 15 made-up flights as loops and as routes, 8 launches each, stations tilted by 2.5 to 20 degrees or stretched by 0.05: every dock and undock in place, no step over 3.1 m, a launch every 2 to 57 days; at 200 and 360 km 134 at most, a level first and a stretched second one 206 (as before). In systems 2.5 and 10 times as large and in JNSQ too, no step over 7.3 m. 392 pushes of up to 5 m/s, of one station or all, each with a save and a load: every ship stays where it is. Tests: `TwoStationsOnTheWayTests`, `PushedStationTests.OnTheWayOut_AShipThatWaitsAtBoth_StaysWhereItIsWhenOneIsPushed` and `OnTheWayOut_AShipThatWaitsForLessThanALap_StaysWhereItIsWhenThatStationIsPushed`, two rows of the flight table.
- Left, small: (1) a push can bring the laps of two such stations so near to a repeat that they would wait over 1,200 laps; later launches are then timed by the first alone, as the rules say. (2) With the first station gone, the map orbit of a ship moving over to its place starts 9 to 38 km from the ship (`CirclingMapSegment` does not know `BeginsAside`). (3) Planning took 3 s for a level second station followed by a 500 km orbit.
- Open: Mun station, Kerbin station, the same Mun station, a second Mun station is timed by nothing (1,590 km, and steps at the edge of the Mun's space).
- Found in FFL-196's log, not from this fix: a ship that waits exactly between two of its recordings was drawn by both. Fixed 2027-01-01, LOOPED-SHIP-DRAWN-TWICE-IN-A-WAIT.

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

**Recording, rewind and ships**

- REFLY-DISCARD-AFTER-A-CRASH-KEEPS-THE-DEBRIS: with the attempt in the side slot and another flight's merge dialog open at a scene exit, that dialog's Discard does not look in the side slot (rare, by reading).
- DRAINED-FUEL-BACK-AFTER-A-REWIND: a valve opened in the first second of a scene that opens on a saved ship reads as already open, so a visit with nothing else is dropped. A background ship that goes on rails near the player drains on without an event, for 100 s at most.
- DRAIN-VALVE-VENTS-NOTHING-ON-A-REPLAY: the push of a drain valve has no engine event, so the Mission Profile likely shows that stretch as a coast.
- CRASHED-FLIGHT-LOST-BY-THE-NEXT-SHIP: opening a parachute, a rotor craft lifted only by an action group or a custom axis, and a drive key held since before the switch are not taken as the first change to the other ship, so the crashed flight waits for the next change or the end of the scene (by review).
- JUMP-RIGHT-AFTER-A-SPAWN-LOSES-THE-MINING: with the ore tank already full, a drill whose ground check still misses switches off again in such a jump.
- UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT: a warp of a single step makes no checkpoint (`ShouldSkipDuplicateWarpCheckpointEvent`); it mattered only for a moved ship.
- FALSE-MISSING-SCIENCE-ON-A-SECOND-COMMIT: a second commit whose recording completed a contract or a milestone could log the same kind of false line for money and reputation; no log shows one.
- REFLY-FIRST-PIECE-STAYS: when the split fails twice (a fault in the program), a piece with older history stays whole.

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

**Supply routes**

- ROUTE-SHIP-MOVES-WITH-A-PUSHED-PLANET-STATION: with several ships under way at once, the further ones still go with the station they left (visual, by reading).
- SEVERAL-MOON-STATIONS-DOCKED-WAIT: a ship on its way to the planet when a station on a steep orbit (20 degrees and more) is pushed is often drawn elsewhere between the planets at once, by up to 1.6 million km (13 of 16 computed pushes; with orbits of up to 5 degrees 58 of 256 ships).
- TURNED-APPROACH-NOT-LED-AT-A-LATER-DOCK: a flight that lands on a moon and docks in orbit round it turns its aim without the moon's uneven pace: nothing at the Mun, up to some 400 m at Minmus (by reading).
- MINER-BACK-AT-ITS-STATION-NOT-OFFERED: a miner that carried a docked rover, let a kerbal out and in again, mined and then left the rover behind loses what it mined. A flight that started docked and whose docked leg was cut when it was saved makes the depot pay for mined ore (design 19.4).
- MINER-ROUTE-HAS-NO-MINING-SECTION: fuels other than liquid fuel and oxidizer burned on the way out and made again below the launch amount are not counted.
- ROUTE-REFINED-CARGO-FRAME-RESIDUE: a route that starts at one of its own stops carries no slack for ore mined and refined after that start. No recording has that shape.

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

**Unit tests**

- FORGED-FLIGHT-TIMES-BY-ROUNDING: a dozen other made-up flights depend on the last digits for when they burn; the rule for all of them would move about ten flights and their tables.

---
