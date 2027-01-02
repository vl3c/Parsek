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
- `done/todo-and-known-bugs-v15.md`: the 1.0.7 work (loops, routes, ships after a rewind, mods), 2026-12-26 on. Archived 2027-01-01. On the branch `multiplayer` it also holds that line's finished entries (1.1.0), archived 2026-12-27.

An entry that is only partly done stays here with what is left, and its full text is in the volume it names. Small cases left by finished entries are collected at the end, under LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26 and LEFTOVERS-OF-FINISHED-ENTRIES-2027-01-01.

On the branch `multiplayer` its own entries (MP-, RACE- and the few beside them) stand as one block after main's, before the leftovers. BUILT there means merged into that branch; what an entry still owes is in its text.

---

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

## ~~NEAR-CAMERA-50KM: the near camera followed a replayed ship up to 200 km from the player's own~~ [OWNER RULING 2027-01-01: "i think we can be conservative with always 50km and if i need a greater limit i will say so"; watch; BUILT 2027-01-01, unit tests; its re-timed lanes flown green 2027-01-02]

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

## ~~SECOND-PIECE-STARTS-BEFORE-ITS-SECTION: a probe or stage stands still for a moment on replays where its recording is cut as it leaves the air, then jumps on~~ [FOUND 2027-01-02, lane GS-8 red (`2027-01-02_0230`), not from PR #4279 which flew it; FIXED 2027-01-02 (1.0.7), unit tests; green in SGH-3 `2027-01-02_0530` and GS-8 `2027-01-02_0518`; OPEN, tiny: a ship of its own in a saved flight; recordings and replay, low]

- What happened: for up to one sampling gap (here 0.14 s, at most about 0.5 s) the first piece stood still at its last sample, since a ghost in the air is not drawn on past its samples, and then the second piece was drawn further on: 210 m at 1.5 km/s. Meanwhile the second piece counted as under way and was hidden as `coverage-retired` (`no-covering-section`), the line GS-8 is red on.
- Cause: when a probe recorded in the background leaves the air, its new section opens at the moment of the change (UT 162.76) but takes the sample before it along (`Boundary point seeded: ... ut=162.62`). The optimizer cut at 162.76 and put an interpolated sample there, but then rebuilt the flat list from the sections, which brought the 162.62 sample back, and `StampExplicitBoundsFromPayload` took it as the second piece's start. A piece of a ship that came off another is only drawn inside its sections.
- Older than this find: the green GS-8 `2026-12-26_0538` has the same hole of one or two frames (starts 162.46, section from 162.52).
- Fix, new cuts: both pieces get the sample on the cut in their sections, on the path between the samples around it (`RecordingOptimizer.MeetAtCut`). Where a flight is cut does not change, so no new split rule version.
- Fix, flights already saved, which are not changed: such a piece starts at its first section (`PlaybackTrajectoryBoundsResolver.TryGetGhostPlayablePayloadBounds`), and until then the first piece is moved on by its motion (`SeamCarry.StandsStillBeforeItsEnd`).
- Two of the 104 chain pairs in the committed fixtures have the hole: a dropped stage by 0.06 s and a ship of its own by 0.08 s.
- Left: a ship of its own (not one that came off another) in a flight saved before this is drawn twice for that moment, on one path, the second piece being right. New flights do not have it.
- Tests: `CutBeforeFirstSampleTests`, `CutInTheAirInGameTest` (category `SectionTailHole`).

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
- Found beside it: stock's type filters did not hide the orbit line of ANY ghost. `GhostOrbitLinePatch.PostfixCore` runs after stock's `OrbitRendererBase.LateUpdate` and switched the line on again. Fixed here for every ghost with a stock line (`map-filter` in its reason), and in main by #4272, which came in with the merge of 6ef6dd6761.
- The lines Parsek draws itself for the player's own ghosts ignored the type filters as well: fixed in main by #4272 (`GhostMapFilter`). Rivals have no such lines.
- Lane RACE-65: PARSEK-FAIL 2027-01-01_1928, the buttons lay on each other without a width because the bar was measured before KSP had laid it out. Fixed by measuring at every tick. PARSEK-FAIL 2027-01-01_2004, a button had its color only after a click; fixed. Green 2027-01-01_2030 (0c476fc1f2), and without the numbers 2027-01-01_2126 (5628ec3a2e).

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

