# Plan: what the design review of 2026-12-23 left for Vlad to decide

Status 2026-12-29: RESUMED by Vlad ("update this and tell me the bulletpoints that i should consider"). All 38 items
were compared again with main c0fbd8c63e, his rulings since 2026-12-23 and the todo. A first list went to him the same
day (16:37 his time). On his word ("make sure to check the design documents but also the code with Opus agents in case
there are discrepancies") six more agents then compared the design docs with the code, area by area; what they corrected
here is marked "second check". Last, two Fable agents reviewed every suggestion critically, apart from each other, also
on his word; their objections were checked against the code and changed items 4, 6, 7, 8, 9, 11, 13 to 16, 27, 34 and
38. A second, corrected list went to him that evening, as a review document with a "Your call" box per question.

ANSWERED the same afternoon (17:23 to 17:45 his time, in that document): YES to 38, 7 with 8, 20, 15, 23, 34 and to all
texts (33, 36); YES to 24 with a wider limit of his own; NO to 5; the faults 11, 19, 22 and 27 "sounds right". His words
stand in each item.

SECOND ROUND the same evening (18:29 to 18:40, in a second document made on his word "create a new document with the
questions i have not answered stated clearly"): 2 like stock; 6 as A, he comes back; 13 the jump stops at the alarm; 14
the list keeps all alarms. Questions 4, 10 and 24 he marked "Let's talk" with comments; for 4 and 24 he asked for a
deep analysis by an Opus and a Fable agent. On his word "next document should be focused on the remaining open items"
these three went into a third document at 19:50, with one new question (a tourist after a rewind, PR 4086).

THIRD ROUND, 20:00 ("done, answered everything"): he took the recommended option in all six boxes: 4 (three boxes), 10,
24 and the tourist. NOTHING NEEDS HIS DECISION ANY MORE. On his word "make sure each work item gets separate threads
from coordinator" every item left is built in a thread of its own; the briefs are in the project files,
`handoff/design-review-2026-12-29/`. On his word "update the design docs and pdfs with all decisions and arguments" each
rule stands with its reasons in the design doc that owns it, marked NOT BUILT YET until its PR changes that:

| Item | Where the rule stands |
| --- | --- |
| 2 drills in a jump (BUILT 2026-12-29) | flight recorder design 15.7 |
| 4 stand-ins | game actions design 9.4.1 |
| 6 a kerbal who flies again | rewind design 1.8, rule 10 |
| 7, 8 a ship comes back where it stood (BUILT 2026-12-29, with the text S2-G6) | flight recorder design 13.4 |
| 10 Unfinished Flights | rewind design 1.9; BUILT 2026-12-29, lanes RF-37 to RF-40 |
| 13 a jump stops at an alarm (BUILT 2026-12-29) | flight recorder design 14.6.1 |
| 14 alarms after a rewind; 38, 19 waiting ships (BUILT 2026-12-29) | flight recorder design 14.1, "What a rewind changes" |
| 24 a pushed station | `../route-and-loop-rules.md`, "When a station counts as moved" |

BUILT 2026-12-29, one PR of its own (it follows this text): 15, 20, 22, 23, 27, all texts (33, 36) except the crew
words of S5-G5 (with item 6; "Spawn blocked" of S2-G6 came with item 7), and the period cell and the unknown span of section 7.

The review read every design doc against the code as a player would live it (main 141c21762), and each finding was
checked a second time by a reviewer who did not write it (main e771fcc79). It was asked for by Vlad on 2026-12-22. The
bugs it found are fixed and merged (section 8). The tracking entry is todo DESIGN-REVIEW-2026-12-23; the ids below
(S5-G1, X1-G2, ...) are the ones used there.

## 0. How to use this plan

1. Read each item against the design docs, his rulings and the code of that day once more before building it. He
   rejected one proposal of this review because it broke a rule he had already given (section 8).
2. Write his answer into the item: replace the mark with `YES`, `NO` or `CHANGED: ...`, the date and his words. A NO
   also goes into the owning design doc as a kept rule, so it is not filed again.
3. Build a YES as its own PR: a test that fails on the old code first, the rule in player words in the design doc that
   owns it, the user guide line, a lane where the change shows in the game. Items that share a function are built
   together (named in the item).

"Two opinions" (2026-12-23): two separate reviewers answered the question without seeing the first recommendation.
"Fable" (2026-12-29): the two critical reviews of the whole plan. Sizes are estimates: S up to a day of agent work with
tests, M several files with a lane, L a design of its own.

## 1. All items at a glance

15 items are answered, 4 are faults and 7 are texts he agreed to, 2 stay as they are, 10 are settled.
"List" is the number in the SECOND message of 2026-12-29 (the first one,
16:37, had other numbers); "new" is the number in the document of 17:50 with the questions still open.

| No. | List | Question or topic | Ids | Recommended | Size | State |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | | Offer a cargo flight as a route at once? | S5-G1 | | | DECIDED 2026-12-27, built |
| 2 | keep, new 6 | Does a time jump count as warp for drills, refineries and labs? | S2-G3 | Yes, like stock | M | **YES, 2026-12-29** ("Like stock time warp"); BUILT |
| 3 | | Does a new loop fly one copy at a time? | S9-G1 | | | DECIDED 2026-12-25, built 2026-12-27 |
| 4 | 4, new 1 | Is a stand-in given only when a rewind makes him needed? | S4-G2, X1-G5 | Only for a kerbal who is at home and booked, until he is real again; he stays a rookie | M | **YES, 2026-12-29** (his own model; three boxes, all A), built |
| 5 | 9 | Does free route cargo stay in a ship that a rewind brings back? | X1-G2 | (was: yes) | S | **NO, 2026-12-29**: what a route brought is taken out, as today; stored parts too, built |
| 6 | 5, new 2 | Is a crash closed for Re-Fly once one of its kerbals has flown again? | X2-G1 | Yes, with a note on the kerbal's row first | S to M | **YES, 2026-12-29** ("A. He comes back"), built |
| 7 | 2 | Is a lander whose spot is taken put down beside it instead of left out? | S2-G2 (second half) | Yes, with 8 | M | **YES, 2026-12-29** (replaces 2026-09-23); BUILT 2026-12-29 |
| 8 | 2 | Do base modules come back exactly where they stood? | S2-G2 | Yes, if nothing stands in that exact place | S to M | **YES, 2026-12-29**; BUILT 2026-12-29 |
| 9 | later | A looped mission grows when its ship flies again | S9-G2 | The ruled short wait is built (2026-12-29); look again | M | POSTPONED, no question now |
| 10 | 6, new 3 | Is a ship no longer listed as unfinished because it undocked from a station? | S5-G2 | The list shows only ships that crashed or are falling | M | **YES, 2026-12-29** ("A. Only crashed or falling ships") |
| 11 | fix | "Docked" swallows the whole trip | S11-G1 | Docked ends where the joined ships leave together | M | FAULT, "sounds right" 2026-12-29, built |
| 12 | | Do replayed kerbals stand, walk and run? | S14-G2 | | | DECIDED 2026-12-28, built |
| 13 | 7, new 5 | Does a jump name the first alarm it passes? | X1-G4 | (was: yes, one line in the existing question) | M | **CHANGED, 2026-12-29**: the jump stops at the alarm. BUILT the same day (lanes H81 to H84) |
| 14 | 7, new 4 | Does the alarm list survive a rewind? | X1-G3 | Yes, at once | M | **YES, 2026-12-29** ("Keep all my alarms"), built |
| 15 | 10 | Does a route come back running after a plain rewind too? | S7-G2 | Yes, as after a Re-Fly | S | **YES, 2026-12-29** for the plain rewind, built; for a Re-Fly yes 2026-12-27, built |
| 16 | texts | A closed tank reads as "out of fuel" or "full" | S8-G5 | Keep the rule, name the closed tank | S | TEXT, item 33 |
| 17 | texts | Parsek stays off after a teleport and a Revert to Launch | S6-G2 | One message | S | TEXT, item 33 |
| 18 | texts | `]` saves the flight for good | S1-G2 | Say it in the message | S | TEXT, item 33 |
| 19 | fix | A ship recovered later is missing until that day | S2-G4 | It stays a ghost until then | M | FAULT, "sounds right" 2026-12-29, BUILT the same day with 38 |
| 20 | 3 | May a kerbal who flew be fired? | S4-G3 | Yes, once home and not needed later | S | **YES, 2026-12-29**, built |
| 21 | | Stash | S5-G4 | | | DECIDED 2026-12-26, built |
| 22 | fix | Switch To during a Re-Fly says nothing | S5-G7 | Grey it with the reason | S | FAULT, "sounds right" 2026-12-29, built |
| 23 | 11 | Is a flight that only took cargo still offered as a route? | S8-G4 | No | S | **NOT OFFERED, 2026-12-29** (his yes to "no offer"), built |
| 24 | 8, new 7 | How far may a station drift before its routes stop? | S8-G6 | One limit, 5 m/s (6 km in low orbit) | S to M | **CHANGED, 2026-12-29**: always 5 m/s (built 2026-12-29), farther while the ship can reach (to be built) |
| 25 | | The period field of a loop with a launch window | S9-G3 | | | SETTLED, a docs line |
| 26 | | Unticking also removes from Log and Profile | S9-G5 | | | SETTLED 2026-10-01, a hover in item 33 |
| 27 | fix | "Joined by" message on every loop | S10-G3 | None on a repeat | S | FAULT, "sounds right" 2026-12-29, built |
| 28 | | Hiding a mission's ghosts in Basic | S12-G2 | | | SETTLED, a hover in item 33 |
| 29 | texts | A mission with a damaged file disappears silently | S15-G1 | Count it in the message that exists | S | TEXT, item 33 |
| 30 | texts | The date the player came from | X1-G6 | Name it in the two questions | S | TEXT, item 33 |
| 31 | | A pilot killed on the pad is alive after a rewind | X2-G4 | | | ANSWERED NO 2026-12-27 |
| 32 | keep | A linked route waits for its partner | S8-G2 (second half) | Keep | | Follows the design; he may object |
| 33 | texts | Wrong or unclear texts | section 4 | Correct all | S each | TEXT, **YES to all, 2026-12-29**, built but for two that wait for 6 and 7 |
| 34 | 12 | May a base built later take over a lost depot's route? | S7-G6 | Yes, as today | | **YES, 2026-12-29** (replaces his words of 2026-12-13); nothing to build |
| 35 | | A ship already flying at the install | N9 | | | SETTLED |
| 36 | texts | Five outdated lines of `CLAUDE.md` | S15-D2, D3, D8 | Correct them | S | TEXT, **YES, 2026-12-29**, done |
| 37 | | "Going back and forward changes nothing" as the main rule | | | S + M | SETTLED (the check exists); work left in section 6 |
| 38 | 1 | Is a ship that waits for a saved flight shown in the Tracking Station, in orbit and landed? | | Yes, as a ghost that also relays | M | **YES, 2026-12-29** (replaces 2026-10-22 and 2026-11-16), BUILT the same day but for the Space Center |

Items 5, 14, 15, 19 and 38 are one idea: what the player had or set is not lost by a rewind.

## 2. His decisions, and what still needs one

All answered. An item's rule and reasons are in the design doc of the table above; what follows is how it came to it.
What matters most to a player, best first (order of the second message): 38, 7 with 8, 20, 4, 6, 10, 14 with 13, 24, 5,
and in one line each 15, 23, 34.

### 2. Drills, refineries and labs in a time jump (S2-G3)

**YES, LIKE STOCK** (owner, 2026-12-29 18:39, "Like stock time warp"; before it, at 17:43, "same as stock, right?").
BUILT 2026-12-29; what follows is how it came to it.

- Stock: `BaseConverter.GetDeltaTime` works off the whole time since a converter last ran, in slices of 6 hours, when its
  ship is loaded. So a base left working has produced for all of a time warp when the player comes back to it.
- Today: a Parsek jump moves that clock by the time skipped (`ConverterJumpPolicy`), so the base has made nothing for it.
  Supply routes do deliver in the same jump (his ruling of 2026-12-16, "a time jump delivers like warp"), and a ship that
  would crash in it is lost "like normal warp" (2026-12-22).
- Proposed rule: like stock, the skipped time is working time. A ship that only appears during the jump keeps the tanks
  its recording ended with and catches nothing up (his ruling of 2026-10-17 stays).
- Against: flight recorder design 15.7 says "A Parsek time jump [...] is not production time"; no dated ruling of his
  says it for a ship that was there all along. PRs 3992, 3998 and 4016 built on it, for mods too.
- As built: no shift for ships that exist before the jump, stock and mod clocks alike; the one for ships put back in it
  stays. Lanes LAB-1, MINE-9, LAB-5, PP-130 and WBI-1 changed. Size: M.

### 4. Free stand-ins without any rewind (S4-G2 and X1-G5)

**YES, HIS OWN MODEL** (owner, 2026-12-29 20:00: "A. Until his saved flights are over", with "stand-in stays until Jeb
becomes real (not a ghost)"; "A. Yes, until his last flight is over"; "A. No, hire"). BUILT 2026-12-29 (lane RF-41). The
rule: game actions design 9.4.1. The "proposed rule" below is the older one it replaces, and "today" is the game
before it.

- His words, 2026-12-29 18:29: he pictures it as "hire when Jeb is away", a stand-in only when the kerbal is at home but
  held for a saved flight, and asked to "analyze all the intricacies of the system" with an Opus and a Fable agent. Both
  agree with his picture: at home but held = a stand-in; away on a real ship = none, hire. Asked again as three small
  questions: until when the stand-in stays (until the kerbal's saved flights are over, or until his launch); whether a
  kerbal who dies on the saved flight gets one before it (both say yes); whether a stand-in who is parked or dies gets
  another (one says no, hire). "Home" is every moment outside a flight of his, not only before the first.
- Today: leave three kerbals on a station, never rewind, and Parsek still makes three free stand-ins. Leave those on a
  station too and they get stand-ins of their own (since 2026-12-23), and so on: free crew without end, also above the
  Astronaut Complex limit, because a kerbal and his stand-ins count as one (game actions design 9.13).
- Proposed rule (corrected 2026-12-29; the first wording let him leave at the saved flight's launch, 15 s after a rewind
  to it): after a rewind a stand-in covers a kerbal until the kerbal's last saved flight has played to its end, a later
  recovery included. Then he is home, or aboard his ship, which is real again, and the stand-in goes: an unused one is
  gone, one who flew is greyed out and can be fired, one who is flying finishes his flight first. Nobody stands in for a
  kerbal aboard a real ship, a stand-in the player sends out included.
- Why: "a free hired kerbal" was his own reason against stand-ins for tourists (2026-10-24), rescued kerbals
  (2026-11-30) and kerbals not hired yet. Game actions design 9.4 gives them free because "the reservation is a Parsek
  artifact, not a player choice"; a kerbal the player parks without a rewind is his choice. No dated ruling of his on
  it.
- For it: without any rewind a stand-in the player has trained is greyed out for good the day the original comes home.
- Against: careers that lean on the extra crew lose the unused ones. Those already seated or flown stay.
- DROPPED: the second half, a stand-in with the level of his kerbal (X1-G5). The two reviewers of 2026-12-23 were for
  it, both Fable reviews against: it is the same veteran twice on the same days, once more with each rewind, and it
  needs a hidden "borrowed" mark. Design 9.4 stays: "0 XP (level 0), as with any new kerbal."
- For the build (second opinion, 2026-12-29, by reading): change only the holds without an end (crew still aboard,
  `KerbalsModule.Walk.cs`): cover while the clock is before the end of the kerbal's last crew row. A hold with an end
  keeps today's rule. A ship given up (`SpawnAbandoned`) keeps its cover. "Needs cover" becomes a test of its own beside
  "held" in `EnsureChainDepth`, `ResolveActiveChainIndex`, `StandInSeatCount`, `ResolveHeldStandInReplacement`;
  `ComputeNextReleaseUT` counts the end of the last flight. Keep the slot and its names. Lanes that launch crewed twice
  without a rewind rely on the free crew: 77 fixture saves hold stand-ins.
- Code: `KerbalsModule.Roster.cs` (`ApplyToRoster`, `TryCreateGeneratedStandIn`), `KerbalsModule.HoldClock.cs`,
  `KerbalsModule.Walk.cs`. Design: game actions doc 9.3 (row STRANDED), 9.4, 9.11, 9.13 and the table at its top; user
  guide "crew" (line 138) and 394, 474, 486. Size: M.

### 5. A rewind empties tanks that routes had filled (X1-G2)

**NO** (owner, 2026-12-29 17:37): "when we rewind, we restore the state of the ship at that particular moment - so if it
was half empty, it goes back to being half empty, and requires the routes to play out to fill it back up". Today's taking
out stays, for every kind of origin. What did not follow the rule was a fault: stored parts a route brought stayed
aboard. BUILT 2026-12-29 (flight recorder design 12.5; lanes FFL-168 for the ship a route fills, FFL-169 for the one it
loads at). The text below is the proposal he turned down.

- Today: a route filled a ship, the ship flew to Duna, the player rewinds to before the delivery. When the ship comes
  back, the delivered fuel is taken out, down to zero, also what it had already burned. It can come back with a crew and
  empty tanks. Nothing tells the player. Stored parts a route brought stay aboard.
- Proposed rule: cargo from the Space Center or a mine stays in the ship. Only cargo from a depot is taken out, because
  the rewind gave it back to the depot, and one message says so.
- Simpler rule: "a ship comes back as its flight left it", nothing is ever taken out. Depot cargo can then exist twice
  after a rewind, as stored parts already do. Three of the four reviewers keep the split, one prefers this one.
- Why: free cargo comes from nowhere, so there is nothing to give back. Routes are free since 2026-10-21.
- Against: the design kept the taking out on purpose that day ("Consequences accepted", logistics 10.6.1), "because they
  protect committed recordings, not route money".
- Rare: it needs a ship a route feeds, a later saved flight of it, and a rewind to before the delivery.
- Not given twice (second check, by reading): a run flown again while the ship is still a ghost is held and used up
  (`RouteEndpointResolver.IsHeldForSavedFlight`, `HoldDeliveryForSavedFlight`). The one double case is a recording whose
  tail was trimmed: the ship comes back earlier than its snapshot was taken. So a run dated AFTER the recording's
  CURRENT end is still taken out. A row whose route is gone, a row of an old save (it stores no kind of origin), and a
  route that loads something on the way count as not free. The taking out ignores the tank switch: it undoes a delivery.
  Prove these in tests.
- Code: `ChainTipRouteCargo.cs` (`ComputeAdjustment`, `CaptureRetiredRouteCargo`), `RetiredRouteCargo.cs` (the row
  stores no origin kind today). Since 2026-12-23 the origin pays at each stop only for what lands (`RouteRunCargo`):
  read that first. The user guide does not say that tanks are emptied. Size: S to M.

### 6. A kerbal in two places after a Re-Fly (X2-G1)

**YES, A: HE COMES BACK** (owner, 2026-12-29 18:33, "A. He comes back", with "good idea"): he respawns as the game's
setting says, his row in the crew list says beforehand that flying him closes the crash, and Parsek does not seat him by
itself while another is free. It completes his ruling of 2026-11-30 (rewind design 1.8). BUILT 2026-12-29 with the
crew words of S5-G5 (rewind design 1.8, "A kerbal who has flown since"; lanes RF-46 and RF-47).

- His idea, 2026-12-29 17:30: "analyze if we can block the respawn until that re-fly is sealed - and if this solves the
  problem". Checked by a second reader: it works. The catch: a lost kerbal has no stand-in and still counts toward the
  crew limit (5 at the first level), so a beginner who loses three of four has one pilot and one hire left until he finds
  Seal; and it needs the rule below anyway, for kerbals who leave a piece alive (a terminated ship, a crew mod) and for
  saves of today. Asked again as A (he comes back as the game's respawn setting says, his row in the crew list says
  before he is seated that flying him closes the crash, and Parsek does not seat him by itself while another is free) or
  B (lost until sealed).
- For B: only a crash that is really listed with a Seal button may hold him (`UnfinishedFlightClassifier`, not
  `EffectiveState`, which counts open slots that are not listed), nobody with a later saved flight, and
  `ReFlyMergeDominance`, `CrewRespawnTimerPatch` and `VesselSpawner.CrewRoster` must agree.

- Today: a kerbal dies in a crash, respawns and flies again. The player re-flies the crash and saves him. He is now in
  two places, and the later ship comes back with an empty seat. By reading, the same can happen to a kerbal a crew mod
  took out of a ship alive (possible since 2026-12-28).
- Proposed rule: once a kerbal who was aboard at the separation has flown a later saved flight outside that piece's own
  branch, the piece can no longer be re-flown. It leaves the list like every sealed flight; the hover of the Re-Fly
  column names the reason (S5-G5).
- Why: "if I interact with a mission vessel or kerbal [...] they're fate is sealed on the timeline" (2026-11-30). Rule 1
  of 1.8 lists contacts only, not "flies again"; game actions design 9.1 says no kerbal exists twice.
- Price, larger than first said: with respawn on, the game's default in Easy and Normal (2 hours), most crewed crashes
  close as soon as their pilot flies the next saved flight, also in saves of today. "Fly the stage again" is the way out
  his ruling of 2026-11-21 names for a dead crew; it then lasts only that long.
- Softer rule: the Re-Fly stays open, but it cannot be saved while a kerbal would be missing for a later saved flight of
  his. He must be home before that flight starts; the Re-Fly question names him and the date. The merge already refuses
  a Re-Fly that kills such a kerbal (rewind design 2.12, rule 5). Against: the refusal can come after an hour of flying.
- Three of the four reviewers are for closing it, one for the softer rule.
- User guide 106 ("A flight whose only losses were crew or reputation stays re-flyable") changes with a yes.
- PR 3984 (2026-12-28) fixed another case: the crew of the mission's OTHER ships stays alive during a Re-Fly.
- Code: one more claim kind in `SlotInteractionSeal.cs`; keep it computed, not written into the save, at first. The
  softer rule: the dominance check in `MergeDialog`. Size: S to M.

### 7 and 8. Where a ship comes back when something is in the way (S2-G2)

**YES** (owner, 2026-12-29, "Your call: Yes"; it replaces his ruling of 2026-09-23 for landers). BUILT 2026-12-29, way (b);
"today" below is the day before. Lanes H85 to H88.

- Today, 7: near the player, a lander that comes back to a taken spot is not placed until the next scene load, and
  nothing says so: its last recording starts at touchdown, so the walk back along its path has nowhere to go. After a
  scene load the same lander is put 15 m aside, so the result depends on whether one happened.
- Today, 8: a vehicle that ends within 15 m of a ship of another mission is put aside, or near the player walked back
  when its box plus 5 m is not free. Two base modules 6 m apart come back 15 m apart. The recorded layout of one flight
  is exempt, and since 2026-12-29 (PR 4061) a ship that touched the one it stood on.
- Proposed rule: a ship comes back exactly where it stood. Only when something stands in that very place is it put down
  beside it, never left out.
- For it: "Every ship a flight left behind comes back at the end of that flight" (flight recorder design, "What a rewind
  changes", owner rulings 2026-10-22 and 10-24; user guide line 350), and his words of 2026-12-28 for a ship standing on
  another: "just like stock does when it loads a saved game".
- Against: "an exhausted walkback abandons the spawn" is his ruling of 2026-09-23 (design 13.7: "For a lander this is
  the usual outcome, not a rare one"), and the text written after his word of 2026-12-28 keeps it. A lander put 15 m
  aside on a slope can tip over; the nearest level spot must be looked for.
- Must keep: two deliveries to one spot stay apart. They do: their shapes cut into each other.
- For the build, two ways. (a) The note of PR 4061 also names near ships that did not touch; works only for new
  recordings, and one ship put aside makes every neighbour "moved", so a parked rover can scatter a base. (b) Test the
  ship's own shape without the 5 m margin (a small one stays, because an open arm is not in the box); works for old
  recordings too and does not spread. Prefer (b), and keep the note for ships that touch. Two modules that load that
  close can jump: look in the game.
- Near the player the 15 m side step of 13.4 does not see loaded ships, so each new spot must also pass the box check.
- All four reviewers are for both halves.
- Code: `VesselSpawner.EndOfRecording.cs` (the walkback and `SpawnAbandoned`), `SpawnCollisionDetector.cs`,
  `CoexistingTreeSiblingSpawn.cs`, `StandingShipCapture.cs`, `ParsekKSC.cs`. Design: flight recorder 4.11, 13.4, 13.7;
  user guide 534. The "Spawn blocked" text S2-G6 becomes true with it. Size: M.

### 10. A station visit leaves an unfinished flight (S5-G2)

**YES, "A. Only crashed or falling ships"** (owner, 2026-12-29 20:00). BUILT 2026-12-29. The rule: rewind design 1.9. The
"proposed rule" below is the withdrawn one.

- His words, 2026-12-29 18:35, "Let's talk": a ship that was flown and interacted should be sealed by itself, but he must
  be able to continue all probes. The proposal below is WITHDRAWN: a satellite brought up on its own launch and let go
  again would have lost its entry. Asked again: only pieces that crashed, are still falling or have a landing Parsek only
  predicted are listed, whoever launched them (recommended; a safe ship keeps Fly and Seal on its own row), or every ship
  left behind as today, or all but ships of other launches.
- For the build of the recommended one: leave `TryQualify` as it is and add a "needs attention" test on top of it, so no
  rewind point and no Fly button is lost. Lane GS-3 must stay green.
- Today: after a station visit your own ship, left in orbit, stands under Unfinished Flights as the piece you left
  behind, or the station does, whichever KSP does not keep active at the undock. Both are seen in committed saves. Since
  2026-12-27 such an entry no longer keeps a flight off the route list.
- Proposed rule: after two ships that came up on different launches undock, neither is listed for staying in orbit, only
  for crashing, still falling, or a landing Parsek only predicted. For two pieces of one launch today's rule stays.
- For it: rewind design 1.3, "routine dockings, and safe returns are excluded by default".
- Against: rewind design 11, "The Seal button is the design's answer. Do not re-introduce voluntary-action heuristics",
  and the research note behind it: "the player Seals it. One-click cleanup. Acceptable per user direction." Lost with a
  yes: going back to the moment a satellite is let go that came up on another launch than its carrier. The satellite
  itself is a real ship either way.
- Close to a fault: which launch a ship came from is a fact, not a guess about what the player meant.
- For the build: entries of today's saves stay until sealed. A ship put together in orbit from two launches that lets
  its lander go at Duna does not list the lander; it is a real ship and shows Fly. The rewind point is still written at
  such an undock, because the crash is not known yet. A station built from several launches shares one with the tug that
  brought its last module; use the root part's launch of each half.
- All four reviewers agree with the rule.
- Code: `RewindPointAuthor.cs` (`ResolveFocusSlotIndex`), `UnfinishedFlightClassifier.cs`. Design 1.1, 1.3, 2.3, 4.5,
  6.19, 7.31, 11; user guide 106. Size: M.

### 13 and 14. Alarms across rewinds and jumps (X1-G4, X1-G3)

**14: YES, "Keep all my alarms"** (owner, 2026-12-29 18:36). **13: CHANGED, "B. The jump stops there"** (18:38), with "do
what the stock game does when time warping and encountering an alarm" and "but also check how it affects special cases
like "warp to real"". Two questions since 17:33 ("split these in two separate questions"). 14 was built the same day
(`AlarmCarry`, `AlarmShipLinks`, lanes RF-34 to RF-36); 13 was built the same day in its own PR.

- The rule for 13, from his words and the stock code: a Parsek jump ends at the first alarm that would stop a time warp.
  Stock stops for an alarm set to stop warp (its default) or to pause the game, not for "do nothing"
  (`AlarmClockScenario.HandleWarpActions`); the alarm's time already has its margin in it. The player presses the button
  again for the rest of the way. What was to happen on arrival (the watch that follows a fast forward, the ship that a
  Warp to Spawn makes real) does not happen at a stop before it. A Real Spawn Control jump in orbit stops there with the
  replay at that moment, coasting on. A Mission Rewatch holds the alarms and is not touched.

- Before, 14: after a Rewind, Warp back or Re-Fly the alarm list was the one of the old save. Alarms set later were gone
  for good, although the ship they were set for returned on its day with its planned manoeuvre.
- Before 2026-12-29, 13: FF, a mission's "Warp to..." and Warp to time jumped over an alarm; it rang after the jump. 13 is
  built: `Controllers/JumpAlarmStop.cs`, lanes H81 to H84. The alarms of the mod Kerbal Alarm Clock followed on 2026-12-30, for 13 and 14 (lane KAC-2).
- Proposed rule, 14: a rewind loses no alarm. The list holds the alarms of the old save and the ones the player has now,
  at once. An alarm tied to a ship that is not back yet waits for it and is pointed at it when it returns. F9 and Load
  stay as the game has them.
- Changed by both Fable reviews: the first wording, "each alarm comes back on the day it was set", copied the rule for
  maps and discoveries (2026-12-23). An alarm is the player's own note, like a rename or a setting, not a find; knowing
  it early gives nothing away. It needed a noted set-date and a memory of deletions, and a jump would have passed an
  alarm that was not back yet without a word. An alarm that is in both lists is taken as it is now; one the player
  deleted after that save was made comes back, as it does today.
- NOT TAKEN for 13: one line in the question that names the alarm.
- For the build: the game ties an alarm to the ship's craft number, not to the launch: keep the launch id too, and set
  the new number before the ship loads, or a manoeuvre alarm loses its node. Kerbal Alarm Clock keeps its own list: a
  second step, when someone asks for it.
- Code: the stock `AlarmClockScenario` node (`GetNextAlarm`); `RewindLauncher.cs` already edits the save it goes back
  to; `TimeJumpManager.ShipLosses.cs`, `WarpToTimeController.cs`, `MissionsWindowUI.Interact.cs`,
  `RecordingsTableUI.RewindColumns.cs`. Size: M and S.

### 15. A route comes back paused after a plain rewind (S7-G2)

**YES** (owner, 2026-12-29, "Your call: Yes" for the plain rewind; for a Re-Fly 2026-12-27: "yes", it comes back running
if it was running). BUILT 2026-12-29. A stock Revert, which was not asked, follows the same rule: his yes speaks of the
route the player left running, not of the button that went back.

- Today: rewind to before a route was created and it returns on its date, paused. The message says "available again and
  paused". A route made before that date comes back as it was in the save of that date.
- Proposed rule: the same as after a Re-Fly: running or paused, as the player left it. (An F9 is not part of it: it
  takes the routes from the save it loads, ruling 2026-10-19, logistics 10.6.)
- Against: it owes its runs from its date on, so one long jump can empty a depot while the depot's refinery makes
  nothing (item 2). Today the pause prevents that.
- All four reviewers are for it.
- Code: `RouteRewindClassifier.ReconcileStoreAtRewind` (`runningRoutesRunWhenBack`), `RouteLoadReconcile.cs`,
  `RouteStore.MaterializeDueDormantRoutes`. Design: logistics 10.6. Size: S.

### 20. A kerbal who flew can never be fired (S4-G3)

**YES** (owner, 2026-12-29, "Your call: Yes"). BUILT 2026-12-29.

- Today: a kerbal a saved flight names can never be fired, and the text names an end date long past. Without any rewind
  too. Careers at the crew limit cannot make room.
- Proposed rule: a kerbal who is home and whom no saved flight still ahead needs can be fired. The dismissal stays on
  the timeline on its date, and after a rewind to before it the kerbal is there again.
- Why: his ruling of 2026-12-22 lets a stand-in who flew be fired; the dated dismissal is 2026-10-28 (game actions
  design 9.12.1). The block is a builder's choice of 2026-09-23, and its reason ("committed flights naming a kerbal the
  roster no longer has") is answered two lines above it in 9.12: ghosts need no roster entry, and a rewind has him back.
- For the build: a Re-Fly of one of his flights can carry him past the dismissal date. The rule: a dismissal inside a
  flight takes effect when he is home (the code already waits and tries again). Test it first: 9.12.1 assumes that a
  dismissed kerbal is on no saved flight. If No: drop the date from the text.
- Both Fable reviews: high value, careers at 5 or 12 kerbals are stuck.
- Code: `KerbalsModule.Queries.cs` (`ShouldBlockDismissal`), `ReservationExplanation.cs`. Guide 394, 486; design 9.12,
  14.4. Build it with the Kerbals window text S4-G6. Size: S.

### 23. A flight that only took cargo becomes a route (S8-G4)

**YES, no offer** (owner, 2026-12-29, "Your call: Yes" to "no route offer for a flight that only picked up cargo"; the
design allowed it in so many words). BUILT 2026-12-29.

- Today: a flight that only took fuel from a station is offered as a route; each run drains the station and nothing
  arrives. Offered more often since 2026-12-27, because the offer comes right at the save.
- Proposed rule: only loads: no offer. The last stop only loads: offered cut at the last delivery. Routes that exist
  keep running.
- For it: "the point of supply routes is to keep it topped up" (owner, 2026-12-24 11:02); a trimmed route already
  refuses such an end ("A route must end at a stop that receives cargo").
- Against: logistics design 6.8 says "The untrimmed route [...] is not checked and builds as before", 19.3 row 5 says
  "Such a route takes cargo from the depot every run and gives nothing back", and 19.4 M3 calls a pickup-only route
  eligible. `done/plans/plan-routes-1-0-6.md` T4.1 (2026-12-19) left it as his question.
- Both Fable reviews agree: the lines that allow it were written when a recovery paid. A pair whose way back only loads
  can no longer be linked.
- Code: `RouteAnalysisEngine.cs` (`CheckWindowDirections`); the pickup texts of the Logistics window. Size: S.

### 24. How far a station may drift (S8-G6)

**CHANGED** (owner, 2026-12-29 17:36; "Your call: Yes" with these words): "we really need some better design and margins
for this, because i docked with a station and docking pushes the station a bit - this is normal in gameplay; also while
docking some players turn RCS on in the station which changes its orbit a bit.. so maybe we should accept up to 5 m/s
changes and +/- 5km changes in orbital parameters AP/PE". At 20:00 he picked "A. Always 5 m/s, farther while the ship can
reach". On the simulator and the 5 m/s in the game since 2026-12-29; the reach is to be built. The rule: route-and-loop-rules.md, "When a station counts as moved". The
"proposed rule" below is the older one.

- His words at 18:40, "Let's talk": "is this the best way to solve the problem? analyze it in depth using an opus and a
  fable agent, give me the best ideas". Both find that a limit alone is the wrong tool: the route's ship can be aimed at
  the station, and what a push needs depends on how long the ship coasts, not on the push. Raising a station by 5 km in
  low Kerbin orbit costs a ship that coasts 900 s 26 m/s, one that coasts 100 s 128 m/s. Asked again: 5 m/s always and
  farther while the ship can reach it within its 100 m/s (recommended), 5 m/s only, or reach only.
- For the build: decided on the simulator first, then in route-and-loop-rules.md "When a station counts as moved". Do
  not raise `StationMoveToleranceDeltaV` as it is: `StationOverhead.cs` and `StationTurn.cs` read it for other things.
  Lanes LSD-3, LSD-5 and LSD-6 take 20 km as "moved".

- His two numbers agree in low orbit and part higher up. A push of 5 m/s moves AP or PE by up to 6.2 km at 100 km over
  Kerbin, 8.3 km at 250 km, 69 km at 2,863 km, 8.6 km at 30 km over the Mun; 5 km is a push of 4 m/s at 100 km and of
  0.4 m/s at 2,863 km, which one docking gives.
- Proposed rule: one limit, 5 m/s for all pushes since the recorded flight together, for the speed and, through
  `ComputeMoveLimitMeters`, for the distance. Round moons so small that this is much (Gilly, 20 m/s) 5% of the speed
  instead of 2% (`StationMoveToleranceSpeedShare`), so 1 m/s there. Beyond it the route waits and says how far off the
  station is (S7-G4).
- Other way, asked with it: no limit of its own; the route follows the station as long as its coast can be aimed for
  under 100 m/s.
- Before it ships: a lane that pushes a station by nearly 5 m/s and sees the aimed coast meet it, for a loop and a route.
  The text below is the question as first put.

- Today: a route holds when its station is more than about 500 m off its recorded orbit in low Kerbin orbit (that is a
  push of 0.4 m/s) or more than 2 m/s (round small moons 2% of its speed) different in speed. A push of 1.3 m/s, one
  ordinary undock from a light station, passes the second and can fail the first, depending on where in the orbit it
  happens. He chose 2 m/s for the speed knowing that the distance limit stayed.
- Proposed rule: one limit of 2 m/s for both, about 2.5 km in low Kerbin orbit. Show how far off it is (S7-G4).
- Why now: since 2026-12-24 the push of the recorded flight itself does not count, and the route's ship is aimed at
  where the station is, so the reason for a tight distance limit is mostly gone. Loops do not stop for it at all.
- Later, his to consider: no limit at all, as for loops, as long as the coast can be aimed. Not now.
- Against: no lane has flown the aimed coast with a large push. One that pushes a station by 1.5 m/s must prove it.
- Code: `StationOrbitMatch.cs` (`StationMoveToleranceDeltaV`). Rules: route-and-loop-rules.md "When a station counts as
  moved". Size: S.

### 34. A lost depot's route and a base built later (S7-G6)

**YES, as the game has it** (owner, 2026-12-29 17:40: "yes, if we build something there, it can take the route cargo"; it
replaces his words of 2026-12-13). Nothing to build; the design docs say so since then.

- Today: when a depot on the ground is lost, any suitable ship within 100 m takes its route over, one built later
  included, and a message names it. Since 2026-12-29 a base that was only driven away keeps its route (PR 4018).
- His words of 2026-12-13: a lost depot is never replaced by a ship launched after the route was recorded. It was not
  built, because it "would refuse that rebuilt base too" (logistics 10.1, "to be confirmed by the owner").
- Proposed rule: keep the game's: replacing a base on the same spot is ordinary play, and a new route would be needed
  otherwise.
- Against: the same holds for the place a route loads at, so a ship that happens to stand there is drained.
- Size: nothing to build for a yes; S for a no.

### 38. Ships that wait for a saved flight look lost

BUILT 2026-12-29 with item 19 and the held relay of section 7 (lanes WSH-1 to WSH-4). Not built: the Space Center markers.
They are stock's, made from real vessels, and Parsek draws none there, so it was not cheap.

**YES** (owner, 2026-12-29, "Your call: Yes"). It replaces his ruling of 2026-10-22 ("hidden outside flight until its
committed flight's own ghost appears") and the gap of 2026-11-16 and follows the one of 2026-11-29, "every visible ghost
keeps a Tracking Station row".

- Today (corrected by the second check): after a rewind, a ship that waits for a saved flight is not in the Tracking
  Station and not at the Space Center, in orbit or on the ground. In flight it is drawn. One exception: a ship in orbit
  whose last flight is itself being replayed keeps its icon until its next flight.
- Proposed rule: it is listed in the Tracking Station as a ghost, in orbit or on the ground, and a relay among them
  keeps relaying there (this ends the gap he accepted on 2026-11-16: a listed relay without links looks broken). No
  "held until" text, no new control; Fly, Recover and Delete are already held for such ships.
- The Space Center markers are the same case; build them only if it is cheap.
- Both Fable reviews: yes, one of them as the most important item of all.
- Why: a station or base that is missing looks lost, and in flight the same ship is there.
- The other half of the old item is gone: no loop says its station is lost any more (loops never stop for a station
  since 2026-12-24), and routes say "held until (date)" since 2026-12-23.
- Code: `RewindVesselHold` keeps a copy of every held ship with its parts and place; `ParsekTrackingStation.cs`. Todo
  STANDING-SHIP-NOT-IN-THE-TRACKING-STATION is the landed ship whose last flight is replayed. Build it with item 19.
  Size: M.

## 3. Faults: the game does less than a rule he gave or the design

He was told on 2026-12-29 that these will be fixed without a question and answered "sounds right" (17:42) to the ship
recovered later, the silent relay, the crew of a terminated ship, Switch To, Docked and "joined by". Built one PR each.
The new faults of section 7 belong here too; he asked for the wait of a looped ship and the period line to be explained,
which was done in the review document.

### 19. A ship recovered years later is missing until that day (S2-G4)

BUILT 2026-12-29 with item 38, also for a scene that begins in the wait.

- Today: go back to before a ship's flight ended, and a ship that is recovered or terminated later is missing in flight
  and on the map from the end of its flight until that day, and relays nothing. (Go back to after its flight ended, and
  flight draws it until that day, but it relays nothing either: section 7.) The Tracking Station keeps it only in orbit.
  A ship with a later saved FLIGHT is kept since 2026-12-29 (PRs 4050, 4051, 4065).
- Broken rule: "a ship terminated in the Tracking Station exists until the termination UT and then disappears, exactly
  like a ship recovered later" (owner ruling Q2, 2026-12-11, `done/todo-and-known-bugs-v12.md`; flight recorder design
  4.12).
- Fix: the same standing or coasting ghost waits for the removal date as it waits for the next flight, and relays until
  then. A flight scene opened in the middle of the wait shows nothing (known limit of PR 4051). Here the wait can last
  years, so that must be solved in the same PR. A route to such a ship reads "lost", not "held".
- Code: `ParsekPlaybackPolicy.cs`, `ParsekPlaybackPolicy.ContinuationCoast.cs`, `GhostCommNet.cs`; the rule exists in
  `GhostMapPresence.SourceResolution.cs`. With item 38. Size: M.

### 11. "Docked" swallows the whole trip (S11-G1) [BUILT 2026-12-29]

- Today: lander and command ship dock in Kerbin orbit and fly to the Mun together. The Profile shows the trip as one
  section, "Docked", up to the undock; the map cuts it only at each change of body.
- Broken rule: mission profile design 4.8.3, "The maneuver that takes you out of a stay opens the next leg, at its first
  burn's start"; docked is one of the stays it names. (The second check called it a reading, both Fable reviews say
  build it.)
- Fix: Docked ends at the undock or at the next section the flight would have without the dock (a burn that leaves, a
  capture, a new body, a landing). A dock made during a transfer is an event of that transfer. A small orbit change by a
  tug stays inside Docked. A docked stay in orbit gets its full ellipse on the map. The hover says that two ships fly
  together.
- No saved recording is cut again: the split rules and the loop timing do not read this grouping. The Trim window has
  its own docked rows.
- Careful: the `MapLineGroups` and `MissionPhaseAnalyzer` tests pin today's shape; `RewatchJumpRows.cs` treats a Docked
  section as an arrival with a 30 s lead, keep that. The map draws one Profile section at a time: look at it in the
  game.
- Code: `MissionPhaseAnalyzer.Grouping.cs` (`ApplyDockMarks`), `MissionProfileBuilder.Rows.cs`, `MapLineGroups.cs`.
  Design: mission profile 3.1, 4.3, 4.5; map lines G7. Size: M.

### 22. Switch To during a Re-Fly says nothing (S5-G7) [BUILT 2026-12-29]

- Today: the entry on the map is live and does nothing.
- Broken rule: rewind design, "Switching during a session": the control is greyed with the reason on its stock tooltip
  ("Not built yet"); stock-control ruling 2026-09-25, "a block with no mark is a surprise".
- Fix: grey the map entry (and the Tracking Station Fly button named in the same place), as `RewatchMapFocusPatch.cs`
  does for a rewatch. Code: `MapFocusObjectOnSelectPatch.cs`. Size: S.

### 27. "Joined by" on every loop (S10-G3) [BUILT 2026-12-29]

- Today: in flight, a looped ship that docks with a ship of another mission posts "X: joined by Y" for 6 seconds at
  every run, wherever the player is; the same for "docked to X - continues in mission 'Y'".
- Broken rule: a message is for "an EVENT that actually changed something", "never for a no-op" (`CLAUDE.md`). A
  repeated replay changes nothing. The line was a builder's proposal (question 5 of `design-dock-event-graph.md`, never
  answered).
- Fix: no such message on a repeat. The first pass keeps it. The Log and the Profile name the dock anyway.
- Code: `ParsekPlaybackPolicy.cs` (`HandleSeamMarker`). Size: S.

## 4. Texts to correct

### 33. Wrong or unclear texts

BUILT 2026-12-29, all rows. The final words are in the code and the GUI inventory; where the real cause or the space asked
for it they differ a little from the table.

| Id | Where | Today | Better |
| --- | --- | --- | --- |
| S13-G1 | Rewind and fast-forward buttons in flight | "Stop recording before rewinding", but nothing stops a recording | "Leave the flight first, then rewind" / "... then fast-forward" |
| S13-G2, X1-G6 (item 30) | Rewind question; its last sentence also in the two Warp to time questions that go back (`WarpToTimeController.cs`) | Does not say that you arrive at the Space Center 15 seconds before the launch, nor today's date, and warns of a loss that does not happen ("Any uncommitted progress will be lost."). The launch date is named already | "It is (today's date) now. Go back to the launch of X on (date)? You arrive at the Space Center 15 seconds before it. This flight and the later ones fly again as ghosts. What you bought since then stays on the timeline and arrives on its date." The first sentence also in the Re-Fly question. Keep the note on the branch and the count of recordings that replay |
| S2-G6 | Ghost ship's row, hover of the Status cell | "Ghosted -- spawns at UT=23948571", "Chain tip -- will spawn vessel at UT=...", "Ghosted -- chain terminated", "Spawn blocked -- ..." | "Ghost until Y3, D112, 04:20, then the real ship appears." / "Ghost: this ship was lost, recovered or dismantled later, so it does not come back." / "Spawn blocked: something stands on its spot. It appears when the spot is clear." (true for a lander only after item 7: build it with that) The label over the ship is never drawn: delete it |
| S4-G6 | Kerbals window, a kerbal who will be dismissed later (also a retired stand-in) | "Available", under the closed fold when he never flew (a retired stand-in: "Retired") | "Dismissed on (date)", listed above the fold; reuse the words of `ReservationExplanation.cs` |
| S10-G2 | Greyed Watch button | "Your ship must be landed, on the pad, or in an orbit clear of the atmosphere to follow this far", also when the orbit is not the cause | The ruled sentence stays for a ship that is really unsafe. Else the real cause, one sentence each: a manoeuvre or an alarm is too close, a docking, another ship of yours near by is in the air (crewed or not), the path is unknown. The hover is marked "(ruled)" in design-far-watch.md, so his yes covers the split |
| S7-G4 | Route with a moved station or base | "Put it back", without saying how far off it is (a base says "within 100 m of it") | Add how far off it is, and the recorded orbit when it fits |
| S5-G5 | Re-Fly column | Says only flights that ended badly (a ship that ended well shows Fly too), and not why a crashed stage that earned something is missing | "Fly a separated ship again from the moment it separated. A flight that earned something after that, or whose crew has flown again, stays as flown." |
| S5-G8 | Re-Fly questions, the Seal question, the message after a seal, the folder hover | Slot, line, entry and flight all mean the same; the Seal question shows a raw UT and an internal state name | "Flight" in the body texts, a date and a plain word in the Seal question. No button is renamed |
| S6-G3 | Teleport question in a Hard career | Points to a save the game will not let you load | Add, only when the setting is off, that quickloading must be allowed first |
| S6-G2 (item 17) | Revert to Launch after a cheat teleport | Parsek stays off without a word; the next real flight is not recorded | The notice the test mode has ("Parsek is off in this save ..."), once on that revert |
| S1-G2 (item 18) | Switching to another mission's ship with `]`, Switch To, an alarm's Jump or Haystack's Go; the auto-commit message | "Tree merged to timeline! 1 vessel(s) spawned.", "[Parsek] Tree recording merged to timeline" | "Flight saved to the timeline." and, only while Revert is on offer, "Revert will no longer remove it." |
| S15-G1 (item 29) | A mission whose file is damaged | Its rows are gone, only the log says so | The once-per-load message for a mission of another Parsek version gets a second sentence for it: "1 recorded mission could not be read. It is kept and read again when you load the save; until then a rewind does not bring back its ships." |
| S9-G7, S9-G5 (item 26) | Loop hovers and the include boxes | The old rule of several missions per flight; "loop unit" | "Fly this mission again and again as a ghost. It costs nothing and earns nothing." / "Loop moved to 'A'. It shares a flight with 'B', so only one of them can loop." / "Part of this mission's loop, Log and Profile. Its first flight still plays." The parts on partly included ships and the `[~]` mark stay |
| S11-G4 | Burn hover in the Profile | "120 m/s spent ... so no delta-v" | Leave out the second half when a figure is shown |
| S11-G5 | Hover of the docking rows in the Profile | "own ship absorbed into the partner", "partner absorbed", "own ship resumes" | Leave the words out: the label already says "Docked to (station)" |
| S12-G2 (item 28) | Settings, hover of Advanced | Does not say where ghosts are switched off | "Adds loops, the Recordings tab (ghosts on/off) and Real Spawn Control." |
| S12-G3 | Dismiss on the route banner of the main window | "Drops the suggestion; undo it in Logistics > Dismissed." | "Hides it; undo in Logistics > Hidden missions." |
| S12-G4 | Settings button | "Interface, ghosts and data - plus more in Advanced." | "Interface and ghosts - plus more in Advanced." |
| S12-G6 | Logistics button when red | No reason | "A supply route cannot deliver. Open to see which one." Only when red |
| S8-G5 (item 16) | A route whose depot has a closed tank, or whose station has closed empty ones | "out of fuel" beside a full tank, "full" for empty ones | Name the closed tank. The rule stays: the game's own fuel flow leaves a closed tank alone in both directions too (only the hand transfer does not), and a route is a flow, not a hand transfer. Code: `RouteOrchestrator.Delivery.cs` (`ShouldDeliverToResource`) |
| new | Settings > Looping and the period cell | "Loop period of missions whose period is set to auto. Shorter = overlap.", "Auto period - inherited from Settings > Looping.", "Period raised to fit the overlap cap - the mission is longer than the period you asked for." | Auto flies one ship after the other since 1.0.7; the setting counts only for loops of single recordings |

Tests pin several of these: `MissionPresentationTests`, the far watch tests (grep the sentence),
`MissionProfileFixtureTests`, `SettingsWindowTextTests`, `TooltipEchoBudgetTests`, `SpawnWarningUITests`,
`GhostLabelTests`, `RewindTimelineTests`, `RewindLauncherUnitTests`, `FastForwardTests`. The GUI inventory and the user
guide quote some and move with them.

### 36. Five outdated lines of `CLAUDE.md` (S15-D2, S15-D3, S15-D8)

DONE 2026-12-29 in `CLAUDE.md` and `AGENTS.md`. The two umbrella copies on the PC are refreshed by hand after the merge.

1. Old: "`ModuleEngines.runningEffectName`/`directThrottleEffectName` not accessible at compile time - scan EFFECTS
   config instead". New: "`runningEffectName` / `directThrottleEffectName` are public fields of `ModuleEnginesFX`, not
   of its base `ModuleEngines`: cast first (`EngineFxBuilder`), and read a plain `ModuleEngines` part's effects from its
   config".
2. Old: "runs on a cold load, after every tree commit and right after a Re-Fly merge, never on F9 / revert." New: "runs
   on a cold load (F9 and the Load menu included), after every tree commit and right after a Re-Fly merge, never on a
   revert or a rewind load."
3. Old: "`ShowPreSwitchDecisionDialog` spawns the rapid-switch Merge / Discard dialog before stock map focus runs." New:
   "`ShowPreSwitchDecisionDialog` is the fallback Merge / Discard dialog of a map switch (auto-merge off, or a Re-Fly
   session or merge journal live); a player's switch is settled without it."
4. Old: "The map Switch-To Prefix shows `MergeDialog.ShowPreSwitchDecisionDialog` instead of arming in three cases:".
   New: "The map Switch-To Prefix settles the recording being left before arming (`TryAutoResolvePreSwitch`: Discard
   when nothing changed, else Merge, no question asked) in three cases:".
5. Old: "is armed only by confirmed stock-UI click handlers (Tracking Station Fly, KSC marker Fly, map Switch-To)". New:
   "is armed only by a confirmed switch click of the player (Tracking Station Fly, KSC marker Fly, map Switch-To, and
   the alarm, debug console and mod switch buttons that go through the same gates)".

