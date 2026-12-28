# Plan: what the design review of 2026-12-23 left for Vlad to decide

Status 2026-12-23: PAUSED by Vlad ("we need to pause this until we finish the implementation and
updating work in the other threads"). NOTHING below is approved. Every numbered item carries the mark
**NEEDS VLAD'S DECISION** and nothing of it is built, not even a small one, before he answers it.
Answered since: item 12 (2026-12-28, his own request, outside the review).

The review read every design doc against the code as a player would live it (main 141c21762), and each
finding was checked a second time by a reviewer who did not write it (main e771fcc79). It was asked for
by Vlad on 2026-12-22. The bugs it found are fixed and merged (section 8). What is left are rules: the
game does what was decided, and the question is whether the rule should change. The tracking entry is
todo DESIGN-REVIEW-2026-12-23; the ids below (S5-G1, X1-G2, ...) are the ones used there.

## 0. How to use this plan

1. Resume only when Vlad says so. Then compare each item with main first: line numbers and claims are
   from e771fcc79, and the routes, loop solver and multiplayer work went on after it. Drop or correct
   an item that is no longer true BEFORE he is asked about it.
2. Read each item against the design docs and his rulings once more. He rejected one proposal of this
   review because it broke a rule he had already given (section 8, "launch after a rewind").
3. Ask in plain gameplay words: the question first, two to four options, a recommendation. The first
   five items one by one, the small ones as a list.
4. Write his answer into the item: replace the mark with `YES`, `NO` or `CHANGED: ...`, the date and
   his words. A NO also goes into the owning design doc as a kept rule, so it is not filed again.
5. Build a YES as its own PR: a test that fails on the old code first, the rule in player words in the
   design doc that owns it, the user guide line, a lane where the change shows in the game. Items that
   share a function are built together (named in the item).

"Two opinions": 17 of the questions went to two separate reviewers who did not see the first
recommendation. Where they agree or differ is said in the item. Sizes are estimates: S up to a day of
agent work with tests, M several files with a lane, L a design of its own.

## 1. All items at a glance

| No. | Question for Vlad | Ids | Recommended | Size | Decision |
| --- | --- | --- | --- | --- | --- |
| 1 | Offer a cargo flight as a route at once, although its tanker could still be re-flown? | S5-G1 | Yes | S to M | **DECIDED 2026-12-27, built** |
| 2 | Does a time jump count as warp for drills, refineries and labs? | S2-G3 | Yes | S to M | **NEEDS VLAD'S DECISION** |
| 3 | Does a new loop fly one copy at a time instead of up to 20? | S9-G1 | Yes | S | **NEEDS VLAD'S DECISION** |
| 4 | Stand-ins only when a rewind makes them needed, with the kerbal's level on that date? | S4-G2, X1-G5 | Yes, both or neither | M | **NEEDS VLAD'S DECISION** |
| 5 | Does free route cargo stay in a ship that a rewind brings back? | X1-G2 | Yes, depot cargo is still taken out | S to M | **NEEDS VLAD'S DECISION** |
| 6 | Is a crash closed for Re-Fly once its dead kerbal has flown again? | X2-G1 | Yes | S to M | **NEEDS VLAD'S DECISION** |
| 7 | Is a lander whose spot is taken put down beside it instead of left out? | S2-G2 (second half) | Yes | M | **NEEDS VLAD'S DECISION** |
| 8 | Do base modules come back exactly where they stood? | S2-G2 | Yes, if both stood there | M to L | **NEEDS VLAD'S DECISION** |
| 9 | Does a loop keep the end it had when Loop was ticked? | S9-G2 | Yes | M | **NEEDS VLAD'S DECISION** |
| 10 | Is your own ship no longer listed as left behind after a station visit? | S5-G2 | Yes, both halves | M | **NEEDS VLAD'S DECISION** |
| 11 | Does "Docked" end when the joined ships leave together? | S11-G1 | Yes | M | **NEEDS VLAD'S DECISION** |
| 12 | Do replayed kerbals stand, walk and run? | S14-G2 | Yes, on the ground | M to L | **YES 2026-12-28: every animation, built** |
| 13 | Does a jump name the first alarm it passes? | X1-G4 | Yes, one line in the existing question | S to M | **NEEDS VLAD'S DECISION** |
| 14 | Do later alarms survive a rewind? | X1-G3 | Yes, those not tied to a ship | M | **NEEDS VLAD'S DECISION** |
| 15 | Does a route come back running if it was running? | S7-G2 | Yes | S | Re-Fly: **yes** (2026-12-27). Plain rewind: **NEEDS VLAD'S DECISION** |
| 16 | What does a closed tank mean to a route? | S8-G5 | Never taken from, may be filled | S | **NEEDS VLAD'S DECISION** |
| 17 | Say that Parsek is still off after a teleport and a Revert to Launch? | S6-G2 | Yes, one message | S | **NEEDS VLAD'S DECISION** |
| 18 to 32 | Fifteen small rules | section 5 | see there | mostly S | **NEEDS VLAD'S DECISION** |
| 33 | Fifteen wrong or unclear texts | section 6 | Correct all | S each | **NEEDS VLAD'S DECISION** |
| 34 | May a base built later take over a lost depot's route? | S7-G6 | Keep the game as it is | none | **NEEDS VLAD'S DECISION** |
| 35 | May a ship already flying at the install get a Re-Fly point? | N9 | Keep the game as it is | none | **NEEDS VLAD'S DECISION** |
| 36 | Correct four outdated lines of `CLAUDE.md`? | S15-D2, D3, D8 | Yes | S | **NEEDS VLAD'S DECISION** |
| 37 | Write "going back and forward changes nothing" as the main rule, with one automatic check? | section 7 | Yes | M | **NEEDS VLAD'S DECISION** |
| 38 | Show "held until (date)" for every ship held for a saved flight, also in the Tracking Station? | section 7 | Yes, the Tracking Station row is his choice | M | **NEEDS VLAD'S DECISION** |

## 2. Decide first: five rules that hurt normal play

Ranked by how much a normal player meets them.

### 1. Cargo flights that are not offered as a route (S5-G1)

**DECIDED 2026-12-27 19:45 and built** (todo ROUTE-NOT-OFFERED-OPEN-REFLY). Offered at once, but not as proposed below: only the
part from launch to the last undock is the supply run and closed to a Re-Fly while the route exists; the part after it stays
re-flyable. His words are in `../supply-routes-index.md` 5.4. The rest of this item is the text he was asked with.

- Today: dock, unload, undock, throw the tanker away is the usual cargo flight. The tanker could still
  be re-flown, so the flight counts as not finished and no route is offered until the player presses
  Seal. The Logistics window says "Not finished yet", not that Seal is the way out.
- Proposed rule: a cargo flight is offered as a route at once. While the route exists, that flight
  cannot be re-flown (his rule of 2026-11-18); deleting the route opens it again.
- Against: the Re-Fly of a crashed booster of the same launch closes too. One line in the Create Route
  window should say so.
- Must keep: no offer while a Re-Fly of that flight is running ("Finish the Re-Fly first") and none for
  a flight not saved yet. The 2026-11-18 block is read only when a Re-Fly STARTS.
- Two opinions: both offer it at once. One would seal the flight for good when the route is created.
- Code: `RouteCandidateFinder.Sweep` and `IsTreeFullySealed`, `RewindInvoker.Gate.cs`
  (`SlotOriginTreeHoldsRouteSource`), the two prompt sites `MergeDialog.Commit.cs` and
  `ParsekFlightMergeFlow.cs`. Design: logistics doc, the "fully sealed" line. Lanes that seal by hand
  (AST-3, LSD-5) must stay green.
- Smallest version without a rule change: the hover and the guide say "press Seal in STASH first".
- Size: S for the gate, M with the refusal, tests and lanes.

### 2. Time jumps make no ore, fuel or science (S2-G3)

**NEEDS VLAD'S DECISION** (his ruling of 2026-10-17 on ships that appear during a jump stays)

- Today: after `Warp to...` over 200 days, routes have delivered every run and ships on a collision
  course are lost, as in normal warp. Drills, refineries and labs made nothing.
- Proposed rule: skipping time counts as warping through it, for every ship that is really there.
  A ship that appears during the jump keeps its recorded end state with no production (2026-10-17).
  Real Spawn Control jumps stay as they are.
- Why: his rulings of 2026-12-16 (routes) and 2026-12-22 (crashes) already treat a jump as warp. No
  exploit, warping gives the same for free.
- Two opinions: both agree on ships that are there. Both would also let a ship that appears during the
  jump produce from that moment on. That half is WITHDRAWN (2026-12-23): it reverses his ruling of
  2026-10-17, which stays. Do not ask it.
- Code: mostly removal. `ConverterJumpPolicy.Apply`, called from `TimeJumpManager.cs` and
  `TimeJumpManager.Placement.cs`; `ApplyToSpawnSnapshot` stays. Stock catches the time up
  itself (`BaseConverter.GetDeltaTime`). Check a lab once in the game. Lanes LAB-1 and MINE-9 assert
  today's rule.
- If he keeps today's rule: correct the two guide sentences that promise warp behaviour.
- Size: S to M.

### 3. Ticking Loop launches up to 20 copies (S9-G1)

**NEEDS VLAD'S DECISION**

- Today: a new loop starts with a period of 10 s, which the cap of 20 turns into one launch every
  twentieth of the mission. Up to 20 copies fly at once, each with ghosts and map lines. The period cell
  is grey until Loop is ticked, so it cannot be set first. Missions that wait for a launch window
  already fly one copy per window.
- Proposed rule: a new loop flies one copy at a time and starts again when it ends. Type a shorter
  period for more. His cap of 20 stays, and loops already saved keep their period.
- Against: the busy launch site then needs one edit.
- Two opinions: both agree.
- Code: write the mission's length in the window's click (`CommitMissionLoopToggle`), not in
  `MissionStore.SetLoopEnabled`, so lanes that tick Loop from code keep their behaviour.
  `MissionLoopUnitBuilder.cs` (cadence), `ParsekConfig.cs` (start value).
- Size: S.

### 4. Free stand-ins without any rewind (S4-G2 and X1-G5)

**NEEDS VLAD'S DECISION** (do both halves or neither)

- Today: leave three kerbals on a station, never rewind, and Parsek still makes three free stand-ins,
  although hiring would cost real money. After a rewind, when one is needed, he is level 0: the pilot
  cannot hold a manoeuvre node and the engineer cannot repair.
- Proposed rule: a stand-in appears only while a saved flight still ahead takes a kerbal who would
  otherwise be home, and he has the level his kerbal had on that date.
- Against: careers that lean on the extra crew lose the unused ones. Stand-ins already seated or flown
  must stay. With the second half alone every crewed station would hand out free veterans.
- Two opinions: both agree.
- Traps: the borrowed level must be marked as borrowed, because the ledger's experience pass adds to the
  kerbal's own log; a stand-in who stays later (ruling 2026-12-22) falls back to his own level. Say what
  happens to stand-ins that exist in old saves.
- Code: `KerbalsModule.Roster.cs` (`ApplyToRoster`, `TryCreateGeneratedStandIn`), `KerbalsModule.HoldClock.cs`.
  Design: game actions doc 9.4, user guide "crew".
- Size: M.

### 5. A rewind empties tanks that routes had filled (X1-G2)

**NEEDS VLAD'S DECISION** (touches his ruling of 2026-10-07)

- Today: a route filled a ship, the ship flew to Duna, the player rewinds to before the delivery. When
  the ship comes back, the delivered fuel is taken out, down to zero, also what it had already burned.
  It can come back with a crew and empty tanks.
- Proposed rule: cargo from the Space Center or a mine stays in the ship. Only cargo from a depot is
  taken out, because the rewind gave it back to the depot, and one message says so.
- Why: the ruling's reason was that the rewind gives back cargo and money. Routes are free since
  2026-10-21, so for free cargo there is nothing to give back.
- Two opinions: both keep free cargo in the ship. One would also stop taking out depot cargo and let
  the depot pay for the run later, which makes a route delivery a committed event (much larger).
- Must keep: a run dated AFTER the ship is back is still taken out (the route flies it again), and a
  route that loads something on the way is not "free".
- Code: `ChainTipRouteCargo.cs` (`ComputeAdjustment`, `CaptureRetiredRouteCargo`), `RetiredRouteCargo.cs`
  (the row stores no origin kind today). The user guide says the opposite of today's rule. Since
  2026-12-23 the origin pays at each stop only for what lands (`RouteRunCargo`): re-read that first.
- Size: S to M.

## 3. Two bugs that wait for his word

### 6. A kerbal in two places after a Re-Fly (X2-G1)

**NEEDS VLAD'S DECISION** (completes his ruling of 2026-11-30)

- Today: a kerbal dies in a crash, respawns and flies again. The player re-flies the crash and saves
  him. He is now in two places, and the later ship comes back with an empty seat.
- Proposed rule: once a kerbal who died in that piece has flown a new saved flight, the crash can no
  longer be re-flown, and the greyed button names him ("Jeb has flown again since").
- Price to tell him: a player who always flies Jeb closes his older crewed crashes one by one, also in
  saves of today.
- Two opinions: both agree. Refusing only at the merge comes after an hour of flying.
- Code: one more claim kind in `SlotInteractionSeal.cs`, from committed crew rows after the separation
  and outside the slot's own branch; the crew arm of the committed-future scan exists.
- Size: S to M.

### 7. A lander whose spot is taken is not placed at all (S2-G2, second half)

**NEEDS VLAD'S DECISION** (touches his rulings of 2026-09-23 and 2026-10-01)

- Today: near the player, a lander that comes back to a taken spot is not placed and nothing says so.
  Its last recording starts at touchdown, so the walk back along its path has nowhere to go.
- Proposed rule: it lands beside the obstacle. A ship never goes missing because of a neighbour.
- Code: `VesselSpawner.EndOfRecording.cs` (the walkback and `SpawnAbandoned`). Build it together with item 8.
  At the Space Center and far from the player a spawn already moves to the nearest free ring of 15 m
  steps (flight recorder design 13.4); near the player it only walks back.
- Size: M.

## 4. Ten rules worth changing

### 8. Two base modules 6 m apart come back 15 m apart (S2-G2)

**NEEDS VLAD'S DECISION**

- Today: a vehicle is kept 15 m from the root part of every ship of another mission that is not loaded,
  and near the player its box plus 5 m must be free. The recorded layout of one flight is exempt.
- Proposed rule: a ship comes back on its exact spot if its neighbour stood there too the first time,
  otherwise beside the obstacle.
- Against: two modules that load that close can jump, so it needs a look in the game. Even with the
  proof the bare craft boxes must not cut into each other, else the side step. Docked modules are not
  affected.
- Two opinions: both agree.
- Code: `CoexistingTreeSiblingSpawn.cs` (limited to kerbals and placed parts, ruling 2026-09-29),
  `SpawnCollisionDetector.cs`, `ParsekKSC.cs` (`ComputeDeOverlappedLandedSpawn`). Size: M to L.

### 9. A looped mission grows when its ship flies again (S9-G2)

**NEEDS VLAD'S DECISION**

- Today: loop a Mun landing, fly the parked lander again 200 days later, and the loop is 200 days long
  with nothing to see in between.
- Proposed rule: a loop keeps the end it had when Loop was ticked. Tick it again to take in later flights.
- Against: a return flight wanted in the loop needs a second tick; one sentence in the Loop hover says so.
- Must keep: joining stays possible (todo REAIM-LATER-PIECE-TURN needs it), and loops saved before the
  change behave as today until ticked again.
- Two opinions: both agree.
- Code: one optional saved key (the loop's end), the mirror of the start floor supply routes have;
  `MissionLoopUnitBuilder.cs`, `Mission.cs`. Size: M.

### 10. Your own ship is listed as left behind (S5-G2)

**NEEDS VLAD'S DECISION**

- Today: after a station visit your own ship, left in orbit, stands under STASH as the piece you left
  behind, because KSP keeps the station active at the undock.
- Proposed rule: the ship you came with is your mission and is offered only if it crashed. A ship that
  was there before you docked is never offered. For two pieces of one launch today's rule stays.
- Trap: both halves or neither. The first alone lists the station after every visit and keeps every
  tanker flight open for a Re-Fly (since 2026-12-27 that no longer keeps it off the route list, item 1).
- Two opinions: both agree.
- Code: `RewindPointAuthor.cs` (`ResolveFocusSlotIndex`), `UnfinishedFlightClassifier.cs`. Size: M.

### 11. "Docked" swallows the whole trip (S11-G1)

**NEEDS VLAD'S DECISION**

- Today: lander and command ship dock in Kerbin orbit and fly to the Mun together. The Profile and the
  map show the trip as one section, "Docked".
- Proposed rule: Docked ends at the undock or at the first burn that leaves the place (transfer, return,
  escape, injection, deorbit, landing). A small orbit change by a tug stays inside Docked.
- Against: the title no longer says that two ships fly together; the hover can.
- Two opinions: both agree. No committed recording is cut again: split rule 4 does not read this grouping.
- Code: `MissionPhaseAnalyzer.Grouping.cs` (`ApplyDockMarks`, `BuildSubPhases`), `MapLineGroups.cs`. The
  Trim window greys docked rows and must still find them. Design: mission profile 3.1, map lines G7.
  Size: M.

### 12. Replayed kerbals glide in one pose (S14-G2)

**YES, 2026-12-28.** Vlad: "build all kerbal animations kits and use them as well as you can, so the kerbals
don't look just like T pose meshes everywhere, but have some animations for experiments, walking, running,
jumping, ladders, planting flags etc. and also other cases i might have missed". Built as todo
KERBAL-REPLAY-ANIMATIONS (design: flight recorder 4.16); it goes past the proposal below: a new event records what
he does, and ladders, water and floating move too.

- Proposed rule: on the ground a replayed kerbal stands, walks or runs, chosen from his speed. Ladders,
  water and floating keep today's pose. Nothing new is recorded, so old flights gain it too.
- Against: looks only. First take one picture of an EVA lane to see which pose they freeze in, and
  whether stock's clips survive on the ghost copy.
- Two opinions: both agree.
- Code: `GhostVisualBuilder.cs` (`CloneSkinnedMeshRenderers`); stock `KerbalEVA` drives the pose. Loops,
  overlapping copies and warp each need it. Size: M to L.

### 13. A time jump passes an alarm without a word (X1-G4)

**NEEDS VLAD'S DECISION**

- Proposed rule: one line in the existing question names the first alarm the jump passes. No stop at
  the alarm and no third button.
- Against: Real Spawn Control jumps and the Tracking Station's Warp to Spawn have no question, so they
  stay silent.
- Two opinions: both agree.
- Code: the three doors that build their warning from ship losses: `TimeJumpManager.ShipLosses.cs`,
  `WarpToTimeController.cs`, `MissionsWindowUI.Interact.cs`, `RecordingsTableUI.RewindColumns.cs`.
  Correct the guide line in the same change. Size: S to M.

### 14. Alarms set later are gone after a rewind (X1-G3)

**NEEDS VLAD'S DECISION**

- Proposed rule: alarms still ahead are carried over a rewind. F9 and Load stay as stock has them.
- Limit at first: an alarm tied to a ship that is gone for now is left out, because the ship comes back
  with a new id. The second step points it at the returned ship.
- Two opinions: both carry them over; one adds that a line in the question alone is the cheap version.
- Code: the stock `AlarmClockScenario` node; `RewindLauncher.cs` already edits the save it goes back to.
  Size: M.

### 15. A route comes back paused (S7-G2)

**DECIDED FOR A RE-FLY (owner, 2026-12-27: "yes", it comes back running if it was running). The plain rewind STILL NEEDS HIS DECISION.**

- Today: rewind to before a route was created and it returns on its date, paused, with "available again".
- Proposed rule: it returns running or paused, as the player left it, with the loop count started fresh
  at its creation date, and one message says which.
- Against: a depot now used for something else is drawn on without a new click.
- Two opinions: both agree.
- Code: `RouteRewindClassifier.ResetToFreshForMaterialize`, `RouteStore.MaterializeDueDormantRoutes`.
  Least fix: the message says "is back, paused. Activate it in Logistics." Size: S.

### 16. A closed tank (S8-G5)

**NEEDS VLAD'S DECISION**

- Today: close a depot's tank and the route says the depot is out of fuel while the tank is full.
- Proposed rule: never take from a closed tank, fill one as the game's own transfer does, and name the
  closed tank in the text.
- Against: a closed tank was meant as "hands off" in both directions (a builder's choice, not his ruling).
- Not put to the two reviewers.
- Code: `RouteOrchestrator.Delivery.cs` (`ShouldDeliverToResource`). Size: S.

### 17. Revert to Launch after a test teleport (S6-G2)

**NEEDS VLAD'S DECISION**

- Today: teleport a ship with the cheat menu from the pad, press Revert to Launch, and Parsek stays off.
  The next real flight is not recorded.
- Proposed rule: one message on that revert says Parsek is still off. Where Revert lands does not change.
- Against: only players who test with cheats meet it. Not put to the two reviewers.
- Code: `CheatTeleportTestMode.cs`, `OffTimelineMode.cs` (the quiet answer), stock's
  `OnRevertToLaunchFlightState`. Size: S.

## 5. Small rules

None is urgent. "His ruling" marks a row that would change one.

| No. | Id | Today | Recommended | Where, size | Decision |
| --- | --- | --- | --- | --- | --- |
| 18 | S1-G2 | Pressing `]` to a nearby station saves the flight for good, and Revert no longer undoes it. | Say it in the message already shown: "Flight saved to the timeline. Revert will no longer remove it." Do not take Revert away. | `ParsekFlightMergeFlow.cs`, S | **NEEDS VLAD'S DECISION** |
| 19 | S2-G4 | After a rewind, a ship recovered years later is missing in flight and on the map until that day and relays nothing. Only the Tracking Station still shows it. | It stays a ghost in every scene until the day it was removed, and relays. | `ParsekPlaybackPolicy.cs`, `GhostCommNet.cs`; the rule exists in `GhostMapPresence.SourceResolution.cs`, M | **NEEDS VLAD'S DECISION** |
| 20 | S4-G3 | A kerbal who flew one saved flight can never be fired; the text names an end date. | Correct the text. Change the rule only if he wants it (test a Re-Fly of that flight after he was let go). | `ReservationExplanation.cs`, `KerbalsModule.Queries.cs`, S | **NEEDS VLAD'S DECISION** |
| 21 | S5-G4 | When every piece ended well, the Stash button is gone before it can be pressed. | Correct the text, or remove Stash. Keeping the points until the next commit is M. | `RewindPointReaper.cs`, guide, S | **DECIDED 2026-12-26:** the row shows Fly instead of Stash; the points are kept no longer than before. Built, todo STASH-BUTTON-BECOMES-FLY |
| 22 | S5-G7 | During a Re-Fly, Switch To on the map does nothing and says nothing. | Grey the map entry with stock's own reason field (allowed by the stock-control ruling). | `MapFocusObjectOnSelectPatch.cs`, S | **NEEDS VLAD'S DECISION** |
| 23 | S8-G4 | A flight that only took fuel from a station becomes a route that drains the station for nothing. | New routes must end by delivering something, and no offer for a flight that only loaded. | `RouteAnalysisEngine.cs`; the trim plan accepts such an end today (`plan-route-loop-start-choice.md`), S | **NEEDS VLAD'S DECISION** |
| 24 | S8-G6 | Many dockings may push a station out of a route's limits; a push of 1.3 m/s passes the speed check and fails the distance check. His rulings of 2026-12-10 and 2026-12-12. | First show how far off it is (section 6). One limit of 2 m/s only after a flight that measures it. | `StationOrbitMatch.cs`; belongs to the routes work now, re-check against `plan-route-catch-up-hop.md`, S | **NEEDS VLAD'S DECISION** |
| 25 | S9-G3 | A mission with a launch window has a period field that can never be edited. | Make it mean "not more often than", or drop it from the docs. | `MissionsWindowUI.Loop.cs`, S | **NEEDS VLAD'S DECISION** |
| 26 | S9-G5 | Unticking a part of a loop also removes it from the Log and the Profile. His ruling of 2026-10-01. | Its reason (two copies of one mission) went on 2026-11-22. Keep it and say it in the hover, or let the box steer the loop alone. | `StructureListWindowUI.cs`, `MissionProfileLines.cs`, S | **NEEDS VLAD'S DECISION** |
| 27 | S10-G3 | A looped mission that docks posts "joined by" on every loop, wherever the player is. | Only while he watches that mission. Question 5 of `design-dock-event-graph.md` was never answered. | `ParsekPlaybackPolicy.cs`, S | **NEEDS VLAD'S DECISION** |
| 28 | S12-G2 | In Basic a new player cannot hide a mission's ghosts. | Words only, in the Settings hover: "Adds loops, the Recordings tab (ghosts on/off) and Real Spawn Control." | Settings window text, S | **NEEDS VLAD'S DECISION** |
| 29 | S15-G1 | A mission whose file is damaged disappears without a word. A rewind to before it then costs its ship. | One message when it is set aside, not at every load. | `ParsekScenario.TreeLoad.cs`, `InertRecordingTrees.cs`, S | **NEEDS VLAD'S DECISION** |
| 30 | X1-G6 | After a rewind nothing remembers the date the player came from. | Name today's date in the Rewind and Re-Fly questions. | with the Rewind question of section 6, S | **NEEDS VLAD'S DECISION** |
| 31 | X2-G4 | A pilot killed on the pad is alive again after the next rewind, even with permanent death. | A flight that cost a life is always kept. | `ParsekFlight.PadEvidence.cs`, S | **NEEDS VLAD'S DECISION** |
| 32 | S8-G2 (second half) | A linked route waits for its partner's success, so a partner held by a full or empty station blocks it. | Open question: wait for the partner's turn, not its success. The lost-end half is fixed. | `RouteDispatchEvaluator.cs` (`PartnerConstraintSatisfied`), S | **NEEDS VLAD'S DECISION** |

## 6. Texts to correct

### 33. Fifteen wrong or unclear texts

**NEEDS VLAD'S DECISION**: one Yes covers all of them, or he strikes single rows. None changes a rule.

| Id | Where | Today | Better |
| --- | --- | --- | --- |
| S13-G1 | Rewind and fast-forward buttons in flight | "Stop recording before rewinding", but nothing stops a recording | "Leave the flight first, then rewind" / "... then fast-forward" |
| S13-G2 | Rewind question | Does not say when and where you arrive, and warns of a loss that does not happen | "Go back to the launch of X on (date)? You arrive at the Space Center 15 seconds before it. This flight and the later ones fly again as ghosts, and ships that were not lost or recovered are real again when their flight ends. What you bought since then stays on the timeline and arrives on its date." |
| S2-G6 | Ghost ship's row, and the label over it in flight | "Ghosted -- spawns at UT=23948571" | "Ghost until Y3, D112, 04:20, then the real ship appears." The label without the second half |
| S4-G6 | Kerbals window, a kerbal who will be dismissed later | "Available", under the closed fold | "Dismissed on (date)", listed above the fold |
| S10-G2 | Greyed Watch button in a good orbit | "Your ship must be landed, on the pad, or in an orbit clear of the atmosphere" | The real cause, one sentence each: a manoeuvre or an alarm is too close, a docking, a crewed ship near in the air, the path is unknown |
| S7-G4 | Route with a moved station | "Put it back", without saying where | Add how far off it is, and the recorded orbit when the flight stored it |
| S5-G5 | Re-Fly column | Nothing explains why a crashed stage that earned something is missing | "A flight that earned anything after it stays as flown." |
| S5-G8 | Re-Fly texts | Slot, line, entry and flight all mean the same | "Flight" in the body texts. No button is renamed |
| S6-G3 | Teleport question in a Hard career | Points to a save the game will not let you load | Add, only when the setting is off, that quickloading must be allowed first |
| S9-G7 | Loop hovers | The old rule of several missions per flight | The rule as it is now: only across missions joined by a shared flight |
| S11-G4 | Burn hover in the Profile | "120 m/s spent ... so no delta-v" | Leave out the second half when a figure is shown |
| S11-G5 | Docking rows in the Profile | "own ship absorbed into the partner" | "Docked to (station)" |
| S12-G3 | Hide a mission in Logistics | "undo it in Logistics > Dismissed" | "Hides it; undo in Logistics > Hidden missions." |
| S12-G4 | Settings button | "Interface, ghosts and data - plus more in Advanced." | "Interface and ghosts - plus more in Advanced." |
| S12-G6 | Logistics button when red | No reason | "A supply route is broken. Open to see which one." Only when red |

Tests pin several of these: `MissionPresentationTests`, `FarWatchStep3Tests`, `FarWatchStep3ReviewTests`,
`MissionProfileFixtureTests`, `SettingsWindowTextTests`, `TooltipEchoBudgetTests`. The GUI inventory and the
user guide quote some and move with them.

## 7. To confirm, and the design direction

### 34. A lost depot's route and a base built later (S7-G6)

**NEEDS VLAD'S DECISION**. Recommended: keep the game as it is.

He said on 2026-12-13 that a lost depot is never replaced by a ship launched after the route was
recorded. In the game a new base on the same spot (within 100 m) takes the route over and a message names
it. The rule as spoken would also refuse a base the player rebuilt there (logistics doc 10.1).

### 35. A ship already flying when Parsek is installed (N9)

**NEEDS VLAD'S DECISION**. Recommended: keep the game as it is.

He said on 2026-12-18 that such a ship gets no rewind point on its first flight. In the game it gets no
Rewind and no Rewatch, but a stage that separates can still be re-flown.

### 36. Four outdated lines of `CLAUDE.md` (S15-D2, S15-D3, S15-D8)

**NEEDS VLAD'S DECISION**, because every session follows that file. If Yes: edit `.claude/CLAUDE.md`, copy it to
`AGENTS.md`, and refresh the two umbrella copies by hand.

1. Old: "`ModuleEngines.runningEffectName`/`directThrottleEffectName` not accessible at compile time - scan
   EFFECTS config instead". New: "`runningEffectName` / `directThrottleEffectName` are public fields of
   `ModuleEnginesFX`, not of its base `ModuleEngines`: cast first (`EngineFxBuilder`), and read a plain
   `ModuleEngines` part's effects from its config".
2. Old: "runs on a cold load, after every tree commit and right after a Re-Fly merge, never on F9 / revert."
   New: "runs on a cold load (F9 and the Load menu included), after every tree commit and right after a
   Re-Fly merge, never on a revert or a rewind load."
3. Old: "`ShowPreSwitchDecisionDialog` spawns the rapid-switch Merge / Discard dialog before stock map focus
   runs." New: "`ShowPreSwitchDecisionDialog` is the fallback Merge / Discard dialog of a map switch
   (auto-merge off, or a Re-Fly session or merge journal live); a player's switch is settled without it."
4. Old: "The map Switch-To Prefix shows `MergeDialog.ShowPreSwitchDecisionDialog` instead of arming in three
   cases:". New: "The map Switch-To Prefix settles the recording being left before arming
   (`TryAutoResolvePreSwitch`: Discard when nothing changed, else Merge, no question asked) in three cases:".

### 37. The main rule: going back and forward changes nothing

**NEEDS VLAD'S DECISION**

If the player rewinds and lets time run without doing anything, he should end with the same save. More
than ten findings are exceptions to that: route cargo (5), alarms (14), paused routes (15), later ships
missing in flight (19), and the fixed loop and contract bugs. Proposed: write it down as the main rule in
the flight recorder design, name the allowed exceptions, and let one lane compare a save before and after
such a round trip.

### 38. Ships held for a saved flight look lost

**NEEDS VLAD'S DECISION**

One shared answer, "held until (date)", in every place that says lost or gone today. The routes have it since
2026-12-23 (`SavedFlightHold.cs`); the mission rows and the Tracking Station do not. A Tracking Station row
would reverse his ruling of 2026-10-22, so that part is a question of its own.

Asked with item 37: a short "because" next to each ruling in the design docs, so it shows when its reason is
gone. Items 5 and 26 are rulings that outlived theirs.

## 8. Decided and done, do not ask again

- Launch after a rewind: stays as it is. Vlad, 2026-12-23: funds never go below zero by a purchase or a
  launch, and reserved money is never spendable, also when the timeline could repay it. With it fell: a
  building upgrade paid early from its own reserved money (S3-G4), giving back the price of a rolled-out
  rocket at a rewind (X2-G3), and production for a ship that appears during a time jump (item 2).
- Supply run to a nearly full station (S7-G1): a run fills each stop until it is full, counted when the ship
  arrives, and the origin pays at each stop only for what lands. PR 3557, routes design 6.5.
- Twenty bugs: PRs 3513, 3539, 3544. The docs that no longer matched: PR 3496.
- Written down as a limit, nothing to decide: a RAPIER's Spent mixes two engine modes (S11-G6, mission profile
  design 8.1).
- The "Open:" notes behind single fixed bugs (a hop of over 3 s in a rover drive, the crew names in the Missions
  window, ...) stay in the todo entry.
- Items 26, 28 and 34 were decided once already. They are asked again only because their reason has gone or the
  game does something else; a second No closes them.

## 9. Not checked

Everything here comes from reading the docs, the code and the decompiled game. Nothing of sections 2 to 7 was
flown. Multiplayer plans and the test system's own design docs were left out.
