# R7: what the owner's review of 2026-12-26 asks for

On 2026-12-26 six reviewers read the whole mode from the players' side and the owner commented on their
report. His rulings are in design section 0 (2026-12-26). This plan holds one task for each ruling that needs
building, in the order to build them. He saw the list and let R7-01 to R7-05 start the same evening ("yes, i don't have
anyone to test with yet"); R7-06 waits for a sketch of the two tabs that he has seen.

The order: first what lets two friends get in and play fairly (R7-01 to R7-05), then what they look at
(R7-06 to R7-10), then the lock on the save, then the one large piece (R7-12). The points come early because a
game that has started keeps its ladder: they have to be final before the first real game.

Sizes as in the other plans: S up to a day, M two to three days, L about a week, XL more.

## 4. Tasks

### R7-01 A pasted folder path corrects itself

Owner: "string should auto correct", on a path from Windows' "Copy as path" being refused for its quotes.

- **Change:** `RaceSavePlan.CheckFolderPath` cleans the text before it checks it: blanks and line breaks around it,
  one pair of straight or curly quotes, a `file:///` start with its `%20`, and a separator at the end. The cleaned path
  is what the field shows afterwards and what `local.cfg` keeps. The same call serves Create, Join, Continue and
  Settings, so all four behave alike. Only the path is corrected, never a player's or a game's name.
- **Proof:** a table test over pasted forms, each also under `de-DE`; a path that is still wrong keeps today's reason.
- **Size:** S. **Depends on:** nothing open. **PC:** no.
- **As built (2026-12-26):** `RaceSavePlan.CleanFolderPath`, called by `CheckFolderPath`. The setup dialog calls it
  too when a button reads the fields (`RaceSetupDialog.CorrectFolder`), because stock's text field drops what its
  own callback returns; it logs `[StartNew] Shared folder path corrected: characters=.. kept=..`, never the path. A link to a drive
  gets backslashes. A link to a folder of the network becomes `\\nas\race` in every way programs write it
  (`file://nas/race`, `file:////nas/race`, `file://///nas/race`, `file:///\\nas\race`); `file://localhost/` is this PC. An invisible direction mark in front, which Windows adds in the properties of a file, goes too. The root of a
  drive keeps its separator. The field takes 1,200 characters: a link has up to nine for one of the path.
  - Continue has no field and does not call `CheckFolderPath`: it reads what Create, Join or Settings kept.
  - Proof: `RaceFolderPathTests`; in game the cells `CreatePagesOpen` and `JoinPagesOpen` (RACE-21) and
    `SettingsPagesOpenAndClose` (RACE-9) paste a path in quotes and read the field. Not flown yet.

### R7-02 How to connect, said first

Owner: "we need to explain it clearly in the first lines of the feature description etc."

- **Change:** the first lines of the Create page and of the Join page say it: every player needs the same folder,
  kept in step by a program such as Dropbox, OneDrive or Syncthing; the creator shares that folder with the others in
  that program, and each player types where it is on their own PC. The same text opens a "Play with friends" chapter
  in `docs/user-guide.md` and the multiplayer part of the README and of the release notes. The pages also say in one line how
  a first is won: the earliest date in the game holds it, so rewinding and flying earlier wins.
- **Note:** public text never says "ghost". A folder that no sync program shares cannot be told from one that is,
  so the page says it and refuses nothing.
- **Proof:** the page texts in the length and wording tests of R1-14; pictures at UI Scale 1 and 2.
- **Size:** S. **Depends on:** nothing open. **PC:** lanes (RACE-21, the pictures).
- **As built (2026-12-26):** `RaceSetupText.ConnectCreate`, `ConnectJoin` and `HowToWin`, the first two texts of
  `New Multiplayer Game (1/3)` and of `Join a Multiplayer Game (1/2)`; the Multiplayer page says "Start a new game and
  share its folder." where it said "invite your friends". The release notes are the CHANGELOG entry of the setup pages.
  - **Height:** the texts take three lines and one. The first Create page counts as 540 units high (was 460; about 535 by the
    row and line heights in RACE-21's pictures), so it still fits a 1080p screen at UI Scale 2. In a 1280x720 window it now scrolls at
    UI Scale 1.5 as it already did at 2, with its answer above the buttons; at 1 nothing changes. The
    first Join page is 220 high (was 180) and fits at 2.
  - The line on winning is the same in a game with "No retakes"; that switch and the Join page's rules say what it changes.
  - The line on winning gives an example ("First on the Mun is ..."), because "a first" means nothing to a new player.
  - Proof: `RaceSetupTextTests.HowToConnectIsSaidFirst`; RACE-21 reads the texts, counts their lines, measures
    both pages at UI Scale 1, 1.5 and 2 and photographs them. Not flown yet.

### R7-03 Debug cheats are blocked in a multiplayer game

Owner: "we need to block these in multiplayer games, they're game breaking", on Infinite Propellant and No Crash
Damage. Read as every stock cheat switch and every debug button that hands out progress.

- **Change:** in a save with the race mark, every `CheatOptions` switch in the list of design 7.12 is set off when the save is
  loaded and at every scene, and its switch in the debug menu is refused, the way Hack Gravity is refused in every
  game (`Patches/DebugCheatMenuPatches.cs`). The buttons for technology, facilities, experience, funds, science,
  reputation and progress are refused the same way, the console's commands for them too. One screen message at the refused click, and one
  at the load when a switch was on.
- **Teleport test mode is the creator's choice** (owner: "this should be a toggle when creating the multiplayer game"): a switch
  "Allow teleport test mode" on the Create pages, on by default, written in the manifest as one new optional key (absent
  means allowed), shown on the Join page and fixed after creation. Off, the teleport buttons (set orbit, set position,
  rendezvous) are refused like the cheats, and test mode cannot be entered in that game.
- **What stays:** what only shows something and changes no flight, such as the biome view; the test games of the harness, which need
  their tools; the marks of R6-01, because another mod can still do the same behind Parsek's back.
- **Proof:** a unit test over the list (every field of stock's `CheatOptions` is named as blocked or as free, so a new one reds);
  an in-game cell in RACE-10's category that switches one on and finds it off; the single-player half in
  `SinglePlayerInertnessTests`.
- **Registers:** `GrepAuditTests.RaceGateReaders`, `SinglePlayerInertnessTests.Entries`.
- **Size:** M. **Depends on:** nothing open. **PC:** in-game, lanes (the Create and Join pages).
- **As built (2026-12-26):** `Controllers/ParsekRaceCheatHold.cs` (when the cheats are off, the sweep of every scene, the two
  messages) and `Patches/RaceCheatBlockPatches.cs` (every control of the debug menu by page and handler, read in stock's
  decompiled code). `HasRaceMark`, because a save whose Parsek is off after a failed load is played on and shared later.
  `CheatOptions` has four free fields: `AllowPartClipping`, `NonStrictAttachmentOrientation`, `BiomesVisible`,
  `PauseOnVesselUnpack`. Beyond the text above, also refused: the contract tools, create a kerbal, the kerbal material page,
  the comet tools, the object thrower, the heat switch and the Physics pages, all in design 7.12's list. The Difficulty page
  stays free, but for its agency mindset switch, a `CheatOptions` field. Two kinds of game keep the cheats: a test game, by
  the manifest, and the teleport practice, which is a copy. The seam's own calls do not go through the debug menu, so
  they need no exception. The key is `allowTeleportTest` in `race.cfg` and in the race mark, written only as False; the seam's
  create step takes `teleport=on|off`. The creator's choice holds in a test game too. What was switched off stays off after the
  player leaves the game. Tests: `RaceCheatBlockTests`, `RaceFacts` cell `CheatsStayOffInARaceOnly`, lanes RACE-10, RACE-19,
  RACE-20 (none flown yet).

### R7-04 The points follow stock's own payments

Owner: "lets stay close to stock proportions"; then "Exactly stock's proportions" on the card.

- **Change:** `LadderStandard1` takes its points from stock's formula (design 7.9): one point per 1,000 funds that
  stock pays for the milestone in a Career game on Normal, rounded to a whole point. The numbers are written in the table, not worked out at
  run time, so a mod that changes stock's payments (Probes Before Crew halves them) changes nothing. Four rows come in near
  Kerbin: return from orbit, spacewalk, rendezvous, docking.
- **Docking:** stock's node also completes for two vessels coupled on the ground. The row counts only when the flight's
  record has the ship in orbit then; without that proof it is shown at 0 points.
- **The name stays `standard-1`:** no player has a game with the old points. After the release a change of points
  needs a new ladder id and both tables.
- **Second place** earns nothing (owner, 2026-12-26). `RaceBoard.Award` does not change.
- **Proof:** a test works the numbers out again from the formula and the bodies' values and compares; R4-13's in-game cell
  compares the four new ids with stock; `harness/lib/raceboard.py` (the board oracle) takes the same table; the pinned totals in the lanes.
- **Size:** S-M. **Depends on:** nothing open. **PC:** in-game, lanes with pinned points (RCA, RCB, RACE-14).
- **As built** (2026-12-26, branch `mp/r7-04-stock-points`): every number of the design's table is what the decompiled
  formula gives; 93 rows, 4560 points. The new ids are `Kerbin/ReturnFromOrbit`, `Kerbin/Spacewalk`, `Kerbin/Rendezvous` and
  `Kerbin/Docking`. A standing said nothing about where a docking was, so it has one new key, `inOrbit`
  on the milestone. The proof is the recorded start situation of the docked ship's own piece, `Orbiting`; an
  escape path does not count. The rival's game takes the key as written, like every date. A docking elsewhere is
  marked `o` until R7-09 puts words there. `LadderMembersExistInStock` compares every row's points with what the running
  game pays, and skips where a mod changed the payments. `Kerbin/ReturnFromOrbit` came into the boards of the lanes
  that fly to orbit and back, and RACE-14 has one winner now, not two.

### R7-05 A fly-by reached outside a flight counts

Owner: "Count the fly-by and warn" on the card. The warning about cheats is R7-03's block now.

- **Today:** KSP reports the fly-by of an unloaded ship while the player is in the Space Center or the Tracking
  Station. The date is booked to no flight, or to another ship that happens to be flown, and scores 0 for good, because stock reports it once.
- **Change:** the date is booked to the ship it happened to: the vessel's own last recording. `FlightCover` accepts a date
  after that recording's end when the ship was on its last recorded orbit until then (no later flight, dock or
  board of the same vessel before it) and that orbit leads into the body. For all else the replay stays the proof.
- **Also:** the date is the crossing itself, worked out from the orbit, not the end of the warp step it was seen in,
  which can be half an hour late at the highest warp.
- **Reach:** the 15 fly-by rows. Orbits, landings and returns need a pilot.
- **Proof:** unit tests over the real career fixture (`Kerbin/Escape` and `Sun/Flyby` have no flight there), one with a second ship being
  flown; a lane: coast to the Mun, warp from the Tracking Station, sync, read the board.
- **Size:** M. **Depends on:** nothing open. **PC:** flight (one new lane).
- **As built (2026-12-26):** the rule is in design 7.8. The ledger row is not touched: `FlybyCapture`, called by the patch that
  sees stock name the ship (`MilestoneKindCapturePatch`), keeps the ship and the second of the crossing in
  `RACE_FACTS` (`FLYBY`), in a multiplayer save only. `RaceExportSource.Flybys.cs` books the date when it shares, and a row
  gets a `COAST` child (additive, no new `raceFormat`; an older build reads the row as unverified). `FlightCover` accepts
  it with the ship's `LEFTOVERS` row and `CoastToBody.LeadsTo`, two orbits asked at two dates (`Trajectory/SphereEntry.cs`).
  - The second is right: on the real flights of `cs-career-mun1` and `cs-career-mun4` the orbit before the
    border gives stock's own second (`FlybyOutsideFlightTests`).
  - `Kerbin/Escape` is no fly-by and `Sun/Flyby` no row of the ladder, so the rows of that fixture stay as they
    were. No committed career has a ladder fly-by without a flight; the case is built by hand in the tests.
  - A save from before this build has no such facts, and its fly-bys stay as they were.
  - Not covered: a second body met on one coast (Kerbin to the Sun to Duna with no flight in between).
  - Lane `RACE-33-flyby-outside-flight` with the mission `b5_mun_coast`, not flown yet. The board oracle dates a fly-by by
    the crossing too, and one with nobody flying by the date the game shares, so that a near tie is judged by the same
    two dates; the oracle does not check that date.
  - After the review (2026-12-26): a Re-Fly does not show the date of the flight it replaced by being flown then
    (`OwnerOf`; the replaced flight stays in the store, so a noted id that is gone was joined by the optimizer into the
    piece before it, which no Re-Fly made). A piece with no recording is known by stock's launch number (`FLYBY`, `mission`).
    A coasting ship's fly-by has one row while its mission is flown on (`MilestoneTable.Build`).

### R7-06 The Space Race window: Ranking and Timeline tabs

Owner: "each player ranked with their score, and we need to show where that score comes from [...] we need a ranking tab and
a common timeline tab at least". How to win has to be clear from the window itself.

- **Change:** the window gets tabs. **Ranking:** the players by score; under each one what the score is made of, body by body
  with the milestones held, their points and dates, and who holds what they do not. **Timeline:** everything all
  players did, by game date, each row in its player's color with the ship's name and the exact time. **Milestones:** today's table. The view switch
  of today goes, since the Timeline replaces it. One line at the top of Ranking says the rule: "The earliest date holds a milestone."
- **A row leads to its flight:** today's "It flies on day 30" stays in the hover; a click offers stock's warp or Parsek's own Warp to Time where
  the date is ahead.
- **Proof:** row model tests; gallery states for one, two and four players at the smallest width and at UI Scale 2; RACE-9 and
  RACE-10's `SpaceRace` cells; the harness's `kind=board` reading stays as it is.
- **Registers:** `docs/dev/design-gui-inventory.md`, `TooltipEchoBudgetTests`.
- **Size:** L. **Depends on:** R7-04 (the points). **PC:** in-game, pictures for the owner.

### R7-07 Launches in the timeline

Owner: "we should list launches in the Space Race window like we do milestones".

- **Change:** each shared flight that starts at a launch gives one row in the Timeline tab: date, player, ship, site. It scores nothing and is on no
  other tab. The standing already lists the recordings of a flight; if the launch cannot be told from it, one new optional key says it (additive,
  no new format number). A Re-Fly or a flight continued from the Tracking Station is no launch.
- **Proof:** unit tests over built race folders; the exported key in `RaceExportSourceTests`; RACE-6 counts the rows.
- **Size:** M. **Depends on:** R7-06. **PC:** lanes.

### R7-08 "Shared 9 days ago" by the name

Owner: "Show 'shared 9 days ago'" on the card.

- **Change:** the time of a player's last share stands in their block of the Ranking tab and not only in the hover, in real time
  ("shared today", "shared 9 days ago"). The player's own status says what it is: "in your folder", since Parsek cannot know
  whether the others have it yet.
- **Why not a count of flights held back:** sharing is automatic, so who holds back pauses the sync program, and the count would be
  held back with it.
- **Size:** S. **Depends on:** R7-06. **PC:** no.

### R7-09 Words in place of the one-letter marks

Owner: "Words, only where needed" on the card.

- **Change:** a cell shows at most one text, in front of the date: "0 points" when it does not score, or "after the end". A name carries "other
  settings" when the player's difficulty differs (the ruling of 2026-11-15), and nothing for a visual mod or another version of one. Every
  other reason stays in the hover. In a narrow column the time of day goes first, never the words.
- **Proof:** `SpaceRaceTextTests`, `RaceBoardPresentationTests`; gallery states; the harness reads the marks' names, not the letters.
- **Size:** S-M. **Depends on:** R7-06. **PC:** pictures.

### R7-10 A message when a player does something for the first time

Owner: "we need notification messages in the color of the player when they do something for the first time (when that event gets synced basically)".

- **Change:** a sync that brings a player's first date for a milestone posts one screen message in that player's color, with the name, the
  milestone and the date: "Ana: first Mun landing, day 31". Whoever holds it is said as today when it changes hands. A second, earlier date of the
  same player posts only the change of hands. More than two at once become one line per player with a count. `TOLD` in `local.cfg` remembers what was said, so a load
  repeats nothing and a newcomer's first sync stays silent.
- **Replaces:** Q-14 of 2026-11-15 (only firsts with a rival involved), for what the others do. The player's own firsts post nothing new: KSP says
  them itself. After the end date the old rule holds.
- **Proof:** `RaceMessagesTests`; RACE-7 (its log line and its count of messages).
- **Size:** S-M. **Depends on:** R7-04. **PC:** lanes.

### R7-11 A multiplayer save opens only with Parsek

Owner: "multiplayer saves should only be able to be opened with Parsek".

- **The way (read in stock 1.12.5, not tried):** `Game(ConfigNode)` and `LoadGameDialog` refuse a save whose version is below 0.21.0; Resume Saved then
  shows it as incompatible and its Load button stays grey. So Parsek writes such a version into a race save's files and keeps the real one in the race mark, and puts it
  back in the loaded node before stock reads it. Without Parsek, or with a Parsek before 1.1.0, KSP refuses the save.
- **Look at first:** every way stock writes a save (persistent, quicksave, named save, autosave copies, the backup folder) and reads one (Resume Saved, F9, the two
  Load windows, the harness's LoadGame); the save's own upgrade steps (`KSPUpgradePipeline`), which must see the real version; the `.loadmeta` beside
  each save; other mods that read the version. If a write goes past Parsek the save only loses its lock, never its content.
- **The way back:** the user guide says in one line how to open such a save without Parsek (put the version back by hand).
- **Proof:** a spike of one evening on a copy first; then unit tests over the node, and two lanes: the save is refused by a KSP without Parsek, and opens with it with every byte but the
  version as before.
- **Size:** M, spike included. **Depends on:** nothing open. **PC:** a copy without Parsek; lanes.

### R7-12 Friends' loops and supply routes are drawn

Owner: "ghosts and map icons + trajectories should be rendered for these also".

- **Today:** a rival's flight plays once, at its date, and `RivalFlight.LoopPlayback` is always false; a loop or a route is not in the shared
  files at all, so a friend's busy station looks parked.
- **Change, in three pull requests:**
  1. *Share it.* The standing gets an optional block per looped mission and per running route: the recordings it uses, its launch times by the owner's own rules
     (`docs/dev/route-and-loop-rules.md`), from which game date and until which. The owner's game works the times out; a viewer never plans a friend's launches.
     Resources, stock and money of a route are never shared (design 6.4).
  2. *Fly it.* The rival lane draws the ships of the shared times with the loop code of the player's own ghosts, through the lane's own loop units. A stop at a
     station is drawn at the friend's station as it stands in the viewer's world, never at a vessel of the local game.
  3. *Map and Tracking Station.* Icon, path and row like every rival ship. All of it obeys the ghost budget; the ships of a loop have the lowest priority after what
     is near.
- **What does not change:** they earn nothing, are never relays, cannot be docked to.
- **Look at first:** what one looped mission costs in the shared folder and in a frame with four players; loops that wait for a real station, whose time depends on the
  owner's world. This plan's section is rewritten after that look and shown to the owner again when it changes what is drawn.
- **Proof:** unit tests over built folders; the isolation lane (nothing of the local save changes); two new lanes, a loop to the Mun and a route to a station.
- **Size:** XL (three pull requests). **Depends on:** the final merge of 1.0.6, whose loop code it uses. **PC:** flight.

## 9. Ruled, nothing to build

- The Watch camera on friends' ships, and friends in the Space Center view: a known limitation for now.
- Without an end date a first can be retaken for as long as the players like: it takes effort, and the creator can set an end date.
- A strict game that refuses changed gameplay mods: a known limitation for now, "we are conservative at the start".
- Second place earns nothing.