## 5. Stays as it is, unless he objects

He was told so on 2026-12-29.

- **2. Time jumps make no ore, fuel or science (S2-G3).** CHANGED: like stock, his answer of 2026-12-29 (section 2), built. The
  case for keeping it was: Flight recorder design 15.7: "A Parsek time jump [...] is not
  production time"; the user guide says it since 2026-12-23. His ruling of 2026-10-17 says the same for a ship that
  appears in a jump, and his go of 2026-12-28 covers a mod lab that a jump pays (todo
  WILD-BLUE-LAB-PAID-FOR-A-TIME-JUMP, filed as a fault). PRs 3992, 3998 and 4016 built on the rule. Said against it on
  2026-12-23: his rulings of 2026-12-16 (routes) and 2026-12-22 (crashes) treat a jump as warp, so a route can empty a
  depot in a jump while the depot's refinery makes nothing; the jump question could say so when a running route draws on
  a depot. Changing it now also undoes the mod parts and lanes LAB-1, MINE-9, LAB-5 and PP-130.
- **9. A looped mission grows when its ship flies again (S9-G2).** POSTPONED. Loop a Mun landing, fly the parked lander
  again 200 days later, and the loop is 200 days long. Most of that is a rule he gave and that was not built between two
  saved flights: "Landed and idle: about 10 seconds, once per stop", one lap in orbit (route-and-loop-rules.md
  `long-wait`; section 7). Built 2026-12-29 for flights round one planet; the loop then grows only by what was flown. The proposal of 2026-12-23, a
  loop keeps the end it had when Loop was ticked, was invisible to the player and went against his words of 2026-12-26
  11:11, which take a later flight inside the loop for granted. If a question is left afterwards: a later flight gets
  its own include box from its first second.