## MP-STATISTICS-AND-RECORDS: two more tabs in the Space Race window, how many times and the best single one [owner request 2027-01-02, branch `multiplayer`; built (R9-02 what flights save, R9-03 what the running game notes, R9-04 trips, R9-05 the tabs, R9-06 the lanes) and merged 2027-01-02, PRs #4301, #4304, #4311; open: the gaps below]

- Should: design 7.13 "Statistics and Records" and the rulings of 2027-01-02 in its section 0. Every entry and its rule: `docs/dev/plans/multiplayer/r9-statistics-and-records.md`.
- Order: the counting first (R9-02 to R9-04), measured on a large save, then the tabs (R9-05), then a lane with two players (R9-06).
- Built in R9-02: the table of entries (`RaceCore/Stats/StatTable.cs`), the shared block `STATS`, the comparison, and the reading of the flights in small steps beside the sharing (`OwnStatsPass`).
- Built in R9-04: trips through docks, stages and kerbals (`RaceCore/Stats/ShipTrips.cs`), and with them the fastest landing, around by land, Mun and back, Mun and Minmus, Jool-5, worlds and anomalies in one trip; formation and launches at once.
- Built in R9-03: the watch over the flown ship (`FlightNoteWatch`, in a multiplayer game only), its notes in the save (`FLIGHT_NOTES`), 17 entries from them, and one ore map for all players of a new game (`RaceOreMap`). Its in-game test (category `RaceStats`), its notes and its cost a tick are in RACE-54 (R9-06, green `2027-01-02_0619`). Open: a flight with every instrument aboard.
- Built in R9-05: the tabs (`UI/SpaceRaceTable.cs`, `UI/SpaceRaceText.Stats.cs`, `UI/SpaceRaceWindowUI.Table.cs`), one look for all five, and `Final score` / `Current score` on Ranking alone. The 37 sample boards were looked through in the game's own pictures (GUI-4 `2027-01-02_0734`), and the window tests of RACE-9 and RACE-10 are green.
- ~~The numbers of a flight could reach the rivals up to a minute after it (RACE-13b red, `2027-01-02_0325`).~~ They go out within a second of being counted, and `RaceCommand action=sync` waits for them.
- Built in R9-06: the pair RACE-66a/b, two players with flown careers on two KSP copies. The harness works 15 entries out again from the shared flights (`harness/lib/racestats.py`) and holds both players' numbers and both boards against them. Its first flight was red by the lane itself, the second is green (`autotest-status/2027-01-02-statistics-counting.md`).
- Known gaps, each with its reason in the plan, section 4a:
  - A hop shorter than 0.5 s in air, or 3 s below 100 m on a world without air, is not seen: two landings or drives around it are one.
  - A dropped stage that the player flies again with a Re-Fly and crashes is not counted as a crashed ship.
  - A crew that another ship, launched later, brings home ends the trip of that ship, not of the one they left with: no recording says who is aboard.
  - Time at an old station counts: a trip that docks there begins with the station's launch.
  - Flights from before R9-03 have no notes, so no number in the entries that need them, and games from before it have no "richest ore spot".
  - A piece without a probe core that was undocked on the way does not break "in one piece".
  - No fixture has a formation or a landing on the Mun with the way home, so those are tested on flights made by hand only.
  - Telling the ships apart is one step of about 10 ms at 1,000 flights, once after each change. Measure on the owner's career; if it shows, `VesselIdentity.Resolve` needs steps.
  - Not measured in the game yet: the first reading of a large career.

