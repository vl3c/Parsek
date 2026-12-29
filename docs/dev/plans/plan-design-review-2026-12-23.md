# Plan: what the design review of 2026-12-23 left for Vlad to decide

Status 2026-12-29: RESUMED by Vlad ("update this and tell me the bulletpoints that i should consider"). All 38
items were compared again with main c0fbd8c63e, his rulings since 2026-12-23 and the todo. A first list went to him the
same day (16:37 his time). On his word ("make sure to check the design documents but also the code with Opus agents in
case there are discrepancies") six more agents then compared the design docs with the code, area by area; what they
corrected here is marked "second check". NOTHING marked **NEEDS VLAD'S DECISION** is approved, and nothing of it is built
before he answers it.

The review read every design doc against the code as a player would live it (main 141c21762), and each finding was
checked a second time by a reviewer who did not write it (main e771fcc79). It was asked for by Vlad on 2026-12-22.
The bugs it found are fixed and merged (section 8). The tracking entry is todo DESIGN-REVIEW-2026-12-23; the ids
below (S5-G1, X1-G2, ...) are the ones used there.

## 0. How to use this plan

1. Read each item against the design docs, his rulings and the code of that day once more before building it. He
   rejected one proposal of this review because it broke a rule he had already given (section 8).
2. Write his answer into the item: replace the mark with `YES`, `NO` or `CHANGED: ...`, the date and his words. A
   NO also goes into the owning design doc as a kept rule, so it is not filed again.
3. Build a YES as its own PR: a test that fails on the old code first, the rule in player words in the design doc
   that owns it, the user guide line, a lane where the change shows in the game. Items that share a function are
   built together (named in the item).

"Two opinions" (2026-12-23): two separate reviewers answered the question without seeing the first recommendation.
Sizes are estimates: S up to a day of agent work with tests, M several files with a lane, L a design of its own.

## 1. All items at a glance

17 items need his answer, 2 are faults, 6 are texts, 3 stay as they are unless he objects, 10 are settled. "List" is
the place in the message of 2026-12-29 16:37 ("fix": he was told it would be fixed without a question; for 7, 10, 11 and 23
the second check showed that it is his choice after all).

| No. | List | Question or topic | Ids | Recommended | Size | State |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | | Offer a cargo flight as a route at once? | S5-G1 | | | DECIDED 2026-12-27, built |
| 2 | keep | Does a time jump count as warp for drills, refineries and labs? | S2-G3 | Keep: no | | Follows the design; he may object |
| 3 | | Does a new loop fly one copy at a time? | S9-G1 | | | DECIDED 2026-12-25, built 2026-12-27 |
| 4 | 4 | Stand-ins only when a rewind makes them needed, with the kerbal's level on that date? | S4-G2, X1-G5 | Yes, both | M | **NEEDS VLAD'S DECISION** |
| 5 | 3 | Does free route cargo stay in a ship that a rewind brings back? | X1-G2 | Yes, depot cargo is still taken out | S to M | **NEEDS VLAD'S DECISION** |
| 6 | 7 | Is a crash closed for Re-Fly once its dead kerbal has flown again? | X2-G1 | Yes | S to M | **NEEDS VLAD'S DECISION** (the price; the rule follows 2026-11-30) |
| 7 | fix | Is a lander whose spot is taken put down beside it instead of left out? | S2-G2 (second half) | Yes, with 8 | M | **NEEDS VLAD'S DECISION** (replaces 2026-09-23) |
| 8 | 5 | Do base modules come back exactly where they stood? | S2-G2 | Yes, if the neighbour has not moved | S to M | **NEEDS VLAD'S DECISION** |
| 9 | 8 | Does a loop keep the end it had when Loop was ticked? | S9-G2 | Yes | M | **NEEDS VLAD'S DECISION** |
| 10 | fix | Is a ship no longer listed as unfinished because it undocked from a station? | S5-G2 | Yes | M | **NEEDS VLAD'S DECISION** |
| 11 | fix | Does "Docked" end when the joined ships leave together? | S11-G1 | Yes | M | **NEEDS VLAD'S DECISION** |
| 12 | | Do replayed kerbals stand, walk and run? | S14-G2 | | | DECIDED 2026-12-28, built |
| 13 | 9 | Does a jump name the first alarm it passes? | X1-G4 | Yes, one line in the existing question | S to M | **NEEDS VLAD'S DECISION** |
| 14 | 2 | Do later alarms come back after a rewind? | X1-G3 | Yes, each on the day it was set | M | **NEEDS VLAD'S DECISION** |
| 15 | 1 | Does a route come back running after a plain rewind, a revert or a quickload too? | S7-G2 | Yes | S | Re-Fly: yes, 2026-12-27, built. Plain rewind: **NEEDS VLAD'S DECISION** |
| 16 | 10 | What does a closed tank mean to a route? | S8-G5 | Never taken from, may be filled | S | **NEEDS VLAD'S DECISION** |
| 17 | texts | Parsek stays off after a teleport and a Revert to Launch | S6-G2 | One message | S | TEXT, item 33 |
| 18 | texts | `]` saves the flight for good | S1-G2 | Say it in the message | S | TEXT, item 33 |
| 19 | fix | A ship recovered later is missing until that day | S2-G4 | It stays a ghost until then | M | FAULT |
| 20 | 11 | May a kerbal who flew be fired? | S4-G3 | Yes, once home and not needed later | S | **NEEDS VLAD'S DECISION** |
| 21 | | Stash | S5-G4 | | | DECIDED 2026-12-26, built |
| 22 | fix | Switch To during a Re-Fly says nothing | S5-G7 | Grey it with the reason | S | FAULT |
| 23 | fix | Is a flight that only took cargo still offered as a route? | S8-G4 | No | S | **NEEDS VLAD'S DECISION** |
| 24 | 12 | How far may a station drift before its routes stop? | S8-G6 | One limit, 2 m/s (about 2.5 km in low orbit) | S | **NEEDS VLAD'S DECISION** |
| 25 | | The period field of a loop with a launch window | S9-G3 | | | SETTLED, a docs line |
| 26 | | Unticking also removes from Log and Profile | S9-G5 | | | SETTLED 2026-10-01, a hover in item 33 |
| 27 | 13 | "Joined by" message on every loop | S10-G3 | Only while he watches that ship | S | **NEEDS VLAD'S DECISION** |
| 28 | | Hiding a mission's ghosts in Basic | S12-G2 | | | SETTLED, a hover in item 33 |
| 29 | texts | A mission with a damaged file disappears silently | S15-G1 | Count it in the message that exists | S | TEXT, item 33 |
| 30 | texts | The date the player came from | X1-G6 | Name it in the two questions | S | TEXT, item 33 |
| 31 | | A pilot killed on the pad is alive after a rewind | X2-G4 | | | ANSWERED NO 2026-12-27 |
| 32 | keep | A linked route waits for its partner | S8-G2 (second half) | Keep | | Follows the design; he may object |
| 33 | texts | Wrong or unclear texts | section 4 | Correct all | S each | TEXT |
| 34 | keep | May a base built later take over a lost depot's route? | S7-G6 | Keep: yes | | His words of 2026-12-13 say no; he may object |
| 35 | | A ship already flying at the install | N9 | | | SETTLED |
| 36 | texts | Five outdated lines of `CLAUDE.md` | S15-D2, D3, D8 | Correct them | S | TEXT |
| 37 | | "Going back and forward changes nothing" as the main rule | | | S + M | SETTLED (the check exists); work left in section 6 |
| 38 | 6 | Is a ship that waits for a saved flight shown in the Tracking Station, in orbit and landed? | | Yes, as a ghost | M | **NEEDS VLAD'S DECISION** (replaces 2026-10-22) |

Items 5, 14, 15 and 19 are one idea: what ran, stood or was set before a rewind comes back on its date.

## 2. Needs his decision

### 4. Free stand-ins without any rewind (S4-G2 and X1-G5)

**NEEDS VLAD'S DECISION** (two halves; the level half can be built alone)

- Today: leave three kerbals on a station, never rewind, and Parsek still makes three free stand-ins, although
  hiring would cost real money. A stand-in who is left aboard a ship gets a stand-in of his own (since 2026-12-23).
  After a rewind, when one is needed, he is level 0: the pilot cannot hold prograde or a manoeuvre node, the
  engineer cannot repair.
- Proposed rule: a stand-in appears only while a saved flight still ahead takes a kerbal who would otherwise be
  home, and he has the level his kerbal had on that date.
- This CHANGES a written rule: game actions design 9.4 says "0 XP (level 0), as with any new kerbal" and "Free",
  because "the reservation is a Parsek artifact, not a player choice". A kerbal the player parks on a station
  without a rewind is his choice. His own reason against stand-ins for tourists (2026-10-24), rescued kerbals
  (2026-11-30) and kerbals not hired yet was "a free hired kerbal". No dated ruling of his on either half.
- Against: careers that lean on the extra crew lose the unused ones; one can say a rookie is a fair price for using
  the same days twice. Stand-ins already seated or flown must stay. Without a rewind a level must never be given,
  or every crewed station hands out veterans.
- For it: without any rewind a stand-in the player has trained is greyed out for good the day the original comes home.
- With "still ahead" an unused stand-in leaves when that saved flight launches: its crew is then away, as in stock.
- Two opinions: both agree on both halves.
- Traps: the borrowed level must be marked as borrowed, because the ledger's experience pass adds to the kerbal's
  own log. A stand-in who flew is greyed out once the original is home (rulings 2026-12-22 and 12-23) and fills in
  again only after another rewind, so the lent level ends with the flight he covers. Say what happens to stand-ins
  that exist in old saves.
- Code: `KerbalsModule.Roster.cs` (`ApplyToRoster`, `TryCreateGeneratedStandIn`), `KerbalsModule.HoldClock.cs`,
  `KerbalsModule.Walk.cs`. Design: game actions doc 9.3 (row
  STRANDED), 9.4, 9.11, 9.13 and the table at its top; user guide "crew" (line 138) and 394, 474, 486. Size: M (level half
  S to M).

### 5. A rewind empties tanks that routes had filled (X1-G2)

**NEEDS VLAD'S DECISION** (touches his ruling of 2026-10-07)

- Today: a route filled a ship, the ship flew to Duna, the player rewinds to before the delivery. When the ship
  comes back, the delivered fuel is taken out, down to zero, also what it had already burned. It can come back with
  a crew and empty tanks. Nothing tells the player. Stored parts a route brought stay aboard.
- Proposed rule: cargo from the Space Center or a mine stays in the ship. Only cargo from a depot is taken out,
  because the rewind gave it back to the depot, and one message says so.
- Why: the ruling's reason was that the rewind gives back cargo and money. Routes are free since 2026-10-21, so for
  free cargo there is nothing to give back.
- Two opinions: both keep free cargo in the ship. One would also stop taking out depot cargo and let the depot pay
  for the run later, which makes a route delivery a committed event (much larger).
- For it: logistics design 10.6.1 already accepts "Route cargo that a committed flight later used becomes free after a
  rewind behind the delivery. It is the same kind of free cargo a Space Center route already gives".
- Against: the next line there (owner rulings 2026-10-21, "Consequences accepted") kept the taking out on purpose,
  "because they protect committed recordings, not route money". A yes changes that line.
- Not given twice (second check, by reading): a run flown again while the ship is still a ghost is held and used up
  (`RouteEndpointResolver.IsHeldForSavedFlight`, `HoldDeliveryForSavedFlight`). The one double case is a recording whose tail
  was trimmed: the ship comes back earlier than its snapshot was taken. So a run dated AFTER the recording's CURRENT end is
  still taken out. A row whose route is gone, and a route that loads something on the way, count as not free. Prove both in
  tests.
- Code: `ChainTipRouteCargo.cs` (`ComputeAdjustment`, `CaptureRetiredRouteCargo`), `RetiredRouteCargo.cs` (the row
  stores no origin kind today). Since 2026-12-23 the origin pays at each stop only for what lands (`RouteRunCargo`):
  read that first. The user guide does not say that tanks are emptied. Size: S to M.

### 6. A kerbal in two places after a Re-Fly (X2-G1)

**NEEDS VLAD'S DECISION** on the price; the rule completes his ruling of 2026-11-30 (rewind design 1.8)

- Today: a kerbal dies in a crash, respawns and flies again. The player re-flies the crash and saves him. He is now
  in two places, and the later ship comes back with an empty seat. By reading, the same can happen to a kerbal a
  crew mod took out of a ship alive (possible since 2026-12-28).
- Proposed rule: once a kerbal who was aboard at the separation has flown a later saved flight outside that piece's
  own branch, the piece can no longer be re-flown. Like every sealed flight it leaves the list; naming the kerbal on a
  greyed button would be extra work and unlike the other seals.
- Why: "if I interact with a mission vessel or kerbal [...] they're fate is sealed on the timeline" (2026-11-30).
  Rule 1 of 1.8 lists contacts only, not "flies again"; game actions design 9.1 says no kerbal exists twice.
- Price: with respawn on, a crewed crash closes as soon as its pilot flies again, also in saves of today.
- Two opinions: both agree. Refusing only at the merge comes after an hour of flying.
- User guide 106 ("A flight whose only losses were crew or reputation stays re-flyable") changes with a yes.
- PR 3984 (2026-12-28) fixed another case: the crew of the mission's OTHER ships stays alive during a Re-Fly.
- Code: one more claim kind in `SlotInteractionSeal.cs`; keep it computed, not written into the save, at first.
  Size: S to M.

### 7. A lander whose spot is taken is not placed (S2-G2, second half)

**NEEDS VLAD'S DECISION**, one question with item 8 (it replaces his ruling of 2026-09-23 for landers)

- Today: near the player, a lander that comes back to a taken spot is not placed until the next scene load, and
  nothing says so: its last recording starts at touchdown, so the walk back along its path has nowhere to go. Since
  2026-12-29 (PR 4061) one that stood ON the other ship comes back on it.
- Proposed rule: it is put down beside the obstacle.
- For it: "Every ship a flight left behind comes back at the end of that flight" (flight recorder design, "What a rewind
  changes", owner rulings 2026-10-22 and 10-24); the user guide promises it too (line 350).
- Against: "an exhausted walkback abandons the spawn" is his ruling of 2026-09-23 (design 13.7: "For a lander this is the
  usual outcome, not a rare one"), and the text written after his word of 2026-12-28 keeps it. The ruling of 2026-10-01 that
  nothing disappears silently covers only ships a later flight uses.
- Fix: when the walk back finds nothing and the ship stood still at its end, use the 15 m side step that already works far
  from the player and at the Space Center (13.4). Near the player that side step does not see loaded ships, so each new
  spot must also pass the box check.
- Code: `VesselSpawner.EndOfRecording.cs` (the walkback and `SpawnAbandoned`). User guide 534. Size: M.

### 8. Two base modules 6 m apart come back 15 m apart (S2-G2)

**NEEDS VLAD'S DECISION**

- Today: a vehicle that ends within 15 m of a ship of another mission is put aside, or near the player walked back
  when its box plus 5 m is not free. The recorded layout of one flight is exempt, and since 2026-12-29 (PR 4061) a
  ship that touched the one it stood on.
- Proposed rule: a ship that stood beside another one comes back on its exact spot, if that ship is still there and
  has not moved; otherwise beside the obstacle, as today.
- Why: his ruling of 2026-12-28 for a ship standing on another: "just like stock does when it loads a saved game".
- Must keep: two deliveries to one spot stay apart (the later one was not there the first time).
- Against: works only for flights recorded after the change. Two modules that load that close can jump, so it needs
  a look in the game, and the bare craft boxes must not cut into each other.
- Two opinions: both agree. Build it together with item 7.
- For the build (second check): the note already lists near ships, but only when one touches. It names real ships that stood
  there at the flight's end, and that is what keeps two deliveries apart. Two ships that come back in one jump come in the
  order of commit, so the rule must ask the note of the ship in the way too. Near notes hold no part states (an arm opened
  since then is not seen). Cap their number.
- Code: `StandingShipCapture.cs` (`Capture`), `CoexistingTreeSiblingSpawn.cs` (`ClassifyStoodOnShip`,
  `ClassifyTouchedShips`), `ParsekKSC.cs`. Design: flight recorder 4.11, 13.4, 13.7. Size: S to M.

### 9. A looped mission grows when its ship flies again (S9-G2)

**NEEDS VLAD'S DECISION**

- Today: loop a Mun landing, fly the parked lander again 200 days later, and the loop is 200 days long; since 1.0.7
  a ship leaves only once in that time. The lander is drawn standing there (2026-12-29). Up to its first
  separation or docking the new flight has no box of its own, so that part cannot be taken out; what comes after has a
  box under "Continuation".
- Proposed rule: a loop keeps the end it had when Loop was ticked. Tick it again to take in later flights.
- Against: a return flight wanted in the loop needs a second tick; one sentence in the Loop hover says so. His words of
  2026-12-26 11:11 (rules file, "The ship is always drawn") take a loop with a later flight in it for granted: "up to the
  start of its next recording". That then holds only for loops ticked after the later flight.
- For it: the rules file calls what a later Fly adds "the player's own pushes", not part of the flight a loop repeats.
- Not part of the question: the WAIT between two saved flights is read as ruled (route-and-loop-rules.md `long-wait`:
  "Landed and idle: about 10 seconds, once per stop", one lap in orbit) and not built there; see section 7.
- Must keep: joining stays possible (todo REAIM-LATER-PIECE-TURN needs it), and loops saved before the change behave
  as today until ticked again.
- Two opinions: both agree.
- Code: one optional saved key (the loop's end), the mirror of the start floor supply routes have;
  `MissionLoopUnitBuilder.cs`, `Mission.cs`. Design: missions doc 10.5, 14.1. Size: M.

### 10. A station visit leaves an unfinished flight (S5-G2)

**NEEDS VLAD'S DECISION** (the design says both)

- Today: after a station visit your own ship, left in orbit, stands under Unfinished Flights as the piece you left
  behind, or the station does, whichever KSP does not keep active at the undock. Both are seen in committed saves. Since
  2026-12-27 such an entry no longer keeps a flight off the route list.
- Proposed rule: after two ships that came up on different launches undock, neither is listed for staying in orbit, only for
  crashing, still falling, or a landing Parsek only predicted. For two pieces of one launch today's rule stays.
- For it: rewind design 1.3, "routine dockings, and safe returns are excluded by default".
- Against: rewind design 11, "The Seal button is the design's answer. Do not re-introduce voluntary-action heuristics", and
  the research note behind it: "the player Seals it. One-click cleanup. Acceptable per user direction." Lost with a yes:
  going back to the moment a satellite is let go that came up on another launch than its carrier. The satellite itself is a
  real ship either way.
- For the build: a station built from several launches shares one with the tug that brought its last module; use the root
  part's launch of each half.
- Two opinions: both agree with the rule.
- Code: `RewindPointAuthor.cs` (`ResolveFocusSlotIndex`), `UnfinishedFlightClassifier.cs`. Design 1.1, 1.3, 2.3, 4.5,
  6.19, 7.31, 11; user guide 106. Size: M.

### 11. "Docked" swallows the whole trip (S11-G1)

**NEEDS VLAD'S DECISION** (a reading of his section rule, not a clear breach of it)

- Today: lander and command ship dock in Kerbin orbit and fly to the Mun together. The Profile shows the trip as one
  section, "Docked", up to the undock; the map cuts it only at each change of body.
- Proposed rule: Docked ends at the undock or at the next section the flight would have without the dock (a burn that
  leaves, a capture, a new body, a landing). A dock made during a transfer is an event of that transfer. A small orbit
  change by a tug stays inside Docked. A docked stay in orbit gets its full ellipse on the map.
- For it: mission profile design 4.8.3, "The maneuver that takes you out of a stay opens the next leg", and his words in
  4.10. Against: the same 4.8.3 names docked as a stay of its own, and the title no longer says that two ships fly
  together; the hover can.
- Two opinions: both agree (on the narrower wording "at the first burn that leaves the place").
- No saved recording is cut again: the split rules and the loop timing do not read this grouping. The Trim window has its
  own docked rows.
- Careful: the `MapLineGroups` and `MissionPhaseAnalyzer` tests pin today's shape; `RewatchJumpRows.cs` treats a Docked
  section as an arrival with a 30 s lead, keep that.
- Code: `MissionPhaseAnalyzer.Grouping.cs` (`ApplyDockMarks`), `MissionProfileBuilder.Rows.cs`, `MapLineGroups.cs`.
  Design: mission profile 3.1, 4.3, 4.5; map lines G7. Size: M.

### 13. A time jump passes an alarm without a word (X1-G4)

**NEEDS VLAD'S DECISION**

- Today: FF, a mission's "Warp to..." and Warp to time jump over an alarm; it rings after the jump. The user guide
  says so since 2026-12-23 (line 355).
- Proposed rule: one line in the existing question names the first alarm the jump passes, the game's own or one of
  Kerbal Alarm Clock. No stop at the alarm and no third button.
- Against: Real Spawn Control jumps and the Tracking Station's Warp to Spawn have no question, and a Warp to time that
  rewinds first knows nothing about the world it lands in, so these stay silent.
- After a long jump several alarms ring at once: name the first and say how many more.
- Two opinions: both agree.
- Code: the three doors that build their warning from ship losses: `TimeJumpManager.ShipLosses.cs`,
  `WarpToTimeController.cs`, `MissionsWindowUI.Interact.cs`, `RecordingsTableUI.RewindColumns.cs`; stock has
  `AlarmClockScenario.GetNextAlarm`. Size: S for the game's own alarms, M with Kerbal Alarm Clock.

### 14. Alarms set later are gone after a rewind (X1-G3)

**NEEDS VLAD'S DECISION**

- Today: after a Rewind, Warp back or Re-Fly the alarm list is the one of the old save. Alarms set later are gone
  for good, although the ship they were set for returns on its day with its planned manoeuvre.
- Proposed rule: after a rewind an alarm comes back on the day it was set, as maps and discoveries do (ruling
  2026-12-23, game actions design 3.16), and rings again on its date, as one set before that day does. One the player
  deleted before it rang does not come back. An alarm tied to a ship waits for that ship and is pointed at it when it
  returns. F9 and Load stay as stock has them.
- Against: `ModProgressKeeper` only adds, so a deletion has to be remembered too. Kerbal Alarm Clock keeps its own
  list: a second step.
- For the build (second check): the game saves no "set on" date, so Parsek must note it (`GameEvents.onAlarmAdded`, not
  raised on a load); alarms set before the change get the day they are first seen (3.16 has that rule). An edit in the
  game's window is a delete and an add of the same id and must not read as a deletion; "delete when done" also leaves
  through the delete. The game ties an alarm to the ship's craft number, not to the launch: keep the launch id too, and set
  the new number before the ship loads, or a manoeuvre alarm loses its node.
- Two opinions (on the older wording, "alarms are carried over the rewind"): both keep them; one adds that a line in
  the question alone is the cheap version.
- Code: the stock `AlarmClockScenario` node; `RewindLauncher.cs` already edits the save it goes back to. Size: M.

### 15. A route comes back paused after a plain rewind (S7-G2)

**DECIDED FOR A RE-FLY (owner, 2026-12-27: "yes", it comes back running if it was running). The plain rewind STILL
NEEDS VLAD'S DECISION.**

- Today: go back to before a route was created (a plain rewind, a revert or a quickload) and it returns on its date,
  paused. The message says "available again and paused". A route made before that date comes back as it was in the save of
  that date.
- Proposed rule: the same as after a Re-Fly: running or paused, as the player left it.
- Against: a depot now used for something else is drawn on without a new click.
- Two opinions: both agree.
- Code: `RouteRewindClassifier.ReconcileStoreAtRewind` (`runningRoutesRunWhenBack`), `RouteLoadReconcile.cs`,
  `RouteStore.MaterializeDueDormantRoutes`. Design: logistics 10.6. Size: S.

### 16. A closed tank (S8-G5)

**NEEDS VLAD'S DECISION**

- Today: close a depot's tank and the route says the depot is out of fuel while the tank is full; a station whose
  empty tanks are closed reads as full.
- Proposed rule: never take from a closed tank, but fill one, and name the closed tank in the text. (The game's own hand
  transfer ignores the switch both ways.)
- Against: a closed tank was meant as "hands off" in both directions (a builder's choice, not his ruling). Since
  2026-12-27 the cargo list has a switch of its own for "do not fill this".
- Not put to the two reviewers.
- Code: `RouteOrchestrator.Delivery.cs` (`ShouldDeliverToResource`), read by both directions today. Size: S.

### 20. A kerbal who flew can never be fired (S4-G3)

**NEEDS VLAD'S DECISION**

- Today: a kerbal a saved flight names can never be fired, and the text names an end date long past. Without any
  rewind too. Careers at the crew limit cannot make room.
- Proposed rule: a kerbal who is home and whom no saved flight still ahead needs can be fired. The dismissal stays
  on the timeline on its date, and after a rewind to before it the kerbal is there again.
- Why: his ruling of 2026-12-22 lets a stand-in who flew be fired; the dated dismissal is 2026-10-28 (game actions
  design 9.12.1). The block is a builder's choice of 2026-09-23, and its reason ("committed flights naming a kerbal the
  roster no longer has") is answered two lines above it in 9.12: ghosts need no roster entry, and a rewind has him back.
- Against: a Re-Fly of the flight after the dismissal must be tested first. If No: drop the date from the text.
- Code: `KerbalsModule.Queries.cs` (`ShouldBlockDismissal`), `ReservationExplanation.cs`. Guide 394, 486; design
  9.12, 14.4. Build it with the Kerbals window text S4-G6. Size: S.

### 23. A flight that only took cargo becomes a route (S8-G4)

**NEEDS VLAD'S DECISION** (the design allows it in so many words)

- Today: a flight that only took fuel from a station is offered as a route; each run drains the station and nothing
  arrives. Offered more often since 2026-12-27, because the offer comes right at the save.
- Proposed rule: only loads: no offer. The last stop only loads: offered cut at the last delivery. Routes that exist keep
  running.
- For it: "the point of supply routes is to keep it topped up" (owner, 2026-12-24 11:02); a trimmed route already refuses
  such an end ("A route must end at a stop that receives cargo").
- Against: logistics design 6.8 says "The untrimmed route [...] is not checked and builds as before", 19.3 row 5 says "Such
  a route takes cargo from the depot every run and gives nothing back", and 19.4 M3 calls a pickup-only route eligible.
  `done/plans/plan-routes-1-0-6.md` T4.1 (2026-12-19) left it as his question.
- Not put to the two reviewers.
- Code: `RouteAnalysisEngine.cs` (`CheckWindowDirections`); the pickup texts of the Logistics window. Size: S.

### 24. How far a station may drift (S8-G6)

**NEEDS VLAD'S DECISION** (his limits of 2026-12-10, distance, and 2026-12-12, speed, judge the same push differently)

- Today: a route holds when its station is more than about 500 m off its recorded orbit in low Kerbin orbit (that is
  a push of 0.4 m/s) or more than 2 m/s (round small moons 2% of its speed) different in speed. A push of 1.3 m/s,
  one ordinary undock from a light station, passes the second and can fail the first, depending on where in the orbit it
  happens. He chose 2 m/s for the speed knowing that the distance limit stayed.
- Proposed rule: one limit of 2 m/s for both, about 2.5 km in low Kerbin orbit. Show how far off it is (S7-G4).
- Why now: since 2026-12-24 the push of the recorded flight itself does not count, and the route's ship is aimed at
  where the station is, so the reason for a tight distance limit is mostly gone. Loops do not stop for it at all.
- Against: no lane has flown the aimed coast with a large push. One that pushes a station by 1.5 m/s must prove it.
- Code: `StationOrbitMatch.cs` (`StationMoveToleranceDeltaV`). Rules: route-and-loop-rules.md "When a station counts
  as moved". Size: S.

### 27. "Joined by" on every loop (S10-G3)

**NEEDS VLAD'S DECISION**

- Today: in flight, a looped ship that docks with a ship of another mission posts "X: joined by Y" for 6 seconds at
  every run, wherever the player is. Since 2026-12-27 more loops post it.
- Proposed rule: only while he watches that mission; the same for the sister message "docked to X - continues in mission
  'Y'". The Log and the Profile name the dock anyway.
- Why: a message is for an event that changed something (`CLAUDE.md`), and a looped dock changes nothing. Question 5
  of `design-dock-event-graph.md` was never answered.
- Code: `ParsekPlaybackPolicy.cs` (`HandleSeamMarker`). Size: S.

### 38. Ships that wait for a saved flight look lost

**NEEDS VLAD'S DECISION** (would replace his ruling of 2026-10-22: "hidden outside flight until its committed flight's
own ghost appears")

- Today (corrected by the second check): after a rewind, a ship that waits for a saved flight is not in the Tracking Station
  and not at the Space Center, in orbit or on the ground. In flight it is drawn. One exception: a ship in orbit whose last
  flight is itself being replayed keeps its icon until its next flight.
- Proposed rule: it is listed in the Tracking Station as a ghost, in orbit or on the ground. No "held until" text, no new
  control.
- Why: a station or base that is missing looks lost, and in flight the same ship is there.
- The other half of the old item is gone: no loop says its station is lost any more (loops never stop for a station
  since 2026-12-24), and routes say "held until (date)" since 2026-12-23.
- Code: `RewindVesselHold` keeps a copy of every held ship with its parts and place; `ParsekTrackingStation.cs`. Todo
  STANDING-SHIP-NOT-IN-THE-TRACKING-STATION is the landed ship whose last flight is replayed. Build it with item 19. Size: M.

## 3. Faults: the game does less than a rule he gave or the design

He was told on 2026-12-29 that these will be fixed without a question. Built one PR each, after he has seen the list.
The new faults of section 7 belong here too.

### 19. A ship recovered years later is missing until that day (S2-G4)

- Today: go back to before a ship's flight ended, and a ship that is recovered or terminated later is missing in flight and on
  the map from the end of its flight until that day, and relays nothing. (Go back to after its flight ended, and flight draws
  it until that day, but it relays nothing either: section 7.) The Tracking Station keeps it only in orbit. A ship with a
  later saved FLIGHT is kept since 2026-12-29 (PRs 4050, 4051, 4065).
- Broken rule: "a ship terminated in the Tracking Station exists until the termination UT and then disappears, exactly like
  a ship recovered later" (owner ruling Q2, 2026-12-11, `done/todo-and-known-bugs-v12.md`; flight recorder design 4.12).
- Fix: the same standing or coasting ghost waits for the removal date as it waits for the next flight, and relays until then.
  A flight scene opened in the middle of the wait shows nothing (known limit of PR 4051); it matters more here, because the
  wait can last years.
- Code: `ParsekPlaybackPolicy.cs`, `ParsekPlaybackPolicy.ContinuationCoast.cs`, `GhostCommNet.cs`; the rule exists in
  `GhostMapPresence.SourceResolution.cs`. With item 38. Size: M.

### 22. Switch To during a Re-Fly says nothing (S5-G7)

- Today: the entry on the map is live and does nothing.
- Broken rule: rewind design, "Switching during a session": the control is greyed with the reason on its stock tooltip
  ("Not built yet"); stock-control ruling 2026-09-25, "a block with no mark is a surprise".
- Fix: grey the map entry (and the Tracking Station Fly button named in the same place), as `RewatchMapFocusPatch.cs`
  does for a rewatch. Code: `MapFocusObjectOnSelectPatch.cs`. Size: S.

## 4. Texts to correct

### 33. Wrong or unclear texts

One yes covers all of them, or he strikes single rows. None changes a rule. Checked again on 2026-12-29: all still
stand in the game.

| Id | Where | Today | Better |
| --- | --- | --- | --- |
| S13-G1 | Rewind and fast-forward buttons in flight | "Stop recording before rewinding", but nothing stops a recording | "Leave the flight first, then rewind" / "... then fast-forward" |
| S13-G2, X1-G6 (item 30) | Rewind question; its last sentence also in the two Warp to time questions that go back (`WarpToTimeController.cs`) | Does not say that you arrive at the Space Center 15 seconds before the launch, nor today's date, and warns of a loss that does not happen ("Any uncommitted progress will be lost."). The launch date is named already | "It is (today's date) now. Go back to the launch of X on (date)? You arrive at the Space Center 15 seconds before it. This flight and the later ones fly again as ghosts, and ships that were not lost or recovered are real again when their flight ends. What you bought since then stays on the timeline and arrives on its date." The first sentence also in the Re-Fly question. Keep the note on the branch and the count of recordings that replay |
| S2-G6 | Ghost ship's row, hover of the Status cell | "Ghosted -- spawns at UT=23948571", "Chain tip -- will spawn vessel at UT=...", "Ghosted -- chain terminated", "Spawn blocked -- ..." | "Ghost until Y3, D112, 04:20, then the real ship appears." / "Ghost: this ship was lost, recovered or dismantled later, so it does not come back." / "Spawn blocked: something stands on its spot. It appears when the spot is clear." The label over the ship is never drawn: delete it |
| S4-G6 | Kerbals window, a kerbal who will be dismissed later (also a retired stand-in) | "Available", under the closed fold when he never flew (a retired stand-in: "Retired") | "Dismissed on (date)", listed above the fold; reuse the words of `ReservationExplanation.cs` |
| S10-G2 | Greyed Watch button | "Your ship must be landed, on the pad, or in an orbit clear of the atmosphere to follow this far", also when the orbit is not the cause | The ruled sentence stays for a ship that is really unsafe. Else the real cause, one sentence each: a manoeuvre or an alarm is too close, a docking, another ship of yours near by is in the air (crewed or not), the path is unknown. The hover is marked "(ruled)" in design-far-watch.md, so his yes covers the split |
| S7-G4 | Route with a moved station or base | "Put it back", without saying how far off it is (a base says "within 100 m of it") | Add how far off it is, and the recorded orbit when it fits |
| S5-G5 | Re-Fly column | Says only flights that ended badly (a ship that ended well shows Fly too), and not why a crashed stage that earned something is missing | "Fly a separated ship again from the moment it separated. A flight that earned something after that stays as flown." |
| S5-G8 | Re-Fly questions, the Seal question, the message after a seal, the folder hover | Slot, line, entry and flight all mean the same; the Seal question shows a raw UT and an internal state name | "Flight" in the body texts, a date and a plain word in the Seal question. No button is renamed |
| S6-G3 | Teleport question in a Hard career | Points to a save the game will not let you load | Add, only when the setting is off, that quickloading must be allowed first |
| S6-G2 (item 17) | Revert to Launch after a cheat teleport | Parsek stays off without a word; the next real flight is not recorded | The notice the test mode has ("Parsek is off in this save ..."), once on that revert |
| S1-G2 (item 18) | Switching to another mission's ship with `]`, Switch To, an alarm's Jump or Haystack's Go; the auto-commit message | "Tree merged to timeline! 1 vessel(s) spawned.", "[Parsek] Tree recording merged to timeline" | "Flight saved to the timeline." and, only while Revert is on offer, "Revert will no longer remove it." |
| S15-G1 (item 29) | A mission whose file is damaged | Its rows are gone, only the log says so | The once-per-load message for a mission of another Parsek version gets a second sentence for it: "1 recorded mission could not be read. It is kept and read again when you load the save. Do not rewind before that." |
| S9-G7, S9-G5 (item 26) | Loop hovers and the include boxes | The old rule of several missions per flight; "loop unit" | "Fly this mission again and again as a ghost. It costs nothing and earns nothing." / "Loop moved to 'A'. It shares a flight with 'B', so only one of them can loop." / "Part of this mission's loop, Log and Profile. Its first flight still plays." The parts on partly included ships and the `[~]` mark stay |
| S11-G4 | Burn hover in the Profile | "120 m/s spent ... so no delta-v" | Leave out the second half when a figure is shown |
| S11-G5 | Hover of the docking rows in the Profile | "own ship absorbed into the partner", "partner absorbed", "own ship resumes" | Leave the words out: the label already says "Docked to (station)" |
| S12-G2 (item 28) | Settings, hover of Advanced | Does not say where ghosts are switched off | "Adds loops, the Recordings tab (ghosts on/off) and Real Spawn Control." |
| S12-G3 | Dismiss on the route banner of the main window | "Drops the suggestion; undo it in Logistics > Dismissed." | "Hides it; undo in Logistics > Hidden missions." |
| S12-G4 | Settings button | "Interface, ghosts and data - plus more in Advanced." | "Interface and ghosts - plus more in Advanced." |
| S12-G6 | Logistics button when red | No reason | "A supply route cannot deliver. Open to see which one." Only when red |
| new | Settings > Looping and the period cell | "Loop period of missions whose period is set to auto. Shorter = overlap.", "Auto period - inherited from Settings > Looping.", "Period raised to fit the overlap cap - the mission is longer than the period you asked for." | Auto flies one ship after the other since 1.0.7; the setting counts only for loops of single recordings |

Tests pin several of these: `MissionPresentationTests`, `FarWatchStep3Tests`, `FarWatchStep3ReviewTests`,
`MissionProfileFixtureTests`, `SettingsWindowTextTests`, `TooltipEchoBudgetTests`, `SpawnWarningUITests`,
`GhostLabelTests`, `RewindTimelineTests`, `RewindLauncherUnitTests`, `FastForwardTests`. The GUI inventory and the
user guide quote some and move with them.

### 36. Five outdated lines of `CLAUDE.md` (S15-D2, S15-D3, S15-D8)

Plain corrections, checked against the code again on 2026-12-29. Edited with the texts above, not before his yes to
them, because every session follows that file. Then copy it to `AGENTS.md` and refresh the two umbrella copies by hand.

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
5. Old: "is armed only by confirmed stock-UI click handlers (Tracking Station Fly, KSC marker Fly, map Switch-To)". New:
   "is armed only by a confirmed switch click of the player (Tracking Station Fly, KSC marker Fly, map Switch-To, and the
   alarm, debug console and mod switch buttons that go through the same gates)".

## 5. Stays as it is, unless he objects

He was told so on 2026-12-29.

- **2. Time jumps make no ore, fuel or science (S2-G3).** Flight recorder design 15.7: "A Parsek time jump [...] is not
  production time"; the user guide says it since 2026-12-23. His ruling of 2026-10-17 says the same for a ship that
  appears in a jump, and his go of 2026-12-28 covers a mod lab that a jump pays (todo WILD-BLUE-LAB-PAID-FOR-A-TIME-JUMP,
  filed as a fault). PRs 3992, 3998 and 4016 built on the rule. Said against it on 2026-12-23: his rulings of 2026-12-16
  (routes) and 2026-12-22 (crashes) treat a jump as warp, so a route can empty a depot in a jump while the depot's
  refinery makes nothing. Changing it now also undoes the mod parts and lanes LAB-1, MINE-9, LAB-5 and PP-130.
- **32. A linked route waits for its partner (S8-G2, second half).** Logistics design 10.14. A pair is one ship going to
  and fro; Unlink ends the wait. A partner that is paused, broken or lost an end is not waited for.
- **34. A lost depot's route and a base built later (S7-G6).** He said on 2026-12-13 that a lost depot is never replaced
  by a ship launched after the route was recorded. In the game a new base within 100 m takes the route over and a
  message names it (logistics 10.1; route-and-loop-rules.md: "on the ground a base within 100 m takes over"). The rule as
  spoken would also refuse a base the player rebuilt there. Since 2026-12-29 a base that was only driven away keeps its
  route: the route holds and no neighbour takes over (PR 4018).

## 6. Settled since 2026-12-23

- **1 (S5-G1).** DECIDED 2026-12-27 19:45 and built (todo ROUTE-NOT-OFFERED-OPEN-REFLY): offered at once. Only the part
  from launch to the last undock is the supply run and closed to a Re-Fly while the route exists; the part after it stays
  re-flyable. His words: `../supply-routes-index.md` 5.4.
- **3 (S9-G1).** DECIDED 2026-12-25, built 2026-12-27 (aca3417169, todo LOOP-UNTOUCHED-INTERVAL-SENDS-COPIES): a loop whose
  interval nobody set flies one ship at a time, loops already saved included; ships under way at the update fly to their
  end. Between planets one ship per window.
- **12 (S14-G2).** YES 2026-12-28: "build all kerbal animations kits and use them as well as you can [...]". Built, todo
  KERBAL-REPLAY-ANIMATIONS, flight recorder design 4.16.
- **21 (S5-G4).** DECIDED 2026-12-26: the row shows Fly instead of Stash; the points are kept no longer than before. Built,
  todo STASH-BUTTON-BECOMES-FLY.
- **25 (S9-G3).** The field shows a value that physics sets; missions design 1.1 and the user guide say so. The one line
  that promised more (missions design 7.4) is corrected.
- **26 (S9-G5).** Decided 2026-10-01 for the Log (design-gui-inventory.md, P10); the Profile follows since it was built. Only the hover is left (item 33).
- **28 (S12-G2).** design-ui-basic-advanced.md 4.3: "a deliberate, documented exception". Only the hover is left (item 33).
- **31 (X2-G4).** ANSWERED NO 2026-12-27: "we don't save or commit that event" (todo PAD-DEATH-THROWN-AWAY-CHARGED-AGAIN).
- **35 (N9).** His ruling of 2026-12-18 was about Rewind to Launch, and the game does that
  (design-uninstall-gap-takeover.md; no Mission Rewatch either). A stage that separates later has its own save and can be re-flown.
- **37 (main rule).** He asked on 2026-11-29 that going back and forward changes nothing, and the automatic check exists
  since 2026-11-30: `careerCompare` (`harness/lib/careercmp.py`), lanes RFF-1, 2, 3, 6, 7 and 8; the review had missed it.
  Work left, no question: write the rule into section 2 of the flight recorder design with its named exceptions, and widen
  the compare to tank contents, stored parts, routes and alarms, each together with its fix (items 5, 14, 15). It reads
  only situation, crew, part count and place of a ship today.

A short "because" next to each ruling in the design docs shows when its reason is gone; items 5 and 26 are rulings that
outlived theirs.

## 7. Found while checking again on 2026-12-29

Filed in todo DESIGN-REVIEW-2026-12-23. None needs a decision.

- A relay ship held for a later saved flight is drawn in flight after a rewind but gives no signal until that flight starts,
  against flight recorder design 15.6 rule 15 ("keeps relaying until it reappears"). `DriveGhostCommNet` offers only
  the ships of ghost chains, never `reFlyInvokeHolds`. Medium, size S, needs a lane; build it with item 19.
- The period cell shows a period nobody flies: 30 s for a 10 minute hop that leaves every 10 minutes, and "~6h" for a 10 day
  orbit flight that leaves about every 10 days. The countdown is right (`MissionsWindowUI.Loop.cs`). Low to medium.
- A route between two stations with no orbit to circle on, whose stations do not line up within 2 Kerbin days, leaves timed
  to the destination alone. His ruling of 2026-12-24 11:15 asks for the closest launch of 20 years with the real first
  station in place; built for loops only. Low, rare.
- The wait between two saved flights of one looped ship is not cut to 10 seconds or one lap (`long-wait`).
- The hover of an unknown span in the Profile gives its reason twice. Low.
- The before and after compare reads no tank contents, stored parts, routes or alarms (item 37).
- About 90 doc lines in 21 files that no longer matched the game were corrected with this update.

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

## 9. Not checked

Everything here comes from reading the docs, the code and the decompiled game, on 2026-12-23 and again on 2026-12-29.
Nothing of sections 2 to 7 was flown. Multiplayer plans and the test system's own design docs were left out.