- **32. A linked route waits for its partner (S8-G2, second half).** Logistics design 10.14. A pair is one ship going to
  and fro; Unlink ends the wait. A partner that is paused, broken or lost an end is not waited for.
  Since 2027-01-01 only for pairs made before 1.0.7: no new pair can be made (todo ROUTE-LINK-REMOVED).

## 6. Settled since 2026-12-23

- **1 (S5-G1).** DECIDED 2026-12-27 19:45 and built (todo ROUTE-NOT-OFFERED-OPEN-REFLY): offered at once. Only the part
  from launch to the last undock is the supply run and closed to a Re-Fly while the route exists; the part after it
  stays re-flyable. His words: `../supply-routes-index.md` 5.4.
- **3 (S9-G1).** DECIDED 2026-12-25, built 2026-12-27 (aca3417169, todo LOOP-UNTOUCHED-INTERVAL-SENDS-COPIES): a loop
  whose interval nobody set flies one ship at a time, loops already saved included; ships under way at the update fly to
  their end. Between planets one ship per window.
- **12 (S14-G2).** YES 2026-12-28: "build all kerbal animations kits and use them as well as you can [...]". Built, todo
  KERBAL-REPLAY-ANIMATIONS, flight recorder design 4.16.
- **21 (S5-G4).** DECIDED 2026-12-26: the row shows Fly instead of Stash; the points are kept no longer than before.
  Built, todo STASH-BUTTON-BECOMES-FLY.