## ~~MP-RIVALS-BY-MAIN-9090: what main learned up to 2027-01-02 is drawn for rivals too~~ [BUILT 2027-01-02, branch `mp/main-into-mp-0102`, before any player had it]

Main up to 90901a823c (#4309) is in `multiplayer`. What a rival's game needed of its own:
- **A ship that leaves the Sun** (main's ESCAPE-END-SHIP-NOT-SHOWN-WHILE-IT-WAITS) stays on its open path between two pieces of its flight (`RivalPauses.LeavesTheSun`). It was gone for the whole time between.
- **Sunk Works Maritime**: a shared craft says how a boat hull is shaped and how a supercavitator's bubble looks. The mod has no upper limit for a hull's width and depth, and stock takes the mod's own limits from a saved craft too, so a rival's hull is built from the sizes the mod saves alone, each with a most of its own (`RacePayloadLimits.MayShapeHull`).
- Diving gear and magnet boots need nothing: what a kerbal carries is shared, and the rest is the part's config.
- **A ship that waits where two of its recordings meet** (main's LOOPED-SHIP-DRAWN-TWICE-IN-A-WAIT, #4265) is drawn by the later
  recording alone. Its owner's game still told both, so a rival saw it twice at one place: 65 of the 589 cases of `LaunchListTests`,
  all with stations of Mun or Minmus. What is told now asks the same rule (`LaunchStretchReader.TrySampleUT`). The race folders
  `friend-mun-station-loop` and `rival-pushed-station-loop` are written again for it, twelve waits fewer in each.

---

## ~~MP-RIVALS-BY-MAIN-6EF6: what main's loops and routes learned between 2026-12-31 and 2027-01-01 is drawn for rivals too~~ [BUILT 2027-01-02, branch `mp/main-into-mp-0101`, before any player had it]

Main up to 6ef6dd6761 (#4272) is in `multiplayer`. Found with the computed flights (`LaunchListTests`), which compare the place of
each ship in a rival's game with the one in its owner's, and mended in the merge:
- A launch to another planet, or one whose times are searched for, slides over to its station before the dock (`StationArriveSlide`). A rival's game moves it by the same rule (`Core/StationWayIn.cs`), told by `wayIn` in the `BESIDE` row.
- A ship that leaves a station goes on with that over its next recordings (`StationLeaveCoast.GoesOn`), and is told so.
- A burn or an approach flown beside a station was drawn on a coast's curve between two samples, 3 m off at Tylo. What is told beside a station now says what the ship did there (`RivalFlight.AddBeside`).
- **Found in main's own code, mended here too:** a ship that waits near its station (`StationLeaveCoast.TryCircleAside`) and whose recording ends exactly where its clock stands was taken for one that had waited, and its last seconds were placed up to 27 km off. It is still on the way there (`EndsAtTheStand`). Main has the same lines since.

---
- Lanes green 2027-01-02 on 45ee4cab78: RACE-46 (`2027-01-02_0009`), RACE-53 (`_0014`), RACE-10 (`_0018`), RACE-65 (`_0021`), RACE-64 (`_0023`), RACE-63 (`_0028`).
- The race folder `rival-led-in-route` of RACE-59 is written again: by main's new rule its second ship follows the station's path over its last 17 minutes in steps of 20 s, where it turned twice before.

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
multiplayer game. Since 2026-12-27 in tabs (R7-06 to R7-08, branch `mp/r7-06-ranking-timeline`; two more on 2027-01-02, MP-STATISTICS-AND-RECORDS): Ranking, Timeline with the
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
one and is told so: `Ana joined at the same moment and has KSC C. Yours is now KSC B, from the
next scene on.` The names are those of the join page (KSC A to KSC D since 2027-01-02; before, space center 1 to 4). Once he has launched both stay, and each is told once.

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