- **25 (S9-G3).** The field shows a value that physics sets; missions design 1.1 and the user guide say so. The one line
  that promised more (missions design 7.4) is corrected.
- **26 (S9-G5).** Decided 2026-10-01 for the Log (design-gui-inventory.md, P10); the Profile follows since it was built.
  Only the hover is left (item 33).
- **28 (S12-G2).** design-ui-basic-advanced.md 4.3: "a deliberate, documented exception". Only the hover is left (item
  33).
- **31 (X2-G4).** ANSWERED NO 2026-12-27: "we don't save or commit that event" (todo
  PAD-DEATH-THROWN-AWAY-CHARGED-AGAIN).
- **35 (N9).** His ruling of 2026-12-18 was about Rewind to Launch, and the game does that
  (design-uninstall-gap-takeover.md; no Mission Rewatch either). A stage that separates later has its own save and can
  be re-flown.
- **37 (main rule).** He asked on 2026-11-29 that going back and forward changes nothing, and the automatic check exists
  since 2026-11-30: `careerCompare` (`harness/lib/careercmp.py`), lanes RFF-1, 2, 3, 6, 7 and 8; the review had missed
  it. Work left, no question: write the rule into section 2 of the flight recorder design with its named exceptions, and
  widen the compare: alarms are in since item 14; tank contents, stored parts and routes are read since 2026-12-29,
  by a lane that asks for them (`also`, harness/README.md).
  Two more breaks of it, found on 2026-12-29 while career and crew faults were fixed: when the clock passes the date
  again after a rewind, a tourist whose tour is over stays in the save (the first time the game takes him off the
  roster), and the crew of a ship terminated in the Tracking Station is free at once (the first time they are missing
  for the respawn time, or dead with respawn off). No question: the first outcome is the rule.

A short "because" next to each ruling in the design docs shows when its reason is gone; items 5 and 26 are rulings that
outlived theirs.

## 7. Found while checking again on 2026-12-29

Filed in todo DESIGN-REVIEW-2026-12-23. None needs a decision.

- BUILT 2026-12-29 (with 19 and 38). A relay ship held for a later saved flight is drawn in flight after a rewind but gives no signal until that flight
  starts, against flight recorder design 15.6 rule 15 ("keeps relaying until it reappears"). `DriveGhostCommNet` offers
  only the ships of ghost chains, never `reFlyInvokeHolds`. Medium, size S, needs a lane; build it with item 19.
- BUILT 2026-12-29. The period cell shows a period nobody flies: 30 s for a 10 minute hop that leaves every 10 minutes,
  and "~6h" for a 10 day orbit flight that leaves about every 10 days. The countdown is right
  (`MissionsWindowUI.Loop.cs`). Low to medium.
- CLOSED 2026-12-29, not worth building. A route between two stations with no orbit to circle on, whose stations do not
  line up within 2 Kerbin days, leaves timed to the destination alone. Measured over 78 made-up route flights, 54 pairs
  of stations and every committed save: the wait always finds a launch, so the case does not come up.
- ~~The wait between two saved flights of one looped ship is not cut to 10 seconds or one lap (`long-wait`).~~ Built
  2026-12-29 (todo LOOP-WAIT-BETWEEN-TWO-FLIGHTS-PLAYED).
- Warp to Spawn and the Real Spawn Control jumps ask nothing, so a ship that is lost in such a jump is named only
  afterwards; the other three jumps name it in their question (flight recorder design 14.5). Low. BUILT
  2026-12-30: the hover of Real Spawn Control's Warp (14.6) and the popup of Warp to Spawn name it, wording only.
- Parked by himself on 2026-10-21 ("we will see how to deal with this later", logistics 10.6.1): free cargo of a Space
  Center route can be recovered by hand for its funds value, again and again. Since 2026-12-27 routes are offered at
  once, so it is easier to reach. Worth his thought before a release that advertises routes; not asked now.
- BUILT 2026-12-29. The hover of an unknown span in the Profile gives its reason twice. Low.
- New question of thread "Fix career, crew and Re-Fly faults" (PR 4086), asked in the third document: after a rewind to
  before a tourist's tour ended, does he leave the roster again when the clock passes that day, as he did the first time?
  ANSWERED 2026-12-29 20:00: "A. Yes, he leaves", once his contract is done, no saved flight needs him and he is aboard no
  ship. Built in PR 4086.
- The before and after compare (item 37): alarms DONE 2026-12-29 with item 14; tank contents, stored parts and routes
  DONE 2026-12-29 with item 5.
- About 90 doc lines in 21 files that no longer matched the game were corrected with this update.

## 8. Decided and done, do not ask again

- Launch after a rewind: stays as it is. Vlad, 2026-12-23: funds never go below zero by a purchase or a launch, and
  reserved money is never spendable, also when the timeline could repay it. With it fell: a building upgrade paid early
  from its own reserved money (S3-G4), giving back the price of a rolled-out rocket at a rewind (X2-G3), and production
  for a ship that appears during a time jump (item 2).
- Supply run to a nearly full station (S7-G1): a run fills each stop until it is full, counted when the ship arrives,
  and the origin pays at each stop only for what lands. PR 3557, routes design 6.5.
- Twenty bugs: PRs 3513, 3539, 3544. The docs that no longer matched: PR 3496.
- Written down as a limit, nothing to decide: a RAPIER's Spent mixes two engine modes (S11-G6, mission profile design
  8.1).
- The "Open:" notes behind single fixed bugs (a hop of over 3 s in a rover drive, the crew names in the Missions window,
  ...) stay in the todo entry.

## 9. Not checked

Everything here comes from reading the docs, the code and the decompiled game, on 2026-12-23 and again on 2026-12-29.
Nothing of sections 2 to 7 was flown. Multiplayer plans and the test system's own design docs were left out.
