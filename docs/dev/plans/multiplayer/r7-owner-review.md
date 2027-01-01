# R7: what the owner's review of 2026-12-26 asks for

On 2026-12-26 six reviewers read the whole mode from the players' side and the owner commented on their
report. His rulings are in design section 0 (2026-12-26). This plan holds one task for each ruling that needs
building, in the order to build them. He saw the list and let R7-01 to R7-05 start the same evening ("yes, i don't have
anyone to test with yet"); R7-06 waits for a sketch of the two tabs that he has seen.

The order: first what lets two rivals get in and play fairly (R7-01 to R7-05), then what they look at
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
  that program, and each player types where it is on their own PC. The same text opens a "Play Multiplayer" chapter
  in `docs/user-guide.md` and the multiplayer part of the README and of the release notes. The pages also say in one line how
  a first is won: the earliest date in the game holds it, so rewinding and flying earlier wins.
- **Note:** public text never says "ghost". A folder that no sync program shares cannot be told from one that is,
  so the page says it and refuses nothing.
- **Proof:** the page texts in the length and wording tests of R1-14; pictures at UI Scale 1 and 2.
- **Size:** S. **Depends on:** nothing open. **PC:** lanes (RACE-21, the pictures).
- **Changed (owner, 2026-12-29):** "synced" for "kept in step", Google Drive is named too, and the Create page drops the sentences on
  sharing the folder and on where the others type it ("its self evident from the menus"). The Create text takes two lines now.
  The line on winning speaks of any milestone instead of the Mun: "First to a milestone is the earliest by game date: rewind and fly earlier to win."
  Check on Create answers "This folder is ready." alone when no end is typed, and the end field also takes the word "never".
  The Join page keeps the sentence on who shares the folder and drops the one on typing where it is.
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
- **Teleport test mode is the creator's choice** (REPLACED 2026-12-29: no teleports in any multiplayer game, the key is gone, and the cheats
  that change funds or science work and end that player's scoring; design 7.12) (owner: "this should be a toggle when creating the multiplayer game"): a switch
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
  RACE-20 (green 2026-12-27_0623, _0634 and 2026-12-26_2305).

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
- **The later places** come with R7-13. This task still gives points to the first alone.
- **Proof:** a test works the numbers out again from the formula and the bodies' values and compares; R4-13's in-game cell
  compares the four new ids with stock; `harness/lib/raceboard.py` (the board oracle) takes the same table; the pinned totals in the lanes.
- **Size:** S-M. **Depends on:** nothing open. **PC:** in-game, lanes with pinned points (RCA, RCB, RACE-14).
- **As built** (2026-12-26, branch `mp/r7-04-stock-points`): every number of the design's table is what the decompiled
  formula gives; 93 rows, 4560 points. The new ids are `Kerbin/ReturnFromOrbit`, `Kerbin/Spacewalk`, `Kerbin/Rendezvous` and
  `Kerbin/Docking`. A standing said nothing about where a docking was, so it has one new key, `inOrbit`
  on the milestone. The proof is the recorded start situation of the docked ship's own piece, `Orbiting`; an
  escape path does not count. The rival's game takes the key as written, like every date. A docking elsewhere is
  marked `o` until R7-09 (it says "0 points" now). `LadderMembersExistInStock` compares every row's points with what the running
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
  - Lane `RACE-33-flyby-outside-flight` with the mission `b5_mun_coast`, green `2026-12-27_0005`. The board oracle dates a fly-by by
    the crossing too, and one with nobody flying by the date the game shares, so that a near tie is judged by the same
    two dates; the oracle does not check that date.
  - After the review (2026-12-26): a Re-Fly does not show the date of the flight it replaced by being flown then
    (`OwnerOf`; the replaced flight stays in the store, so a noted id that is gone was joined by the optimizer into the
    piece before it, which no Re-Fly made). A piece with no recording is known by stock's launch number (`FLYBY`, `mission`).
    A coasting ship's fly-by has one row while its mission is flown on (`MilestoneTable.Build`).

### R7-13 Points for 2nd, 3rd and 4th place

Owner: "yeah we should give points for 2nd, 3rd and 4th place - not just 0"; "i guess it can be proportional to first,
100%, 75%, 50%, 25% of max points for that event".

- **Change:** `RaceBoard.Award` places every player who reached a milestone, by their own earliest scoring date (design 7.8).
  `RacePoints.OfPlace` gives the part, rounded to a whole point. Players of the same second share the points of the places they take.
- **No retakes:** a date the rule keeps from being 1st still gets a place, behind every date its player had already seen (design 7.11).
- **Words:** 1st, 2nd, 3rd, 4th in the hover and in the list by date. The end of the game says "nobody has points".
- **Proof:** `RaceBoardTests`, `NoRetakesTests`; the board readback writes `later=` at the end of each row; the
  harness's own oracle (`harness/lib/raceboard.py`) works the places out again from the handed-on dates.
- **As built** (2026-12-26, branch `mp/r7-13-later-places`): the lanes with points or winners other than before are RACE-14, RACE-26,
  RACE-31, RACE-34 and RACE-35. A game of two in which both reach everything is worth 175% of the ladder now.
- **Size:** S-M. **Depends on:** R7-04. **PC:** lanes.

### R7-06 The Space Race window: Ranking and Timeline tabs

Owner: "each player ranked with their score, and we need to show where that score comes from [...] we need a ranking tab and
a common timeline tab at least". How to win has to be clear from the window itself.

- **Seen by the owner on 2026-12-26** (sketch https://claude.ai/artifact/FogUgTgb4XQw4EktftXFSk ; its generators and pictures are in the
  project files under `multiplayer/space-race-sketch/v3/`): "Ranking looks nice"; on four Timelines "first Timeline version is still the
  best", picked on the card as "Columns, one row per day". On the way he had "points ahead" and "points behind" removed, asked for
  "synced" in place of "shared", for 1st, 2nd, 3rd or 4th at each event, and for alternating row colors, "so its easy to
  spot what belongs to which day".
- **Change:** the window gets tabs, and the players stand in the same columns, by score, in the first two.
  **Ranking:** under each name the points and what they are made of: every milestone the player reached, with place and points, body
  by body. **Timeline:** one row per game day that has anything, the days striped in two shades; in each player's column the
  launches and milestones of that day with ship, place and points. A line says which day the player is on; what the others
  have flown after it is tinted and says so. **Milestones:** today's table, every milestone of the game. The view switch
  of today goes, since the Timeline replaces it.
- **From the review of the sketch:** hovering a milestone lights up the same one in every column; a player's last flown day closes
  their column; nothing says that an earlier day alone makes a player 1st, since the exact second decides.
- **A row leads to its flight:** today's "It flies on day 30" stays in the hover; a click offers stock's warp or Parsek's own Warp to Time where
  the date is ahead.
- **Proof:** row model tests; gallery states for one, two and four players at the smallest width and at UI Scale 2; RACE-9 and
  RACE-10's `SpaceRace` cells; the harness's `kind=board` reading stays as it is.
- **Registers:** `docs/dev/design-gui-inventory.md`, `TooltipEchoBudgetTests`.
- **Size:** L. **Depends on:** R7-04 (the points). **PC:** in-game, pictures for the owner.
- **As built** (2026-12-27, branch `mp/r7-06-ranking-timeline`): the rules are `RaceCore/RaceRanking.cs` and `RaceCore/RaceTimeline.cs`, without
  Unity; the drawing is `UI/SpaceRaceWindowUI.Tabs.cs`, the words `UI/SpaceRaceText.Tabs.cs`. The window opens on Ranking, 1100 x 640,
  at least 640 x 300. Both are worked out again only when the board or the own day changes.
  - Decided here, easy to change: every world of the Ranking is open at first; the strip "what next" goes in a window lower than about
    330 px of list; points are whole numbers in the whole window, with decimals only where a place is shared; a player who
    has shared but not flown reads "nothing flown yet".
  - The strip offers the worlds the player has reached, and the next one only when those are done. A milestone flown without points is
    not offered: stock gives it once. In a game with "No retakes" nothing is offered by going back.
  - A click on a date ahead opens Parsek's Warp to Time; stock's warp is not offered beside it.
  - Seam: `op=tab tab=ranking|timeline|milestones` and the reading `ListHandles kind=racetimeline`; `kind=board` is as it was.
  - Proof: `RaceRankingTests`, `RaceTimelineTests`, ten new gallery states, the cells of RACE-9 and RACE-10 over all three tabs of the
    running game, GUI-4's pictures. Not flown yet. "UI Scale 2" is the smallest width in the gallery; the scale itself is
    `ParsekUiScaleTests`'.

### R7-07 Launches in the timeline

Owner: "we should list launches in the Space Race window like we do milestones".

- **Change:** each shared flight that starts at a launch gives one row in the Timeline tab: date, player, ship, site. It scores nothing and is on no
  other tab. The standing already lists the recordings of a flight; if the launch cannot be told from it, one new optional key says it (additive,
  no new format number). A Re-Fly or a flight continued from the Tracking Station is no launch.
- **Proof:** unit tests over built race folders; the exported key in `RaceExportSourceTests`; RACE-6 counts the rows.
- **Size:** M. **Depends on:** R7-06. **PC:** lanes.
- **As built** (2026-12-27): it cannot be told from the standing, so a `REC` row has the optional key `launchSite` (`RaceExport/RaceExportSource.Launches.cs`):
  a recording with a launch site or a start in Prelaunch, no debris, kerbal or part that came off, first of its mission, and first of its
  launch by the vessel's guid. That a Re-Fly copies its origin's site is why the last two are asked. A site without a name is "a launch
  site". The key is part of the public state, so a game that is under way shares its flights' list once anew. Launches that brought nothing
  are gathered into one line, as in the sketch. RACE-6 reads the launch of a rival's flight and that it goes with the flight.

### R7-08 "Synced 9 days ago" by the name

Owner: "Show 'shared 9 days ago'" on the card.

- **Change:** the time of a player's last share stands in their block of the Ranking tab and not only in the hover, in real time
  ("synced today", "synced 9 days ago"; the owner: "\"synced\" instead of \"shared\""). The player's own status says what it is: "in your folder", since Parsek cannot know
  whether the others have it yet.
- **Why not a count of flights held back:** sharing is automatic, so who holds back pauses the sync program, and the count would be
  held back with it.
- **Size:** S. **Depends on:** R7-06. **PC:** no.
- **As built** (2026-12-27): `SpaceRaceText.Synced`, in days on this PC's wall clock ("today", "yesterday", "9 days ago"), from the time in the player's
  last share. The hovers say "Synced" too; the own one "Put in your folder". Settings keeps its own words.

### R7-09 Words in place of the one-letter marks

Owner: "Words, only where needed" on the card.

- **Change:** a cell shows at most one text, in front of the date: "0 points" when it does not score, or "after the end". A name carries "other
  settings" when the player's difficulty differs (the ruling of 2026-11-15), and nothing for a visual mod or another version of one. Every
  other reason stays in the hover. In a narrow column the time of day goes first, never the words.
- **Proof:** `SpaceRaceTextTests`, `RaceBoardPresentationTests`; gallery states; the harness reads the marks' names, not the letters.
- **Size:** S-M. **Depends on:** R7-06. **PC:** pictures.
- **As built** (2026-12-27, branch `mp/r7-09-words`): `SpaceRaceText.DateWord` and `PlayerWord` are the only two places that choose a word. A date
  that scores nothing says "0 points" also when it came after the end. The rule for narrow columns is `SpaceRaceText.Cell` (its
  `fits`) for the table and `SpaceRaceLinePlaces` for the columns.
  - Decided here, easy to change: "files changed" stands where "other settings" does, because the ruling of 2026-11-15 wants a changed
    folder visible to every player and the `!` is gone; in the columns "after the end" takes the place of the day and the "1st"; in a
    column under 80 px beside it (four columns at the smallest width) the hover alone says it; the `+2` behind a date of the table went too, since
    `+19` means points on the Ranking tab. Without a word, in the hover alone: a newer Parsek, another version of somebody's files, missing parts.
  - The window's other texts were read as a new player would: "firsts", "share", "board", "body" and "race" are gone from them, and `+5` reads "and 5 more".
  - Seam: `racePlayers` has no `! ` before a name; `kind=board` keeps the marks' names, so no board pin moved. RACE-14 reads the new line.
  - Proof: `SpaceRaceTextTests` (new), `RaceBoardPresentationTests`, four gallery states (`spacerace.board.words`, `.board.narrow`,
    `.ranking.words`, `.timeline.words`; GUI-4), the cells of RACE-9 and RACE-10, which now also ask that the words were drawn. Not flown yet.

### R7-10 A message when a player does something for the first time

Owner: "we need notification messages in the color of the player when they do something for the first time (when that event gets synced basically)".

- **Change:** a sync that brings a player's first date for a milestone posts one screen message in that player's color, with the name, the
  milestone and the date: "Ana: first Mun landing, day 31". Whoever holds it is said as today when it changes hands. A second, earlier date of the
  same player posts only the change of hands. More than two at once become one line per player with a count. `TOLD` in `local.cfg` remembers what was said, so a load
  repeats nothing and a newcomer's first sync stays silent.
- **Replaces:** Q-14 of 2026-11-15 (only firsts with a rival involved), for what the others do. The player's own firsts post nothing new: KSP says
  them itself. After the end date the old rule holds.
- **Proof:** `RaceMessagesTests`; RACE-7 (its log line and its count of messages).
- **As built** (2026-12-26, branch `mp/r7-10-first-messages`): the words are "Ana: Mun Landing, day 31 (2nd)", because every place
  earns points since R7-13. `RaceMessages.Since` tells it for a date that has a place on the board, so one without points says nothing
  until it counts. A date that also takes a first from this player, or shares one with them, is told only as that. Over two things at once each player's become one line,
  the changes of hands too: "Ana: 5 milestones while you were away, 2 taken from you". What only this player did keeps the old
  summary. The old change-of-hands messages have the color of the one who did it as well.
  - `TOLD` has a `REACHED` node: per player the rows this player knows of. A row stays when the date is taken back. A `TOLD` of an older
    build has none, and then what is there counts as told; an older build ignores the node and drops it at its next change.
  - The color is rich text round the message; the log has it behind the words, `Message posted: .. color=#4FA83A`, and
    `[RaceBoard] First reached: milestone=.. player=.. ut=.. place=..` for each first date.
  - RACE-7 goes on to a third folder, `holder-gen3`, for a first date that nobody had before.
  - Since R7-14 the milestone has the window's words in every message: "Ana: Mun landing, day 31 (2nd)".
- **Size:** S-M. **Depends on:** R7-04. **PC:** lanes.

### R7-14 Small things left over from the review

- **As built** (2026-12-27, branch `mp/r7-14-leftovers`):
  - *One wording for a milestone:* `RaceCore/MilestoneWords.cs`, for the window and the messages. "Bogdan took Mun landing", "Ana: Home from
    Mun orbit, day 31 (2nd)". Space is "Reach space" in the window and "Space" in a message ("Bogdan took Space"). The end is told as "The game has ended: Ana wins", because players read "game". Flags and the messages of the end name no milestone. RACE-7 has the new words.
  - *A docking found to have been in orbit* is a change of its own. The date alone was compared, so such a share could be
    dated by an older change that went out with it (`StandingCodec.MilestoneText`, for the proof of a fly-by too). It was shared before as well,
    and it keeps the number it was first shared under.
  - *Two ships that dock while a third is flown* scored nothing in orbit: stock gives the milestone, but the recording of the docked
    ship has no start situation. The exporter reads the snapshot that recording begins with. No save gets anything new, and dockings
    flown before this build count at the next sync.
    Left as it is: the game's own snapshot says "orbiting" for a ship whose low point is in the upper air, so two such ships would score.
  - *Parked ships* open from 80 km and are drawn from 50 km (design 7.7). That was decided on 2026-12-23 (a84f56900), only the design was not changed then.
  - *The index* names the pull requests of R7-06 to R7-13.

### R7-15 Achievements as extra entries of the scoring table

- **Status:** ruled by the owner on 2026-12-28 (design section 0), built the same day; the lane RACE-54 is green (run 2026-12-28_2138, the third flight). In before the first release with multiplayer:
  until then `standard-1` can take rows, afterwards a new table needs a new id beside it.
- **What the player gets:** the 23 rows of design 7.9 "Extra entries", in all three tabs and in the messages, like every other row.
- **What is there already** (read in the code, not flown): stock's progress nodes `POI<world><name>`, `KSCLanding`,
  `RunwayLanding` and `LaunchPadLanding` are once-ever nodes, the recorder takes every one of them (`GameStateRecorder`), and
  the exporter writes every once-ever row, on the ladder or not (`RaceExportSource.Milestones`). A row takes several stock ids, whichever
  came first (`LadderMilestone.StockIds`). So the anomalies and the three landings need no new key in the shared files.
- **To build:**
  1. The rows in `LadderStandard1`: one for the anomalies of each world with all of its ids except the seven launch sites, and the three
     landings. `RaceLadder.BodyOf` finds no world in `POIMunUFO`, so the row has to say it, for the grouping of the tabs.
  2. `MilestoneWords`: "Mun anomaly", "Back at the space center", "Back on the runway", "Back on the launch pad". A test that no id of an
     anomaly and no name of one comes out of the words, the hovers or the messages.
  3. The sets (moons, flags) are a second kind of row: worked out in `RaceBoard` from the entries that score, with the date and the
     flight of the entry that completes the set. The flags read `FlagPlant` alone, because the row "EVA or flag" also takes a walk.
     Under "no retakes" a set follows the date that completes it.
  4. One place for the green monoliths in every player's game (read in the decompiled game, not flown). Stock puts each with
     `PQSCity.Randomize`, which draws from `Game.Seed` and the names of the monolith and its world alone, and takes the first spot on dry land
     at least 4 km from the space center. The seed is a public number that `Game` draws once for a new save and writes into it.
     `ParsekRaceSetup`'s `Mark` runs for Create and Join before the first save is written: there the seed is set to a stable hash of the race id
     (not `GetHashCode`, and never -1, which means "draw one"). It needs no key in any file, and saves that exist keep their monoliths. Stock
     reads the seed for two more things: which free technology a monolith gives and which anomalies KerbNet shows on a day. Both are then alike
     for everybody too. Only a spot within 4 km of one player's own space center would send that player's monolith on Kerbin elsewhere.
  5. The golden table of `LadderStandard1Tests` (116 rows, 5243 points) with `StockPays` for `POINTOFINTEREST` and `STUNT`, the
     window pictures and the user guide.
- **To settle by a flight before the rows are trusted:**
  1. No fixture holds a row of these nodes. One anomaly and one landing on the runway, read in the shared file.
  2. The three landings at a space center that is not stock's: `landedAt` follows the buildings there, but only a ship
     set down on the pad and the grounds was tried (`RaceSitesInGameTests.Science`).
  3. Two saves of one game have their green monoliths at the same latitude and longitude, on Kerbin and on the Mun.
  4. No player may get an anomaly for nothing at their own space center: the distance from the four sites to the nearest one.
- **As built** (2026-12-28):
  - *Rows:* `RaceCore/LadderAchievements.cs`, each listed with its world by `LadderStandard1`. The row ids are names of their own (`Mun/Anomaly`, `Kerbin/RunwayLanding`,
    `Jool/AllMoons`, `Kerbin/Flags10`), so no anomaly's id is ever a row's, on the board or in a log line of it. `LadderMilestone` has the id, the stock ids and, for a set, its parts and how many it needs.
  - *Sets:* `RaceCore/RaceSets.cs` enters them once the other rows are known: a set has the date, the flight and the proof of the part that completes it, and only parts that score count.
    A set nobody is near is not among the "next" suggestions: it is there when a rival has it.
  - *Words:* "Mun anomaly", "Space center landing", "Runway landing", "Launch pad landing", "All moons of Jool", "Flags on 10 worlds" (`MilestoneWords`).
  - *Green monoliths:* `RaceIds.GameSeed` from the race id, set by `ParsekRaceSetup`'s `Mark`.
  - *Left out while building:* Kerbin's `Monolith00`, about 2.1 km from stock's launch pad and stock counts an anomaly from up to 2,250 m: a gift for the player at site 0. The place is from published
    lists of the anomalies, not from the game's files; the lane's cell `NoAnomalyBesideASpaceCenter` measures every other one against all four pads.
  - *Test tooling:* `CheatTeleport op=position-direct`, stock's own Set Position to the pad, the runway, the grounds beside the pad or a named object of the surface.
  - *Proof:* `LadderStandard1Tests`, `LadderAchievementsTests`, `RaceRankingTests`, `Race54LaneLogTests`, `test_raceboard`; the in-game cell `LadderMembersExistInStock` (RACE-9) checks the ids and the
    points against stock's own tree. Lane `RACE-54-extra-entries` settles the four points above, except the monolith on the Mun: from the Space Center the game shows only where that one will be drawn.
  - *First flight* (2026-12-28_1940): the anomaly, the runway and the pad of a moved space center complete and reach the board. The pad and the runway did not bring `KSCLanding`: at the first level
    their names are plain `LaunchPad` and `Runway`, and `KSC` is the name of the grounds. The entry stays stock's; its hover says the grounds, and the lane lands there too.
    Second flight (2026-12-28_2113): all five complete at a moved space center and are on the board; red on a check of the ledger (todo EARNINGS-CHECK-CUT-IN-MERGED-PAY).
    Third flight (2026-12-28_2138): green. RACE-7, 9, 10 and 26 flew green with it.
  - *Flown by nobody:* the sets, the anomalies of other worlds, a landing here that scores (the lane teleports, so its dates bring 0 points).

### R7-16 The game goes on after a win: stages

- **Status:** ruled by the owner on 2026-12-28 (design section 0), built 2026-12-29 (todo MP-STAGES), flown 2026-12-29 (RACE-57). It goes into
  the first release with multiplayer: a build that does not know `STAGES` would pass over it and show another result.
- **As built:** `RaceStages` (the line of ends, who counted, who is waited for), `RaceFinal.ComputeAll` (one result for each end), `RaceSync.Stages` (the
  COUNTS, NEXT and STAGES of the own standing, `Choose`, `StartStage`, and `WithOwn`, by which a late share corrects a finished stage), `StandingCodec.Stages`, `RivalImport.Stages` (a counted share of a rival is fetched and kept),
  `ParsekRaceStageEnd` and `RaceSetupDialog.Stages` (the dialog), `SpaceRaceText.Stages`. The dialog and the window ask `RaceSyncDriver` (`Finals`, `WaitsFor`,
  `CanChoose`, `OwnChoice`, `Offer`, `Choose`, `StopPlaying`). The page for joining shows the end the game has now, from the standings in the folder.
- **Changed while it was built** (owner, 2026-12-28 23:53 to 23:57 UTC): two players start a stage; the winner is final when everybody has synced or the next stage starts; a late share still
  changes the finished stage ("if Bogdan ends up as the winner later, we change the results of stage 1"), with one correction and one message and nothing more. An agent with a clean context looked for a
  better rule on his wish and came to the same one; from it come the wait for only those who were in the last stage, and the message that names every stage changed.
- **What the player gets:** design 7.10 "Stages" and "The dialog at the end of a stage", with cases 19a to 19h.
- **The steps:**
  1. One pure function for the ends: the date in `race.cfg` and every extension in the applied standings, own ones included, made into one line of ends by the rules of 7.10 ("Two at once"). It answers which ends have passed,
     which one runs now, which standing of each player counts for each and who has not synced since the last. Read `EndRealTime` nowhere else (`RaceFinal`, `RaceSync`, `RaceSync.Prune`,
     `RaceSync.Import`, `RivalImport`, `RaceBoardPresentation`, `SpaceRaceText.TimeLeft`, `RaceJoinForm`, `RaceEndNotices.CurrentEnd`).
  2. `STAGES`, `COUNTS` and `stopped` in `StandingCodec`: optional keys, the same `raceFormat`. An extension that is heard of is a change that makes a share.
     The first sync after an end writes a share with a note of its own,
     and a second one when the first is dated before the end. What renumbers `since` renumbers `COUNTS` too.
  3. `RaceFinal` for each end: the points at the end, and the points gained since the end before it in the line. The counted standings come from COUNTED once a
     stage is closed. `RacePlayerRecord.BeforeEnd`, `RivalState.BeforeEnd` and `KeepRule.LastBeforeEnd` hold one standing today and then
     one for each end. All of them are kept for good, and a newcomer fetches them.
  4. `RaceMessages.Since` tells only the final result while a final board exists; that becomes "while no stage runs". `RaceTold.End` is kept for each end, by its UTC stamp.
  5. The dialog (`RaceSetupDialog`'s popup and `Choice` rows), "What next..." in `SpaceRaceWindowUI.DrawEnd`, and the stages in the Ranking tab.
  6. The exception in `.claude/CLAUDE.md`, `AGENTS.md` and `design-gui-inventory.md` section 8, the user guide and the window pictures.
- **Proof:** unit tests of the function over the cases of 7.10, each with the files arriving in every order on two PCs, and among them: a counting share that arrives after a
  newer one, a clock set back between two extensions, a stopped player who comes back offline and extends, an earlier
  end that is heard of 25 shares later; a lane of two players over two ends.
- **The points balance** (a model with assumed hours for each mission, not game code). The owner's case: Ana wins the first stage with Duna and back (281
  points), and Bogdan's fly-by of Jool and its five moons (360) comes in after the end. Stage 2, Ana to Bogdan:

  | In stage 2 | Points gained in it | Points adding up |
  |---|---|---|
  | only his arrival | 0 : 360 | 281 : 360 |
  | both also fly the other's mission, as 2nd | 273 : 572 | 554 : 572 |
  | she flies to Eeloo and back instead | 430 : 360 | 711 : 360 |

  Over 4,000 games for each number, equal players with mixed plans: the winner of stage 1 also wins stage 2 in 53, 36 and 30% with 2, 3 and 4
  players when the points gained count, and in 76, 64 and 58% when they add up. Holding ships back over an end (2,000 games) lifts the chance in the next stage from 50 to at most 66% (2 players)
  with points gained, and does nothing with points that add up. At 20 hours of play in a stage each player still gains about 750 points in the
  fourth (970 in the first); at 40 hours the table runs dry there.
- **After it, in a PR of its own (2026-12-29):** a PC clock set back behind an end no longer changes the result (7.10 "A clock set back", `RaceSync.Clock.cs`,
  todo MP-CLOCK-SET-BACK-AFTER-END).
- **Size:** L. **Depends on:** the end-date messages. **PC:** a lane.

### R7-17 A game with the planets of a mod

- **Status:** ruled by the owner on 2026-12-29 (design section 0), built 2026-12-29 (todo MP-PLANET-MODS). Lanes RACE-62, RACE-16 and RACE-9 green 2026-12-30.
- **What the player gets:** design 7.2 "Every player has the same planets" and "What makes two planets the same", 7.9 "The planets of a planet mod", case 24.
- **What was wrong:** every KSP with Kopernicus was refused as a changed Kerbin, though most packs leave Kerbin as it is.
- **As built:**
  - `KerbinFingerprint` refuses by what is measured on Kerbin. KSCSwitcher is the one mod still refused by name, since it moves the space center later.
  - `RacePlanetPlace` (parent, orbit angles, start, ground) beside the values of `RaceWorldValues`, compared by `RaceContentCheck` as before. `Stock` holds KSP's 17,
    which the shipped table means; the in-game cell `ContentProbeMatchesRnD` of RACE-9 holds them to a running game.
  - `PlanetGround` hashes, from the loaded `Kopernicus` config, the terrain mods that move the ground. Which ones are only looks was read in KSP's
    decompiled `PQSMod_*` classes: those that never write `vertHeight`.
  - `RaceGameTable` takes every planet but Kerbin from the creator; a game's `content.cfg` has a `place` line for each.
  - `LadderWorlds` adds the rows of the added planets, from the game's table alone, so every player has the same points.
  - `SitePlacementMath.CameraDrop`: Kopernicus' patch of `SpaceCenterCamera2.Start` puts the camera at the space center's height, so it is not lowered twice.
- **Filled in from the ruling,** for the owner to change until the release: the points of added planets, stock's rows untouched, no extra entries for added planets,
  packs that change Kerbin refused.
- **Proof:** `RacePlanetPlaceTests`, `PlanetGroundTests`, `LadderWorldsTests`, `KerbinFingerprintTests`, `Race62LaneLogTests`; the lanes above.
- **Size:** M. **Depends on:** R1-28, R2-02, R7-04. **PC:** three lanes.

### R7-18 A filter button for each rival

- **Status:** asked for by the owner on 2027-01-01, built 2027-01-01 (todo MP-RIVAL-FILTERS). Lane RACE-65: its first flight (2027-01-01_1928) found the buttons without a width, since the bar was measured before KSP had laid it out, its second (2027-01-01_2004) without their colors before a click; both fixed. Green 2027-01-01_2030.
- **The owner's words:** "for multiplayer we need 3 extra filter buttons in TS and map view - to easily toggle showing the vessels and
  trajectories of other players; buttons should show a square with the color and the player name on hover, something like that"; "i guess you can put them at the end,
  after all the other buttons; after the commnet one, i think thats the last?"; "also, the regular filters should affect also the other players vessels - like hiding by type
  etc."; "for commnet - no need to show connections of other players, thats their own private stuff". On the pictures, the same evening: "can we hide the 1 2 3 numbers for the color filters?"; done.
- **What the player gets:** design 7.7, "The filter buttons" and "Stock's own filters".
- **What stock has** (decompiled KSP 1.12.5): one `MapViewFiltering` for both scenes. Its private `checkAgainstFilter` decides every orbit line, icon, hovered line
  and Tracking Station row; the active vessel and the target always pass. The CommNet button stands behind the type buttons and is missing in a game without CommNet.
- **As built:**
  - `RivalFilterButtons` copies a stock button per rival and measures the bar for the place, since stock lays it out otherwise without Breaking Ground. The bar's backing is
    widened by what they take. The scene's rival lane owns it, and a fault takes the buttons away and nothing else.
  - `RivalMapFilterPatch`, a Postfix on `checkAgainstFilter`, adds the one question "is this rival's button off", so stock hides the rest itself.
  - `GhostOrbitLinePatch` switched a ghost's orbit line on again after stock's filter had switched it off, so no type filter ever hid one. It asks the filter now, for
    every ghost with a stock line, the player's own too.
  - `RaceRuntime.Seats` / `FilterMap` and the `map` key of a `SHOW` row (design 6.1).
- **Filled in from the request,** for the owner to change: the right click, the grey button of a rival hidden in the Space Race window, and that the choice is kept.
- **Not here:** the lines Parsek draws itself for the player's OWN ghosts ignore the type filters, in single player too. That is main's to mend; rivals have none.
- **Proof:** `RaceBoardPresentationTests`, `RaceRuntimeTests`, `RivalMapPresenceDecideTests`, `ForeignGhostPoseTests`, `Race65LaneLogTests`; the cells `RaceRivalFilter` and `RaceRivalFilterTrackingStation` in RACE-65.
- **Size:** S-M. **Depends on:** R4-10. **PC:** one lane.

### R7-11 A multiplayer save opens only with Parsek

Owner: "multiplayer saves should only be able to be opened with Parsek".

- **The way (read in stock 1.12.5, not tried):** `Game(ConfigNode)` and `LoadGameDialog` refuse a save whose version is below 0.21.0; Resume Saved then
  shows it as incompatible and does not open it. So Parsek writes such a version into a race save's files and keeps the real one in the race mark, and puts it
  back in the loaded node before stock reads it. Without Parsek, or with a Parsek before 1.1.0, KSP refuses the save.
- **Look at first:** every way stock writes a save (persistent, quicksave, named save, autosave copies, the backup folder) and reads one (Resume Saved, F9, the two
  Load windows, the harness's LoadGame); the save's own upgrade steps (`KSPUpgradePipeline`), which must see the real version; the `.loadmeta` beside
  each save; other mods that read the version. If a write goes past Parsek the save only loses its lock, never its content.
- **The way back:** the user guide says in one line how to open such a save without Parsek (put the version back by hand).
- **Proof:** a spike of one evening on a copy first; then unit tests over the node, and two lanes: the save is refused by a KSP without Parsek, and opens with it with every byte but the
  version as before.
- **Size:** M, spike included. **Depends on:** nothing open. **PC:** a copy without Parsek; lanes.
- **As built** (2026-12-27, branch `mp/r7-11-save-lock`): how it works is in the design, section 8, case 22; the look at every write and read is
  `docs/dev/research/race-save-lock-2026-12-27.md`. What the look changed in the text above:
  - The version is `0.0.0.Parsek`, not a plain old one. Below 0.21.0 all of stock's upgrade steps refuse, but one passing step of a mod is enough for stock to
    run all of them over the save and write it back.
  - The Load button of an incompatible save is not grey in 1.12.5: a click asks once more, Ok then does nothing, and the
    question stays until Cancel.
  - The real version stands beside the locked one and not in the race mark, which is written back as it was read and could be older than the save.
  - A lock Parsek cannot open would lose the save, because the Space Center writes a new `persistent.sfs` when it cannot load one. So nothing is locked
    unless both patches that open a locked save applied.
  - The switch is `RaceSaveLockIo.Writes`. Off, no more locked files are written, and the ones there are still open.
  - Lane `RACE-42-saves-need-parsek` (category `RaceSaveLock`), green on its first flight, 2026-12-27. No lane flies a KSP without Parsek, since every lane is
    driven through it; a cell turns Parsek's readers off instead.
  - Seen in a KSP without Parsek on 2026-12-28 (the owner's request): refused in the main menu, at the Space Center and in flight, and no save file
    changed. At the Space Center the Load window is stuck afterwards, which needs a multiplayer quicksave copied by hand into another save. `python tools/save_without_parsek.py` in a copy provisioned with `--without-parsek`; the table is in the research note.

### R7-12 Rivals' loops and supply routes are drawn

Owner: "ghosts and map icons + trajectories should be rendered for these also". Rewritten 2026-12-27 after the look this task asked
for first. Paths are under `Source/Parsek/`.

**What the look found**

- *The own game plans a loop in one place.* `Missions/MissionLoopUnitBuilder.cs:177` (`Build`), called by `Controllers/ParsekFlightPlaybackHost.cs:3022`,
  `ParsekTrackingStation.cs:728` and `ParsekKSC.cs:1283`; routes come in as missions (`Logistics/RouteGhostDriverSelector.cs`). It needs the whole mission, the
  planets and the live stations, and some launches are searched for seconds (`Missions/ISearchedLaunches.cs`). A rival's PC lacks the stations, so it cannot plan.
- *The plan is no file.* `LoopUnit` (`Ghost/GhostPlaybackLogic.SpanClock.cs:82`) is built anew in every scene, names recordings by their place in the own list and
  looks at live vessels. A launch is a clock (now to recorded time, `:2361`) plus corrections made while drawing (`Ghost/GhostPlaybackEngine.LoopUnits.cs:250`): waits cut
  or added and a path of its own (`LaunchTimingEntry`, `Missions/MissionPeriodicity.cs:3430`), turns, holds, the approach to a station.
- *A plain loop needs none of these.* Round one planet, with no station, it leaves on whole turns of the planet (`docs/dev/route-and-loop-rules.md` section 1,
  `Solve` in `Missions/MissionPeriodicity.cs:986`), so each launch is the recorded flight moved in time and nothing else.
- *The earlier plan was wrong in one point:* the own loop code must not run in the rivals' lane. It reads the own game: rows (`SpanClock.cs:3608`), the shared store of
  aimed arcs (`:3548`), own missions (`GhostPlaybackLogic.SeatDismount.cs:125`), real vessels by id (`Controllers/ParsekFlightGhostPositioner.Loop.cs:255`). `RivalLaneWiringGateTests.cs:41` already forbids the lane to give its engine loop units.
- *A flight moved in time needs no loop code.* `RaceWorld/RivalFlight.cs` with later dates gets ghost, icon, orbit line and Tracking Station row from what is there
  (`RivalMapPresence.Decide`). Missing is a place that takes the next launch: the lane (`Controllers/ParsekFlightRivalLane.cs:97`) and the map (`RivalMapPresence.cs:105`)
  make one place per flight when the scene begins. In the air a rival has an icon and no line, as today.
- *No stop date is kept.* Switching a loop off only clears its box (`Missions/MissionStore.cs:476`).

**What could be shared, for one loop** (sizes are estimates from the key names and from 1,038 committed trajectory files)

| | Size | Changes | When the two games differ |
|---|---|---|---|
| Launch dates alone | 0.2 KB, 60 bytes more per recording | when it is switched or changed | right for plain loops; a cut wait, a turn or an aimed arc puts the ship in the wrong place |
| **Launches as the owner's game draws them** | the same for a plain loop; else 0.3 to 0.6 KB per launch, about 5 KB for 12 launches | also when the listed launches run low, or its station moves | right; the viewer adds nothing of his own |
| A new trajectory per launch | 8 KB per recording (median), 44 KB for one in ten, each launch | at every launch | right, but thousands of files |

The second is taken. A standing is written whole at each change (`RaceCore/RaceSync.Export.cs`), so nothing in it may move with the clock.

**What is shared:** an optional block `LOOPS` in the standing, one row per looped mission or running route.
- The recordings with the part of each that is shown, first launch, `fromUT`, and `untilUT` once it was stopped.
- Plain loop: the step between launches. Any other: a list of launches, each as stretches (game date, recorded date, length) with a turn, or an orbit in
  place of the recorded one. 12 launches ahead, refilled when 4 are left; of the past ones the newest 40.
- The first sync that finds a loop off, changed or deleted closes its row with that date and keeps it. A scene where no plan was made (the editor) changes nothing.
- Never: cargo, stock, money, why a route waits. Design 4.3 lists "supply routes and their cargo" as never shared; it becomes "a route's cargo".
- An older build passes over the block (`RaceCore/StandingCodec.cs:10`) and shows the flight once, as today, so the format number stays. Every node counts for its limit of
  20,000 (`:19`): at most 2,000 here. A bad row is dropped alone, never the standing.

**What is drawn**

| Case | The viewer sees, at his own game date |
|---|---|
| Before the loop's first launch | The flight once, at its date. A loop starts after its flight has ended, so the two never overlap |
| Loop stopped, changed, deleted | The old launches up to that date, then the new ones or none. A ship under way is gone at that date, as in the owner's game |
| Rival behind or ahead in game time | The launches of the viewer's date, whatever the rival's clock says (question 1) |
| The loop's station moved or is gone | The loop goes on, beside a ghost of the station where it was recorded, as its owner sees it |
| A route that waits | No ship from the sync on that says it waits, until one leaves again (question 2) |
| Between two planets | One ship per window, each on its own arc, at most 20 |

A change shows at the next scene, like everything of a rival (design 7.6). They earn nothing, are never relays and cannot be docked to.

**What it costs:** three rivals with ten loops each near one planet are 30 ships, about 150 recordings with their stages. Measured so far: 0.95 ms a frame with 24
rivals' ghosts at rest (`RivalLaneFrameCost`), under 5 ms with 30 flights and 15 on the map (RACE-38), 0.6 ms for one 73-part ship close by (S11). So:
- icon and orbit line for every ship; the ship itself only near the player, in the places parked ships may take (16 of 24, `RaceWorld/RivalGhostRoom.cs`);
- a loop's files are opened once per scene, not per launch (a big craft takes 40 to 60 ms, spread out; at most 300 opens, `RivalLaneFrame.cs:197`);
- its map ship stays from launch to launch. In fast warp, where launches pass within a second, one copy per frame is moved on.

**Pull requests, in order**

1. **Plain loops, whole.** (L) Loops round one planet, no dock, not shorter than the flight, on whole turns of the planet or with no orbit in them, flying as they do in the
   owner's game: ground to orbit, an orbit and home, a plane, a rover. The exporter checks each of these and logs every loop it leaves out and why. Block, reader, the place
   that takes the next launch, map and Tracking Station.
   Every other loop shows its flight once, as today. Useful alone.
   *Tests:* codec (bad row, limits, `de-DE`, an older reader); same digest after 1,000 launches; each date of the table; the place of a moved flight against the own
   engine's, within 1 m; the isolation gate over the lane's files (`RivalLaneWiringGateTests`), single player byte-identical.
   *Lanes:* RACE-43, a rival's loop round Kerbin over three launches, a stop, and a warp; RACE-4 with a loop in its folder.
2. **Launches with cut waits, turns and aimed arcs.** (L to XL, the hard one) Moons, planets, several ships at once. The corrections are worked out while drawing, but what the
   map and the Tracking Station ask is without a scene and gives them all for a flight round one planet and its moons: the clock (`TryComputeUnitLoopUT`), the turn
   (`ResolveSampleLoopTurnBack`), coasts aimed at a moon (`AimedCopyTrajectory`). A launch is a list of stretches for each recording, not one for the ship. The reader comes
   first, in the Missions code, with no change to what is drawn (built, see "As built, the reader"); then planets, launches that overlap, the rows, the exporter and the viewer.
   *Tests:* every committed loop fixture, 50 dates each, shared plan against own ghost within 1 m (10 s after a stage's last sample: 500 m); what the reader cannot say is left out and counted.
   *Lanes:* RACE-44, a loop to the Mun; RACE-45, three rivals with ten loops each, `meanMs` under 5.
3. **Loops with stations.** (L) The ship is drawn at the rival's station as it stands in the viewer's world, or at its recorded ghost, never at a vessel of the local game.
   *Tests:* station there, moved, gone; a local vessel with the same id. *Lane:* RACE-46, beside a rival's station while his loop docks.
4. **Supply routes.** (M) Held launches (`Logistics/RouteLaunchGate.cs`), pause, delete, several stops. *Tests:* a held, a paused and a deleted route; no cargo word in the
   standing. *Lane:* RACE-47, a route to a station whose second ship stays home.

**Three questions, answered for now** (2026-12-27; the owner was asleep and had said "for any particular questions or decisions ask both an Opus xhigh and
a Fable agent"; both agreed on all three, each is easy to change later, and the owner sees them in the morning)

1. *Your rival stopped playing at year 2 and you are in year 5. Do his loops still fly?* Yes, as his parked ships still stand: a loop round one planet flies on and on, one to a
   moon or another planet for as many launches as his game listed. Up to 12 for a moon (about a month of Mun trips) and, since 2026-12-28, up to 12 of each ship between planets (about 25 years of Duna
   trips; until then 2, "How many ahead" below). Not taken: only up to his own date; one year past it.
2. *A rival's route has a ship planned for tomorrow, but it may stay home when the station is full. Do you see it?* Yes, while the route was sending ships when he last synced;
   once it waits, none until one leaves again. A planned ship never stands in the Timeline or in a message. Not taken: only ships that really left, which leaves the sky empty for whoever plays ahead.
3. *Ten loops of each rival are 30 more icons, lines and Tracking Station rows.* All are shown; the switch that hides a rival hides his loops too. If it is too much, the lines
   go first. Not taken: lines only for the ship you point at; icons only near your planet.

**What both second opinions added, for the first pull request**

- *A rewind of the rival.* His game goes back to day 50 and keeps no stop date, so a kept row of days 60 to 100 would show launches that no longer are, and a loop switched on
  again would fly twice. When his clock goes back, every kept row is cut at that date, and a row that begins after it is dropped.
- *A ship never disappears where its last recording ends* (the owner, 2026-12-26: a looped ship is always drawn). One that ends in orbit stays on its last orbit until its loop
  takes it away, as in the owner's game (`Ghost/LoopTails.cs`). A loop for which that cannot be said is left out and logged, and shows its flight once.
- *Two builds.* A row of a kind this build does not know is dropped alone, and its flight shows once.
- The list of launches (cut waits, turns, arcs) belongs to the second pull request, also in the block. Fast warp may start with the icon alone.

**Size:** XL (four pull requests). **Depends on:** the final merge of 1.0.6. **PC:** flight.

**As built, pull request 1** (2026-12-27; design 4.3, 6.1 `LOOPS`, 7.7)

- *Which loops:* `Missions/PlainLoops.cs` reads each scene's own loop units and says "plain" with its few numbers, or why not. It stands in Missions, because
  the exporter may not name the loop code (`scripts/arch/modules.toml`); `RaceExport/RaceExportSource.Loops.cs` turns its answer into rows and logs `loop shared` / `loop not
  shared: tree= reason=`. `RaceCore/LoopRows.cs` keeps the rows from sync to sync: closes, cuts at a rewind, drops the oldest at the limit.
- *The block:* `RaceCore/StandingCodec.Loops.cs`. What is passed over is in the store's line, `notLooped[reason]=`.
- *The viewer:* `RaceWorld/RivalLoopShip.cs` (which launch a date asks for), `RivalFlight.MovedCopy`, `RivalPlaces.cs` (the place that takes the next one),
  `GhostPlaybackEngine.RestartSlot`; the map vessel is kept for 3 real seconds between two launches. `RivalLaneWiringGateTests` forbids the lane more names than before.
- *Where the text above was wrong:* a plane or a rover seldom has a plain loop. Without an orbit the shortest loop interval is shorter than the flight, so the own game has several
  in the air at once, which is for pull request 2; with a longer interval it is shared. A route to a depot is refused by what its last ship does (`end-unclear`), before the dock is asked.
  A ship in orbit stays until its loop takes it away, which can be before the next launch: the own game hides it then too.
- *Proof:* `PlainLoopsTests` (committed saves: orbit flights are shared; station, moon and planet trips are refused; each ship within 1 m of where the own loop clock has it),
  `LoopRowsTests`, `StandingLoopsTests`, `RaceSyncExportTests` (same digest after 1,000 launches), `RivalLoopShipTests`, `RivalIsolationByteIdentityTests` with a loop.
- *Not proven yet:* how it looks and what it costs in the game. Lanes `RACE-43-friends-loop` (new) and `RACE-4-isolation-whole-save` (its folder has a loop now); `RACE-3` flies that folder too.

**As built, the reader** (2026-12-27; `Missions/LaunchStretches.cs`, first half of pull request 2; called by the exporter, see "As built, launches in the standing")

- *A stretch:* game date, recorded date, length, and a turn about the body's axis of the place the recording had in space (not over the ground). Every moon launch has one.
- *How:* it knows no rule. It asks the clock and the turn at every date where something may change and halves the time between two that differ.
- *Said:* 19 of the 76 committed flights when looped, three launches each: 2 round one planet, 16 with moons, 1 from an orbit round the Sun. 3 mm off at most.
- *Refused, with the reason* (as it was then; for planets see "As built, between planets"): 26 between planets, 16 with a station, 13 launched again before they are over, 2 past or to several planets (`tour`). Also a second ship, hidden
  parts, a ship that circles while it waits, a turn about a tilted axis. A loop with a station needs live vessels: pull request 3.
- *No launch it says changes a wait today.* Laps added and cut are proven on a made-up Mun flight with the waits changed by hand; a wait on the ground is written, not proven.
- *Found:* up to 10 s after its last sample a dropped stage is drawn up to 130 m aside, because the fading offset (`OrbitTailContinuity`) is read over ground that has turned on. Not changed.
- *Hardest left, built since:* between planets the arc comes from a shared store a scene fills for the running launch (`ReaimPlaybackResolver`), with its own landing and arrival turns; the reader
  has to ask for later launches, each searched for up to seconds. *Proof:* `LoopRules/LaunchStretchesTests`.

**As built, launches in the standing** (2026-12-27; pull request 2, part A: shared, not drawn; design 4.3, 6.1 `LOOPS`, 7.7)

- *The row,* `kind = listed` (`RaceCore/StandingCodec.LoopLaunches.cs`, types in `StandingRows.cs`). In all 17 committed loops of this kind the launches fly alike: the
  same parts at the same seconds after the launch, all ships turned by one angle, and at most two orbits of the launch's own. So the parts are written once, as a `WAY`:

      LOOP { kind = listed, tree = .., fromUT = 25538.18, untilUT =
        WAY { SHIP { recordingId = .., part = 0 34.42 21710.7 0 - } SHIP { .. } }
        LAUNCH { ut = 25538.18, turn = 66.06, way = 0 }
        LAUNCH { ut = 51041.95, turn = 132.12, way = 0, orbit = Kerbin 25461697.4 0.9527 24.35 65.72 11.51 2.516 170969.6 } }

  A part: seconds after the launch, recorded date, length, degrees beside the launch's turn, then `-` (as recorded), `stands`, or which orbit of the launch.
- *Size:* 91 to 94 bytes a launch flown as recorded, 241 to 248 with an orbit of its own, about 395 with two; the way once, 0.3 to 2.7 KB. Twelve launches: 1.4 to 6.5 KB.
- *Rows* (`RaceCore/LoopLaunches.cs`): 12 ahead, filled up when 4 are left, the newest 40 past ones, so a standing for every eighth launch and none between. A launch planned
  again is the same up to 0.1 s and 0.01 degrees (an orbit: a millionth of its size); a plan made twice comes out the same to the last digit in all 17. More is a changed
  loop: the old row ends there and a new one begins. Too many rows for a standing cost the launches that have left first. A row has 52 at most:
  rewinds over less than it holds would leave ever more ahead of the clock, and a reader takes 100.
- *When they are read:* 12 launches take 9 to 80 ms in all, one at most 7 ms (25 ms for the very first, on mono in the tests). `Missions/LaunchList.cs` reads them one by one, for 5 ms at each
  look of the exchange, once a second; until it is through, nothing is said of that loop and its row stays. Nothing was searched for: the loops whose launches are (`tour`) were refused then (told since "As built, the last shapes") before one was
  asked for, and two launches in a row that took over 500 ms each are the last until the next one has left. The row then has fewer ahead.
- *One launch that cannot be said* is left out alone (`launch left out:`), and the loop only when none can. The rest is refused as in "As built, the reader".
- *An older build* drops the row by its kind and shows the flight once.
- *For the viewer:* draw a ship from `StandingLoop.Launches` and `LoopWays` between `FromUT` and `UntilUT`; the turn is about the axis of the body the ship is at, in space, not over the
  ground (`LaunchStretch` says it in full); `stands` goes round with the ground; own orbits are read at the recorded dates; parts may touch by 2 ms and launches by 0.202 s
  (`LoopLaunches.LaunchSlack`: twice the 0.1 s of a plan made again, one rule for writer and reader). A plan whose next launch leaves before that is another loop.
- *Ships that stay in orbit* after their recording has ended are read as the loop draws them once it flies (`LaunchList.DrawnRows`, from the built loop), not as the scene has them now:
  the scenes draw them on from the first launch on, so the same loop was told in two ways, or refused before it (`no-body:`).
- *Proof:* `StandingLoopLaunchesTests`, `LoopLaunchesTests` (1,000 days three times against a plain list), `LoopRules/LaunchListTests` (17 loops through the file), `RaceSyncExportTests`.

**As built, the launches drawn** (2026-12-27; pull request 2, part B; design 7.7)

- *One copy a launch,* as for a plain loop. `RivalFlight.Launch.cs` writes it part by part when the launch comes up; the engine, the map and the Tracking Station then read it as
  any flight and know nothing of loops. `RivalLoopShip` finds the launch of a date by halving.
- *The turn* is made in one place (`Turned`): dates go on by the launch, longitudes by the turn less what the ground has turned meanwhile, the attitude with them, an orbit's node by the
  turn. An orbit of the launch's own keeps the attitude to its path that the recorded one had.
- *The rest:* a gap between two parts is not drawn; an event in a wait that is left out happens as the next part begins; a ship told past the end of its recording stands
  where it was left; an explosion plays only when the last part gets to the end. A flight's flags are planted once, by the flight itself, not again by each launch.
- *Limits:* a launch that tells a flight more than about three times over is shown in part and logged; a loop with an orbit round a body this install has not is `notLooped[orbit]`.
  Of one player's loops 50,000 parts and orbits are looked at in a scene load, the rest is `notLooped[too-many]`: a made-up standing took 5 s before that.
- *How exact:* all 19 committed loops, three launches, 50 dates each, through the written file and the loader, against the owner's own ghost: 3.3 mm at most (a ship round the Sun),
  0.2 mm for the others; in the 10 s after a dropped stage's last sample up to 132 m, the difference the reader found. A turn the wrong way is about 20,000 km off.
- *Cost of a copy* (mono, in the tests): 0.03 to 0.5 ms, 0.57 ms the longest, for 1,442 samples; one a frame at most.
- *What a flight left beside its loop:* two vessels on the map with one recording id; the loop's lines say `loop=true`. A craft that a flight left on its way out of a moon's reach is gone
  at its edge (design 7.7), so the store's `leftovers=` is more than the map has later on.
- *Lanes:* `RACE-44-friends-mun-loop` LIVE-PROVEN 2026-12-27 on 50e6feb9b3 (run 2026-12-27_0850), with its two pictures of the map on d9c884bf6d (run 2026-12-27_1152).
  `RACE-45-thirty-loops` LIVE-PROVEN 2026-12-27 on d9c884bf6d (run 2026-12-27_1148). On its first flight, red by counts the lane had wrong: 0.18 to 0.53 ms a frame, 93.5 ms the
  longest while the first 16 ships were built.
- *Proof:* `LoopRules/LaunchListTests.Drawn`, `RivalListedLaunchTests`, `RivalStoreBuildTests`, `Race44LaneLogTests`, `Race45LaneLogTests`.

**As built, between planets** (2026-12-27; pull request 2, part C; design 6.1 `LOOPS`, 7.7)

- *Said now:* 42 of the 76 committed flights when looped, 23 of them new, all between planets: 11 with one ship under way, 12 with several (up to 5, `eeloo-orbit`).
- *Asked beside the game:* the arc of a launch and its turns are worked out by a store of their own (`ReaimPlaybackResolver.Beside`, `Ask`; `ReaimPlaybackResolver.Aside.cs`). It takes
  over what the game's store knows and never writes there; the clocks of the loop unit keep nothing they are told meanwhile, and no log line is written.
- *The own game is unchanged:* without an `Ask` every call goes to the game's store as before. `ReadingAhead_LeavesTheOwnGameAsItWas` flies four loops with and without reading
  ahead: the same windows and clocks kept, the same `[Reaim` lines, every ship at the same places to the last bit.
- *Several ships at once:* each launches by itself, so each has a list and a row, told apart by `number` (absent for the first). The viewer has a place for each.
- *Waiting in space:* where a clock waits while the ship hangs at one place, the part says `hangs` and the orbit it hangs on. The viewer writes it as samples that go back over the ground, one
  for each 0.05 degrees, at most 7,200 a launch: 111 m off at most, at the edge of the pull of Duna.
- *An older build* (pull request 2, parts A and B) reads the first ship's row and passes over the others (`loops-overlap`); a row with `hangs` it passes over and shows the flight once.
- *How many ahead:* twelve of each ship, as question 1 above said (since 2026-12-28; two before, for the time a launch takes to work out), one read at a look of the exchange, never in a flight; the row fills up when 4 are left. A launch takes 5 to 100 ms once, 130 to 180 ms for one tour of Jool's moons (in the tests, on the PC; in the game about half as long again: 60 to 85 ms for the tour of `RACE-56` in the tests, 91 to 124 on average and 175 at most in the game). How many are told
  must not hang on how fast a PC is (a list that ended at two launches over 100 ms gave a ship of `RACE-56` two launches by chance, 103 and 101 ms). So two in a row over 150 ms only cut the list short: the loop is told with them, since a visit to the Space Center may be short, and once it is told
  the list goes on to twelve, one launch in five looks after a long one, one ship after the other (nothing is said of a loop while one of its ships is being read); the next visit goes on with the ship that is short. Two in a row over 500 ms end it until the next has left. One alone may be the first since KSP started, or a pause of the game. All twelve are read when the loop is shared for the first time and when 4 are left. In every other scene two are
  enough: they are launches of the shared row, so the loop is the shared one; and two of a route that sends no ship now (`LaunchList.FewAreEnough`). 1.2 to 7.2 KB a launch.
- *How exact:* 3 launches, 50 dates each and 5 of each stage, through the written file and the loader, against the owner's own ghost: 6 mm at most, half way too, and 0.11 m on one
  (`eve-gilly`, on its way round the Sun). The arcs of another launch, an orbit a thousandth too wide, a turn or a hanging place one degree off are 800 km to 15 million km off.
- *Refused, with the reason:* 16 `station` (pull request 3); 13 `shorter-than-the-flight`: round one planet, launched again before it is over, so one recording is drawn several times in one ship's row; it takes a
  row for each ship under way, as here; 2 `tour` (each launch is searched for); 2 `tilted-turn` until pull request 5 (`minmus-duna`, `minmus-kpark-duna`: a turn about another axis than the body's, which a
  stretch cannot say); 1 `waits-between-two-bodies` (`interbody-route`: the own game draws the ship on a line between two samples over two bodies, 8.7 million km from Duna, so there is no place to tell).
- *Not proven yet:* how it looks in the game.
- *Lane:* `RACE-48-friends-duna-loop`, LIVE-PROVEN 2026-12-27 on b5849aa7f6. No committed loop to Duna has two ships under way at once, and one to Duna and back is refused (`tour`), so its folder
  is a made-up flight that stays there, looped and shared by the export itself (`FlownLoopFolders`). The size and the node of each launch's arc are in the lane's patterns.
- *Proof:* `LoopRules/LaunchStretchesTests`, `LoopRules/LaunchListTests`, `StandingLoopLaunchesTests`, `LoopLaunchesTests`, `RivalListedLaunchTests`, `RivalStoreBuildTests`.

**As built, stations** (2026-12-27; pull request 3; design 6.1 `LOOPS`, 7.7)

- *The form:* the viewer's copy of a launch gets the stretch beside the station written out as ordinary samples over the ground when the copy is made
  (`RaceWorld/RivalFlight.Beside.cs`). Nothing is hooked into a frame, the engine or the map, so there is no place where a vessel of the local game could be asked.
- *What a row says more:* `BESIDE` in a SHIP (`RaceCore/StandingCodec.LoopBeside.cs`): the flight that left the station, the station's orbit, the ship's places in its axes
  (thinned to about a centimetre near the dock), when it comes over from its own path and leaves again, and the station's orbit when the ship was recorded.
  The last is needed because the own game aims the coasts before a dock anew for each launch and moves what is flown between them along with the station
  (`Missions/StationApproachCoast.cs`): without it the ship was up to 29 km off on the last lap.
- *Which station:* the leftover of that flight as this viewer draws it. One that is not shown, or is over 50 km from the row's, is taken from the row.
- *Said now:* 46 of the 76 committed loops (42 before): `bdock`, `bdock-second-dock`, `bdock-relative`, `depot-route`. Refused with reasons of their own:
  `starts-at-a-station` 7, `led-along-the-station's-orbit` 4 (Duna, Ike), `tilted-turn` for `minmus-station` until pull request 5. Also refused, with no committed loop for it: a station on the
  ground, a ship that flies its way faster or slower to meet the station, one docked for over half an hour, no known place beside the station.
- *Proof:* `LaunchListTests` (partial `.Station`): the rival's ship from the written and read-back standing against the owner's, three launches, 50 dates and more: within 0.12 m.
  In `depot-route` the depot is up to 4.4 m off for some seconds: the own game places it beside a ship that has samples 3 s apart, the rival has the depot's own.
  At the dock within 2 mm of the station the viewer sees, also when that one stands 0.05 degrees further on; one on the other side of the planet is not taken.
- *Not proven yet:* the game itself, and how it looks when a station's files are opened after its ship's.
- *Lane:* `RACE-46-friends-station-dock`: green (run 2026-12-27_1351). No committed loop goes to a station and comes home, so its folder is a made-up flight, looped and shared
  by the export itself (`FlownLoopFolders`). The in-game cell `RaceRivalDock` watches the last 100 m and the dock from the player's own ship, which has the station's
  persistentId: the rival's station was given the one that stock's Jumping Flea is saved with.

**As built, supply routes** (2026-12-27; pull request 4; design 4.3, 7.7)

- *The same rows.* The scenes hand the missions they planned to the reader, those that the routes fly among them (`PlannedLoops.Missions`). A route is always told launch
  by launch, also one whose loop would be "even", because each launch may stay home. Nothing in the file says that a row is a route.
- *How it is known what stays home:* the route's own launch check. `RouteDepartures.StayedHome` gives the launches that did not leave: those held now, and those
  in `Route.LaunchesAtHome` (one entry for all that stayed home in a row, so a jump over months forgets none that was told ahead; the newest 100 entries), not saved and read by nobody else, because in fast warp several are checked between two looks of the exchange. `RouteDepartures.SendsOn` says whether
  more are to come: the route is switched on, its newest launch left, and no pause waits for a run to end. `RaceCore/LoopDepartures.cs` takes both out of
  the plan and out of the row that is there. A route that waits keeps its row open with the launches that flew, so a launch that leaves again goes on in it.
- *Pause, "Send once", delete:* a paused or deleted route has no unit in the scenes, so its row closes at the next look, a second later at most outside the editor; the ship under
  way is gone then, as in the own game. A route whose pause waits for a run to end, and one that is sent once, tells only the ship under way.
- *A station off its orbit* (`RouteStationOrbitGate`) takes the route's mission out of the scenes, so the row closes too, and a new one begins when it is back.
- *Looped and a route:* the game never has both. `RouteTreeGuard` binds the flight to the route and takes the loop off. Should both ever be on, `MissionLoopUnitBuilder.Build` gives the
  ships to the loop, and the reader tells the flight once, as that loop.
- *Told now:* 49 of the 163 routes that the 76 committed flights (4 of 16) and the forged ones (45 of 147) offer. Left out, with the reason in the log: `starts-at-a-station` 41,
  `station-on-the-ground` 30, `tilted-turn` 24, `hides-parts` 13, `led-along-the-station's-orbit` 4, `tour` 2. Eight of those that are told lack some launches (`launch left out`).
  Stations of the Mun and Minmus are among the 49 where their launch needs no tilted turn; nothing was built for them.
- *Two mistakes of the reader, found with the forged flights* and there for loops too: a ship that goes round an orbit while the clock stands was told as flying on in its recording
  also past its end (up to 1,440 km off); and while a ship comes over to the station from its own path, that path was told as recorded and not as aimed (0.2 to 140 km off, for
  up to two minutes before the dock). No committed loop had either.
- *How exact:* every one of the 49, three launches, 50 dates each, through the written file and the loader, against the owner's own ghost: 0.52 m at most, 31 of
  them within a centimetre; 19 m where a ship hangs in space (`kerbin-ground-gilly-base`), 168 m in the 10 s after a dropped stage's last sample. At the dock within 2.6 cm of where
  the ship was beside its station, by the station the viewer sees.
- *Proof:* `Logistics/RouteLaunchesToldTests` (three times 1,000 random days through the game's own route tick: full, sending again, paused, on again, deleted, warps over several launches),
  `LoopRules/LaunchListTests` (partial `.Routes`: every route that is told, the words that never stand in the file, the own game and its saved routes unchanged).
- *Found by the lane's folder, mended:* by the date the route was switched on, one ship of some was left out: the last instant of its aimed coast read as beside the station already
  (the game rounds the date the way over begins at), or it met the station two ten thousandths of a second off. Proof: `EveryShipOfARoute_IsTold_WheneverTheRouteIsSwitchedOn`.
- *Still left out, one by one* (49 routes, five dates each to switch on, about 45 launches each): to a station round the Mun three of four (`tilted-turn`), round Kerbin about one of twenty
  that meets its station up to 3 s early or late (`faster-or-slower-to-its-station`).
- *Lane:* `RACE-47-friends-supply-route`: green (run 2026-12-27_1422). Its two folders are a made-up flight sent as a route and shared by the export itself at each change (`FlownLoopFolders`):
  switched on, the second ship held, the third gone, paused. The run of a route ends at its last dock, as in the own game, so the ship is gone there and the cell `RaceRivalDock` watches it up to that date.

**As built, stations on a tilted orbit** (2026-12-27; pull request 5; design 6.1, 7.7)

- *What was missing:* a launch to a station round another body is turned into that station's orbit first, about an axis that is not the body's pole, and then about the pole. Only the second
  turn was in the file, so such a launch was left out (`tilted-turn`): three of four ships to a station round the Mun, nearly all to Minmus, Duna and Jool.
- *Now* a `LAUNCH` says that first turn, once for each body (since pull request 11 as often as the launch needs): `tilt = Minmus -2.22 -59.77 10.58` (latitude and longitude of the axis, degrees). It is said in space at the date of the launch, so it is the
  same for every part at that body. The reader (`LaunchStretches.cs`, `TryReadTilt`) takes it from the launch's own trajectory; orbits of the launch are told turned already.
  `tilted-turn` is still the reason where a ship stands on the ground of a body that is turned so (and was, until pull request 11, where one launch has two turns at one body).
- *Drawn:* `RivalFlight.Launch.cs` turns samples and recorded orbits by it before the pole turn, `RivalFlight.Beside.cs` the way to the station.
- *Told now:* 75 of the 167 routes that the 76 committed flights (20) and the forged ones (147) offer, 23 of them by this. Left out: `starts-at-a-station` 41, `station-on-the-ground` 30, `hides-parts` 13,
  `led-along-the-station's-orbit` 6, `tour` 2. Of the 76 loops 49: `minmus-duna`, `minmus-kpark-duna` and `minmus-station` are new.
- *A mistake found on the way,* there for every loop that leaves a station again: read before the first launch, the ship was told as staying beside the station to the end of its recording, while the game
  lets it go over to its own path (95 m off in the last seconds). `TryLookLeaving` asked what the scenes drew then, and asks the row now.
- *How exact:* each of the 75, three launches, 50 dates: 1 m at most, but 5 m for `depot-route-recorded` (as before) and 7.8 m for `minmus-station-recorded`, where a ship that waits on a parking orbit
  goes round 7.8 m beside it in the own game and on it for a rival. At the dock within 0.1 m of where the ship was beside its station.
- *Lane:* `RACE-49-friends-mun-station`, green on its third flight (2026-12-27_1622): a looped made-up flight to a station round the Mun, beside the player's ship. Its fourth launch is turned by 0.86 degrees; without that turn
  the ship would be 3000 m from the player instead of 1200 m on its way over. A tilt of many degrees (Minmus, Duna, Jool) no lane sees; since RACE-50 the teleport can make such orbits.

**As built, a start at a station** (2026-12-27; pull request 6; design 7.7)

- *What was missing:* nothing but the leave to tell it. The reader refused each launch that starts at a station, because the own game may read that station further along its orbit than it stands
  (`StartStationPhase.LeadSeconds`), where no rival sees it. In every loop and route that is told that lead is 0: the launches leave on whole laps of the station. A launch with a lead of a
  millisecond or more is still left out (`led-along-the-station's-orbit`). Two recorded loops have one, up to 1.75 s (`bdock-redock-transfer`, `station-trio`); they are left out for
  flying faster or slower too.
- *A ship recorded beside a station that another ship of the flight docks with* is told too, not only beside its own.
- *Told now:* 90 of the 167 routes (15 new) and 51 of the 76 loops (`station-direct`, `station-phasing` new). Left out: `station-on-the-ground` 39, `hides-parts` 27, `led-along-the-station's-orbit` 6,
  `faster-or-slower-to-its-station` 3, `tour` 2. Many of the 41 that started at a station have another reason too, which is now the one that is given. Five loops that start at a station fly faster or slower to the next one.
- *A mistake found on the way,* there for every loop that docks: how long a ship stays docked goes by the launch, and the limit of half an hour was held against the plan. With the first station 60 degrees
  further on, a launch stays docked for 31 minutes, and the rival's ship vanished for the whole stay: its copy has a limit of samples of its own. Both limits are one now
  (`LoopStationAnchor.MostBesideSamples`), asked for each launch: a lap docked, up to 1,300 km over Kerbin. Such a copy takes 60 ms once (mono, in the tests).
- *How exact:* three launches, 50 dates: 0.4 m at most, at the dock within 0.1 m of where the ship was beside its station; the same with the first station moved by 0.6 and 20 degrees, and by 60 for a loop.
- *Proof:* `LoopRules/LaunchListTests` (partials `.Station`, `.Routes`), `LoopRules/LaunchStretchesTests`. *Lanes:* RACE-50 (green 2026-12-27) and RACE-51 (green 2026-12-28), both routes that start at a station.

**As built, bases on the ground and docks on the way** (2026-12-27; pull request 7; design 6.1, 7.7)

- *A base* needs nothing in the file. While it stands where the recording left it, the ship that leaves it is on its own path in the own game too, and that path is told. A base that was moved
  takes the ship along in its owner's game (`RelativeAnchorResolver.TryBindLiveLaunchMatchedAnchorPose`), so such a launch is left out (`station-on-the-ground`): when the ship is more than 5 m, and 1% of its distance,
  from where the real base would have it. The place compared is the one the game draws by: the base's `vesselTransform` with its attitude over the ground. A ship that lands at a base is drawn
  where it was recorded, wherever the base stands now, and is told so.
- *A dock on the way:* while the ship is docked there its recording has the station too, and the own game hides the station's parts (the station stands there by itself). A row says which:
  `HIDES { recordingId ...; parts = <the part numbers of the shared craft> }`, once for the loop, 2,000 parts at most. A launch of the rival's ship then begins with those parts taken away, as an event like any other
  (`InventoryPartRemoved`), so the ghost code knows nothing of it. The recorded flight itself keeps them.
- *Told now:* 146 of the 167 routes (56 new) and 51 of the 76 loops. Left out: `stays-long-at-its-station` 6, `led-along-the-station's-orbit` 6, `faster-or-slower-to-its-station` 4,
  `beside-another-ship` 2, `tour` 2, and `gilly-base-pol-station`, whose made-up burn from Gilly has an orbit that no reader takes (`trajectory-bad-orbit`).
- *How exact:* three launches, 50 dates: 0.9 m at most, but 1.9 m for two landers that leave a station low over Duna, where the samples are 2 s apart.
- *Open:* a base that is driven away while its owner plays does not take back launches already told, before the loops are planned again.
- *Lane, green 2026-12-28:* `RACE-51-rivals-base-route`: a made-up route from a station down to a base and back, the base 314 m from the launch pad the player's ship stands on. The cell of RACE-46 watches the ship come
  down, dock and stay; it goes on now where one recording of a launch follows another.
- *Proof:* `LoopRules/LaunchListTests` (`AShipThatLeavesABaseThatWasMoved_IsNotTold`, `AShipBesideABaseThatWasTurned_IsToldWhereTheBaseHasIt`, `WhileDockedOnItsWay_TheShipIsDrawnWithoutTheStation`, `ToldRoutes`),
  `StandingLoopLaunchesTests`, `LoopLaunchesTests`, `RivalListedLaunchTests`.

**As built, long stays docked** (2026-12-27; pull request 8; design 7.7)

- *What was in the way:* a docked ship was written out whole, up to seven samples a second, so a launch docked for longer than about a lap was left out (`stays-long-at-its-station`).
- *Now* such a stay (more than 6,000 samples for all stays of a launch, a quarter of an hour low over Kerbin) has samples round the date that is shown only: 3,000 of them, a tenth behind it and the rest ahead, written again before the clock is
  through them (`RivalFlight.KeepNear`, once a frame from `RivalPlaces.Tick`). The lists stay the same ones, so ghost and map vessel stay too. The rest of the stay is the station's own orbit.
- *With a fast clock* (through 3,000 samples in fewer than 60 frames: above about 400 times low over Kerbin) nothing is written, and the ship is on the station's orbit: a few metres off, as far as it is docked from
  the station's middle, and it may be turned another way, since a ghost on an orbit flies nose first. The first frame after a jump in time shows the same.
- *Nothing new in the file.* `stays-long-at-its-station` is left for a ship that flies BESIDE a station for longer than a lap without docking.
- *Told now:* 150 of the 167 routes, the four new ones within 7 cm. Two more with a long stay (`kerbin-duna-tilted-station-base`, `duna-station-ike-station-kerbin-station`) turn a body's recording twice in one launch (`tilted-turn`).
- *Lane, green 2026-12-27:* `RACE-50-rivals-long-stay`: a made-up route between three stations on orbits tilted by 20 degrees, whose ship stays docked at the second for 34 minutes. The player's ship flies along on the
  station's own orbit (`CheatTeleport` takes `inc` and `lan`), and the cell of RACE-46 watches the dock, and the two docked after a warp.
- *Proof:* `RivalListedLaunchTests` (`DockedForWeeks_...`, `WithAFastClock_...`, `AfterItsStays_...`, `AShortStay_IsWrittenAtOnce`, `InTheScene_AShipDockedForWeeks_...`), `LoopRules/LaunchListTests` (`ToldRoutes`).

**As built, ships that hurry to their station** (2026-12-27; pull request 10; design 6.1, 7.7)

- *What was missing:* a launch may come to its station a little early or late. The own game then lets the ship fly the last part of its way faster or slower, and back to its clock after the dock
  (`LoopStationAnchor.ComputeFrameOnAxis`). Such a launch was left out (`faster-or-slower-to-its-station`): about one in twenty to a station round Kerbin, and every launch of five loops and four routes.
- *Now* a `LAUNCH` says it: `hurry = 1 -1.95 9604.8 11562.9`, the ship, the seconds it gains on its clock and between which seconds after the launch. All parts of a ship are told on that clock, so the way stays
  the same for all launches and only the `hurry` differs. The step is `StationHurry.Eased`, the same curve as the game's (`StationHurryTests` holds the two together).
- *Two stations close by:* in the five loops the ship leaves one station and flies to a second vessel a few kilometres off. It leaves the first by its own clock (`clock = ship`), a few metres further along
  than the real one, and comes over to the second from there (`from = 1`), as in the own game.
- *Drawn:* `RivalFlight.Hurry.cs` moves every sample by itself, adds more where two lie too far apart for that, and writes an orbit out as samples (1 m off at most), both only between the dates of a hurry: outside them a part is drawn as any other. At most 24,000 more for one launch, so that a damaged file costs a fifth of a second and not twelve; past that an orbit is not drawn and a line keeps the samples it was recorded with. A hurry of more than a day or from before its launch is refused. The map keeps the orbit in
  pieces and moves the ship in steps of a quarter of a second, as the own game's map does.
- *Told now:* 154 of the 167 routes and 67 of the 76 loops (56 until the loop rules of 1.0.7 came in, 2026-12-28: a loop near one planet has one ship under way). Left out for this reason now: a ship that has to hurry while it waits, or by so much that its clock would nearly stand (`hurries-while-it-waits`, `hurries-too-much`).
- *How exact:* three launches, 50 dates and ten more in each hurry: 0.9 m at most, 2.2 m for `station-trio` as a route while the ship comes over to a station 10 km away; within 300 m on the map (an eighth of a second).
  At the dock within 0.1 m of where the ship was beside its station.
- *Two mistakes found by the tests before it was shared:* a coast whose section has samples and an orbit was moved by its samples, which the scenes do not draw (17 km off); and the map had one orbit for a coast with the end of one hurry
  and the begin of the next in it.
- *Proof:* `StationHurryTests`, `StandingLoopLaunchesTests` (`AShipThatHurries_...`, `AWrongHurry_...`), `LoopLaunchesTests` (`ALaunchThatHurriesOtherwise_...`), `RivalListedLaunchTests` (`AShipThatHurries_...`),
  `LoopRules/LaunchListTests`, `LoopRules/LaunchStretchesTests`. `RACE-58` shows it in the game (green 2026-12-29).

**As built, ships led in along their station's orbit** (2026-12-28; pull request 10, #3934; design 6.1, 7.7)

- *What was missing:* where a launch comes to a station of another planet or its moon, the own game leads the ship in along the station's own orbit (`FramesAlongOrbit`, `StationApproachGuide`): it keeps how far it was
  ahead or behind along the orbit, so that it does not cut through the planet. Such a loop or route was left out (`led-along-the-station's-orbit`): four loops and six routes.
- *Now* a `BESIDE` has that way: `along = <recorded date> <away from the planet> <forward> <out of the plane>`, metres, thinned to within a metre near the station and to a millionth of the distance farther away
  (`LaunchSide.SameAlongPerMeter`). The places in the station's axes (`at`) begin where the lead ends. The ship may still be on an orbit of its own there; that orbit is told too, for its attitude.
- *Drawn* by the own game's code: `BesideStation.Way` is the same `LoopStationApproachFrame`, placed with the station's orbit of that launch.
- *Told now:* 71 of the 76 loops and 159 of the 167 routes. Left out: two tours, two that fly beside another ship, two turns at one tilted body, one bad orbit, `refly-autopilot`, a base on the ground.
- *How exact:* three launches, 50 dates: within 1.5 m. `duna-two-stations-recorded` as a route waits in space for 30 days round Kerbin; there the ship is up to 5.5 km off, between two of its 7,200 samples (1.4 km with twice
  as many). Nobody is near it there, so the limit stays.
- *The same loop:* the way in is read off the orbit the station is on at the time, and that is never quite the same again once the station was loaded. So a share compares it by place, within 0.1 degrees as seen from the
  ship, and a launch to any station may arrive up to a second and a thousandth of its orbit elsewhere (`LoopLaunches.StationSeconds`). Before, each visit to the station wrote the row anew.
  Since 2026-12-30 the orbits of the station and of the ship's coast to it are compared by where they lie too (`SamePlaceOnOrbit`), not angle by angle: near the equator, or on nearly a circle, a shake of a
  metre turns single angles by far more than 0.01 degrees. The coast ends at the station, so it is held to as much as the station (size and shape to a thousandth, place to 0.1 degrees). The orbits are found by the part that flies them, not by their number: one station's orbit can stand twice in a launch. The end of a late ship's hand-over may differ by 2.7 s, which is what one second of lateness makes of it.
- *Proof:* `StandingLoopLaunchesTests` (`AShipLedInAlongTheOrbitOfItsStation_...`, `AWrongWayAlongTheOrbit_...`), `LoopLaunchesTests` (`AShipLedInAnotherWay_...`), `LoopRules/LaunchListTests` (`AStationThatShookALittle_...`), `LoopRules/LaunchStretchesTests`.
  `RACE-59` shows it in the game (green 2026-12-29).

**As built, the last shapes** (2026-12-28; pull request 11; design 6.1, 7.7)

- *What was missing:* what the parts before had left out: loops and routes past other planets, or out and home again (a tour), whose launches are searched for one by one; two turns at one tilted
  body in one launch; two routes with a ship beside another ship, and one with an orbit that no reader took.
- *Tours:* the reader asks the launch itself for the path it draws (`ILaunchPath.Beside`, `LaunchStretches.OfTheWindow`), for the ship and for what it drops. A tour that goes round Kerbin before it leaves is told on
  the orbit it flies there (`ReadCircling`): that orbit is turned already.
- *While a launch is searched for:* each start of KSP finds the launches of a tour anew, for seconds. Until the search is past the clock the list counts as not read (`LaunchList.IsSearchedFor`), so the row
  the others have stays as it is; the other loops are read meanwhile.
- *Two turns at one body:* a `LAUNCH` may have several `tilt` lines for one body, and a part names the one it takes with a seventh word. The first needs no word, so rows as before read as before.
- *Beside another ship:* where a recording names the ship beside it by its number in the game alone, the own game draws the ship on its own samples (`ForeignAnchorSection`), so it is told, whether that other
  ship is still there or not (`IsBesideAKnownShip`).
- *A station that is gone or was moved:* `WithItsStationMovedOrGone_AFriendSeesTheLoopGoOn_AsItsOwnerDoes` flies the loops with their station lost, and 60 degrees further along its orbit. A loop goes on without it, and
  a friend sees it as its owner does. Over to a station that far away the ship crosses hundreds of km in 20 s; there a friend's copy is up to 180 m beside it, 0.03% of the way, and within 2 cm once it is there.
- *The orbit:* a fast pass of a very light moon has an axis of less than a metre on a path of kilometres. The own game measures such a path by its lowest point, and `StockOrbitLimits` does the same now, down
  to a thousandth of a millimetre; stock's solver ends there within a few steps (`AFastPassOfALightMoon_IsSolvedInAFewSteps`).
- *Told now:* 73 of the 76 loops and 167 of the 168 routes (one more than the parts before counted). Left out: `station-stay-recorded` as a route, `refly-autopilot` (`shorter-than-the-flight`), `rover-relay-c`
  (`station-on-the-ground`) and `interbody-route` (`waits-between-two-bodies`).
- *The one route left:* its ship waits for its station while it is on the way over to it from the one it left. The own game draws it round an orbit then and part of the way over at once, up to 10 km beside that orbit.
  Told as that orbit alone, the ship would jump by as much when the wait begins, so it stays out (`beside-another-ship`).
- *How exact:* three launches, 50 dates: the tours within a millimetre, the route home by the first station within 4 cm.
- *An orbit that is only turned:* a turn about the pole gives an orbit other last digits, and which ones hangs on the angle and the machine. Up to 1e-9 degrees of tilt and lowest point are rounding, so the launch is
  told on the recorded orbit with a turn at every angle (`LaunchStretchReader.TryRecordedTurned`); held to the digit, the same launch was told now that way and now on an orbit of its own.
- *A mistake of the test, not of the game:* the probe that stands for the own game did not turn a dropped stage of a tour with its launch, as `GhostPlaybackEngine` does (`TakesLaunchCut`), and had it 136 degrees away for 7 s.
- *Proof:* `LoopRules/LaunchListTests` (`ToldRoutes`), `LoopRules/LaunchStretchesTests`, `StandingLoopLaunchesTests`, `LoopLaunchesTests`, `RivalListedLaunchTests`, `StockOrbitLimitsTests`. `RACE-53` flies a route past Eve to Duna (green, run 2026-12-28_1700); no lane shows two turns.

**As built, main's loop rules of 2026-12-28** (merged that day; design 7.7)

- *What changed in the own game:* a ship that leaves its station flies a coast aimed from where the station is now (`StationLeaveCoast`), a way down may begin beside the recorded place (`WayDownCoast`), and a landing
  past a moon meets that moon at every launch (`MoonArrivalAim`), with what the ship lets go on the way.
- *Told by the words there are:* an orbit of a launch is told as before. A sample that the launch puts on an aimed coast is told to be on it, and one that moves along with something (the station it leaves, the coast it comes
  down from, the ship that let it go) as beside a station that nobody sees, by its two orbits, then and now (`then` in a `BESIDE`), both by the clock of the ship (`clock = ship`), which may hurry. Nothing new in the file.
- *Not shown for some seconds:* a stage whose ship was recorded on no orbit when it let it go. Its place could not be told, so it appears once it is on its own orbit; the log says `let go past a moon, not shown until on its own orbit`.
- *Told now:* 74 of the 76 loops. *How exact:* the stages within a metre of where their owner sees them.
- *Proof:* `LoopRules/LaunchStretchesTests` and `LoopRules/LaunchListTests` over the committed and made-up flights, among them `WhatIsLetGoOnTheWayPastAMoon_...` and `AFriendSeesWhatIsLetGoPastAMoon_...`. No lane shows such a landing yet.

**As built, main's stations that moved, of 2026-12-30** (merged that day; design 6.1)

- *What changed in the own game* (`docs/dev/route-and-loop-rules.md`, "The limit"): a flight with several docks flies a coast of its own to each, and a ship that no coast brings to its station keeps its path and slides over in the last
  minutes, by at most 30 m/s. The same on the way out.
- *Told by:* the approach of the recording that docks (`StationApproachCoast.AimedApproach.Of`), and two new words in a `BESIDE`: `slides` and `slidesBack`, the dates between which the ship goes from its own path to where it is moved with
  the station, or back. The rival's game works the place out with the own game's formula (`StationSlide`, which hangs on no plan of a loop). Where the recording has an orbit, the slide is told as the arcs the own game flies.
  A third word, `ahead`: the own game may aim a launch at the station as it stands a part of a second earlier or later (0.16 s, 84 m, at a pushed station round the Mun), and the ship comes to its real place in the last seconds. Untold, a
  rival saw the ship jump by 20 m where the arcs end.
  *A station pushed while the ship is on its way there* (2026-12-31): the ship flies on to where the station was, and comes over to the real one in its last minutes. That is told as two `BESIDE`: the orbit the ship is aimed at, which nobody
  sees, and the real station with `from` = that one. With only the real one told, `ahead` counted laps of two different orbits, and a rival saw the ship 30 to 500 km off (`LaunchStretchReader.AimedAt`).
  Only for a ship that flies on by the plan it left on (`fliesOn`): a station that shook a few metres makes no new plan, and its loop stays the row that was told.
- *A ship that circles right after its undock* (main's PR 4166, 2026-12-31): the own game keeps it beside the real station up to the wait, and moves it over to its orbit during the wait. That is told as `aside` in the `LAUNCH`
  (`Core/ShipAside.cs`): how far off its orbit the ship begins, and from when until when it moves over. The rival's game keeps the orbit and draws the ship joined to it (`OrbitPointJoin.TryBuildAside`), so nothing is written out as
  samples. Untold, a rival saw the ship jump by 57 to 63 m at the undock. On the rival's map the ship is on the orbit itself, off by as much. A launch to come is read with the stations as they are now, apart from what the scenes
  draw (`BesideStationPaths.ReadAhead`). A row stays the same for up to 100 m of difference: a loaded station shakes and turns.
  `RACE-63` is made to show it in the game (made-up flight of `FFL-187`, 327 m); green in KSP (run 2026-12-31_0601).
- *A ship that waits at each stop round one moon* (main's PR 4197, 2026-12-31): nothing new is told, a launch is looked at through the own game's drawing code whatever planned it. `LaunchListTests` holds the eight new made-up flights to
  the owner's view, as loops and as routes, five of them also with their stations pushed while the ship is docked or on its way.
- *A ship's hull on its orbit, and a station docked with twice* (main's PRs 4203, 4206, 4214 and 4215, 2026-12-31): a rival's coasting ship is turned about its centre of mass like the owner's. That place is read from the shared points alone
  (`OrbitPointJoin.TryMassCentre`), so nothing new is told; `LaunchListTests` holds it to the recording's own on every flown flight and route (2.4 cm apart at most). 
  On an orbit aimed anew the owner's game keeps the root part on the orbit (main's todo HULL-ASIDE-IN-MID-COAST), a rival's the centre of mass: a ship's length apart at most, on a coast no player can compare side by side.
  The target marker of a rival's ship sits on its hull (`GhostHullMarkerPass.PutRival`).
  A launch asks of each stop by itself if the station is where the recording left it (`StationsAsRecordedAt`), as the drawing does. Main's four new flights, and loops back at the station they started from with that station pushed, are held to the owner's view.
- *Several ships under way when a station is pushed* (main's PR 4194, 2026-12-31): each keeps the waits it left with, and a hard push may add a ship. A rival sees every ship of the flights to two and three
  stations round Jool's moons where its owner does; right after an undock up to 3.2 m beside it, because the owner's ship is drawn on the straight line between samples 2 s apart and the rival's on the orbit.
- *A ship that leaves a pushed station after a long stay* (main's PR 4190, 2026-12-31): the station may stand anywhere on its orbit by then, and the own ship slides back to its own path the way round it began, or circles beside it first.
  The way round is not told: the rival's game works it out from the two orbits of the station that are told (`Trajectory/StationWayRound.cs`, the own game's class). The waiting aside is told as `circlesAside` in a `BESIDE`
  (`Core/StationAside.cs`, shared by both games), one `BESIDE` for the way there and one for the way back, which also carries what a way down moves that path by. Untold, a rival saw the ship up to 1,490 km off for the 20 seconds of a burn, and
  a supply route that lands after such a wait was missing one launch. Also mended, older than that: in the last hundredth of a second of a slide the ship was shown turned the wrong way, up to 1,100 km off for one frame. Test
  `AfterALongStayAtAPushedStation_ARivalSeesTheShipLeave_AsItsOwnerDoes`, seven flights within 5 m; from a burn to the coast after it up to 20 m for a tenth of a second.
  `RACE-64` is made to show it in the game (made-up flight of `FFL-184`); green in KSP (run 2026-12-31_1104).
- *A ship on its way when its station is pushed* (main's PR 4176, 2026-12-31): the own ship goes over to its new path bit by bit (`PathCrossOver`), or a supply ship whose launch the push took from its route ends its run as it left.
  A rival sees both. The way over is told as orbits of that one launch, the arcs its owner's ship is on (`LaunchStretches.CrossOver.cs`), so the files have no new key; the run that ends is told as a loop's is (`LaunchList`), and which launches of a route
  stayed home is asked by their dates. A way over of up to 200 m is not told: visits shake a station by as much, and each would write the loop anew. Also mended: a long tour whose comparison with what is told took 5 ms stopped being read (`ReadLaunches` times the reading alone). A launch whose way over
  takes more arcs than are read is told without it: that ship is on its new path at once. *Left:* where the ship goes over while it climbs or burns, no orbit has it: a rival's ship is on the new path at once, a minute or two early (todo MP-RIVAL-GOES-OVER-IN-A-CLIMB). Tests
  `WhenItsStationsArePushed_ARivalSeesTheShipGoOver_AsItsOwnerDoes`, `WhenAStationIsPushed_AFriendIsToldWhatItsOwnerSees`.
- *A coast flown without time warp* (2026-12-31): it is recorded in samples, and on a launch that aims the coast anew the own game moves them onto the new orbit. A rival has them where they were recorded, so its ship
  jumped aside there, 30 to 5,000 km on the way to or from a moon. Such a stretch is told as the orbit now, where the moved sample lies on it within a metre (`LaunchStretchReader.TryLookOnItsCoast`; no new key). Found with
  `ForgeWriter.SamplesInCoasts`, which records part of every coast of a made-up flight that way. Tests `ARouteWithCoastsFlownAtNormalSpeed_IsWhereItsOwnerSeesIt`, `ALoopWithCoastsFlownAtNormalSpeed_IsWhereItsOwnerSeesIt`.
- *A way in and a way out to other planets' stations* (main up to #4272, 2027-01-02): a launch to another planet slides over to its station although that may be on a wholly different orbit by then, and a
  ship that left a station goes on with that in its next recordings. The first is told by `wayIn` in the `BESIDE`, the second by what the ship's own game says of it (`BesideStationPaths.TellLeave`, `GoesOn`). What a ship did beside a
  station (coast, burn, approach) is carried to the rival's copy, because the way between two samples hangs on it (`CoastArcScope`). Tests `AFriendSeesTheShipsOfEachRoute_WhereItsOwnerDoes`,
  `WhenAStationIsPushed_AFriendIsToldWhatItsOwnerSees`. Todo MP-RIVALS-BY-MAIN-6EF6.
- *Proof:* the routes of `LoopRules/LaunchListTests` (several stations), and its rows with a station pushed by 10 to 28 km.

**As built, no blink from one recording to the next** (2026-12-27; pull request 9; design 7.7, todo MP-RIVAL-SEAM-BLANK)

- *What was seen:* a rival's ship was gone for some frames wherever one of its recordings ends and the next begins. On a route that is at every landing, dock and undock.
- *Now* `RivalSeams` tells the rival engine what the player's own lane tells its own: a piece of one craft takes over the ghost as it stands, and at a dock, an undock or an EVA the ending ghost is drawn on until
  the next ones are built. It reads the chain and the branch points of the shared tree file, so nothing in the files is new and flights shared before gain by it too.
  A loop has no place for the recording of two docked ships; it is looked through, so a ship leaves its station without a gap as well.
- *Proof:* `RivalSeamsTests` (the same answers as `SeamCarry.BuildLinks` over one list of recordings), `TheShipGoesOn_*` in `Race46/49/50/51LaneLogTests` over the folders of those lanes. *Lane:* RACE-51 counts every frame without the ship: none in 2,271 (green 2026-12-28).

## 5. Two copies in place of a second person

The owner has nobody to play with yet (2026-12-26). Until he has, two copies of KSP on one PC play the second
person's part, as far as that goes: three new pairs of lanes, flown by the parallel runner as RACE-13 is.

### What a second person would show

"Lane": a lane that has flown proves it. "New pair": one of the three below. "People": only two PCs or two people can.

| What | Mark | By |
|---|---|---|
| One creates on the pages, the other joins on the pages while that game runs | new pair | RACE-30. RACE-19 has the pages with one player in turn, RACE-13 two games without the pages |
| The other's flight is there at its own game date, and climbs while this player stands on the pad | new pair | RACE-30, both ways. RACE-3, RCB-1 and RACE-12 have it from a folder that lay ready |
| At the same pace the other's flight has always just been missed | new pair, in part | RACE-30 has the way out: whoever is behind in game time sees it. That it is missed otherwise is a rule, seen in the code |
| A normal game, not a test game | new pair, in part | RACE-30 makes and joins one. No harness flight scores there: the owner's one flight |
| Both take the same first at once, one retakes it, the other is told without pressing anything | new pair | RACE-31. RACE-7 and RACE-25 have each half against a folder that lay ready |
| Two folders that a program keeps alike: files late, out of order, half written | new pair | RACE-32 in chosen states and by itself, RACE-31 during a whole flight |
| Turn after turn over an evening, one leaves and comes back | new pair | RACE-32, four turns. An evening of hours: people |
| Two games write into one folder in the same second | lane | RACE-13 |
| Holder change, retake, no retakes, a Re-Fly seen by the other | lane | RACE-7, RACE-25, RACE-26, RACE-27 |
| Folder gone, own files deleted or changed by others | lane | RACE-8 (offline by a switch; a folder really renamed is not flown) |
| Conflict copies, broken and newer files of the other | lane | RACE-2, from a fixture; the names real programs give: people |
| KSP killed while it shares or takes in | simulator only | T-02's cut writes. A pair could do it, once the harness can kill one half on purpose |
| Three or four players in one game, each at their own space center, with a winner at the end date | new game | RACE-34 and RACE-35, below: scripted flights, the players taking turns |
| Weeks of flights, hundreds of files | lane, green `2026-12-27_0212` | RACE-38: thirty flights of three rivals taken in at one look, over a hundred files, from a made-up folder |
| OneDrive, Dropbox, Google Drive, Syncthing: waiting times, online-only files, files held open | people | step S8 |
| A folder shared for viewing only, a paused or full sync program | people | S8; the game cannot tell |
| Two clocks, two operating systems, a network drive whose PC sleeps | people | the owner list of `test-and-harness.md` section 1 |
| Whether the first lines explain how to connect, a pasted path, the start in the dark | people | R7-01 and R7-02 change the words; the pictures of RACE-30 show them |
| Whether it is fun when the other's flight comes in | people | the evening itself |

### The three pairs

All six halves are `operator`, on `stock-tree`. All three are green (2026-12-27).

| Pair | What happens | Folder |
|---|---|---|
| RACE-30 a/b, the first evening | Ana makes a normal game on the pages, Bob joins on the pages. She flies at 600 s with an engine that burns; he stands on his pad and sees her climb. He flies at 1200 s and she sees him | one, as RACE-13 |
| RACE-31 a/b, the same first retaken | Ana reaches space and orbit on day 3, Bob has played on to the same day; he rewinds to day 2, reaches both and holds them. Ana waits at her Space Center and the look of the minute tells her | one each, the client runs during both flights |
| RACE-32 a/b, two synced folders | Ana's flight reaches Bob as a standing without files, then half written, then whole, and the game is asked each time. Then four turns with the client running by itself; Bob goes to the main menu and comes back | one each |

The client between the two folders is `harness/lib/foldersync.py`, new, with the harness step `folderSync` and
`[fixture.race] sharedFolder = "pair-synced"` (`harness/README.md`, "A folder each, and a sync client between them").
Nothing in the game changed for it.

### How to fly them

On the PC, with no lease live and the machine lock free: a pair needs the whole machine. From `harness/`, in a
worktree whose `Source/Parsek` is built in Debug and whose `Source/Parsek.Tests` was built before the DLL is deployed (a later
build of it makes another DLL, and the runner refuses copies that differ):

```
python missions/bootstrap_venv.py                       # once a worktree; RACE-31 flies by kRPC
python provision/provision.py --profile stock-minimal
python provision/provision.py --profile stock-tree
python provision/provision.py --profile stock-tree --copy 2
python tools/parallel_runner.py run --name race-32 --ids RACE-32a-two-synced-folders --slots 2
python tools/parallel_runner.py run --name race-30 --ids RACE-30a-first-evening --slots 2
python tools/parallel_runner.py run --name race-31 --ids RACE-31a-same-first-retaken --slots 2
```

Naming one half brings the other. Expected, not measured: 7 to 9 minutes, 5 to 7, and 28 to 34 (two orbits with return,
one after the other), about 50 minutes in all. RACE-32 goes first: it is short and proves the client. Do not touch the two windows.

### What to read afterwards

- A red half: the readings are written in the head of the `a` file of each pair.
- `INVALID(partner-lost)` in one half: the other half stopped first; read that one.
- The pictures `race30-live` and `race30-space-race` of both halves show what each player saw.
- `python tools/flight_efficiency.py` once each has flown.
- `[expectations.race.structure]` reports only; RACE-31 and RACE-32 can arm it after two readings that fit. RACE-13 armed it so on 2026-12-31.

### As built (2026-12-26)

- The patterns of all six halves are held against sample lines by `harness/lib/test_race_pair_lanes.py`; for each one at
  least one defect turns it red. RACE-32's sample is what the game's own exchange, import and board wrote when its steps were played
  over two folders with the real client between them, without KSP. In the state without files Bob keeps the older
  standing (`still arriving`), half written he has 0 of 3 files and Ana is not marked, whole he has 3 of 3.
- Not built: a pair that kills one half while it shares (the harness has no step that kills KSP), RACE-8 with a folder
  really renamed, the two-month folder.

### Games of two, three and four scripted players

The owner, 2026-12-26: "you should know that we will do as much of the initial multiplayer testing locally, using the
auto-flights system with 2, 3, 4 players which will basically be scripted flights :)". So these games come before the
evening with a second person, and what they find is repaired first.

The players never have to be in the game at the same time, and a flight costs the same whether the others' copies run or not. So
only what needs two running games uses two copies (the pairs above); the rest is flown in turns, each player
with their own save, seat and suit colour, and the shared folder is handed from one to the next.

| Game | Players and flights | Copies that must be open together, and why |
|---|---|---|
| Two, live: RACE-30 to RACE-32 | Ana and Bob, see above | both, each pair: one flies while the other stands by, or the client works between two running games |
| Two, in turns: `race-mun` (flown 2026-12-24) | Ana at site 0 and Bob at site 2, ten turns to the Mun and back | none |
| Three: `game-three`, RACE-34 | Ana (site 0) flies the first orbit on day 4, Bob (site 2) on day 3, Cora (site 1) joins and flies it on day 2, all three WITHOUT the others' files. Then the three folders are put together and each looks once: Cora holds both firsts for all | none. The three first turns need nothing of each other, so they MAY fly at once on three copies, and so may the three looks |
| Four: `game-four`, RACE-35 | all four sites and colours, with an end date, see below | none. Turns 2 and 3, and 4 and 5, may fly side by side; the rest wait for a folder |

`game-four`, turn by turn:

| Turn | Lane | Who, and what they have of the others | What happens |
|---|---|---|---|
| 1 | RACE-35a1 | Ana, nothing | first orbit, day 4 |
| 2 | RACE-35b1 | Bob, Ana's files | orbit on day 3: he takes her firsts, then sees her ship from his pad |
| 3 | RACE-35c1 | Cora joins, Ana's files only | orbit on day 5: she takes nothing |
| 4 | RACE-35d1 | Dan joins, the folders of Bob and Cora put together | orbit on day 2: he takes both from Bob, then sees Bob's ship |
| 5 | RACE-35c2 | Cora, still without Bob and Dan | passes the Mun on day 7, first there |
| 6-9 | RACE-35a2, b2, c3, d2 | everything; the end date is reached | nobody flies. Each save must find the same final board: Dan wins, Cora has the Mun |

`harness/lib/raceboard.py` works the final board out from what stock awarded in the five flights and holds the
`Final board:` line of each of the four saves against it: holders, dates, winner, and that every player's share counted. Four
green looks mean four equal boards. It reads the points from its own table, so nothing pins a sum.

All flights are missions that have flown: CS-4 for the orbits, CS-4b and CS-5 for the Mun, `CS-5` or `CS-6` only as the way to
load a save for a look. The start is the committed folder `fixtures/race/campaign-start` with the save
`fixtures/saves/cs-career-mc1`; no fixture is new.

### How to fly the games

From `harness/`, in a worktree built in Debug. On ONE leased copy of `stock-tree`, beside other sessions:

```
python missions/bootstrap_venv.py                       # once a worktree
python tools/ksp_lease.py claim --owner games --profile stock-tree
python provision/provision.py --profile stock-tree --lease
python tools/campaign_runner.py run --lease --ladder game-three --name game-three-1
python tools/campaign_runner.py run --lease --ladder game-four --name game-four-1
python tools/ksp_lease.py release
```

On several copies, with no lease live and the machine lock free (three only while the owner is away):

```
python provision/provision.py --profile stock-tree
python provision/provision.py --profile stock-tree --copy 2
python provision/provision.py --profile stock-tree --copy 3      # for --slots 3
python tools/campaign_runner.py run --ladder game-three --name game-three-1 --slots 3
python tools/campaign_runner.py run --ladder game-four --name game-four-1 --slots 2
```

| Game | One copy | Two copies | Three copies |
|---|---|---|---|
| `game-three` (6 lanes) | about 55 min | about 36 min | about 18 min |
| `game-four` (9 lanes) | about 95 min | about 60 min | about 60 min |
| `race-mun` (10 lanes), flown | 3.2 h | about 2.2 h | the same |

The minutes are worked out from what the same flights took in `race-mun`: 16 minutes for an orbit, 14 to 22 for the
Mun, 1 for a look. `game-three` goes first: it proves a joining player, a third site and the folders put together, which
`game-four` builds on. After a red lane `campaign_runner.py resume --name <name>` goes on from it; the green ones are kept.

### Not built: three games running at once

A group of three live copies would need another role, meeting points for three, and new memory and partner rules in
the parallel runner. It would show one thing the pairs do not: two others' files arriving in the same minute. The exchange
takes each player's folder by itself, and in RACE-34 two unknown players arrive in one look, so it is left until a pair finds a
defect of that kind.

### As built, the games (2026-12-26)

- Two schedules, `harness/campaigns/schedules/game-three.toml` and `game-four.toml`; `tools/build_race_campaign.py` writes the
  15 lanes and two ladders from them. `race-mun` and its ten lanes are the same, byte for byte.
- The runner: `raceFrom` takes a list, and the folders are put together as a sync client would, for each player the one
  with their newest standing. Staging: a seat no overlay folder has (`[fixture.raceOverlay] player`) and an end date
  (`[fixture.race] endDate`). The oracle: `final = true`. All in `harness/README.md`.
- No real player can move the end date. The harness does: it is in the year 2099 while they fly and the moment of the
  first look after that, so that no lane waits for it. A game whose date passes while somebody flies is RACE-41 (section 6).
- Checked without KSP: both games played as log lines through every pattern and the oracle, with four ways in which one
  save sees another final board, each red in that lane alone; and each lane staged by run.py's own code from the
  folder the lanes before it leave (`lib/test_race_campaign.py`).
- When R7-04 changes the points table: `python tools/build_race_campaign.py` once after the merge. A lane then also expects
  the rows the new table has (such as the return from orbit); Dan wins with either table.

## 6. What rivals do in an evening, and the lanes for it

The owner, 2026-12-26: "invest in multiplayer polish, writing gameplay tests for it.. follow the plans and roadmap".

### What an evening is made of, and what proves it

| What they do | Lanes |
|---|---|
| Create and join, on the pages, one after the other or at once | RACE-1, RACE-19, RACE-30 |
| Launch from each one's own space center, come back to it, revert, recover | SITES-1 to SITES-3 |
| Fly to orbit, to the Mun and back, turn by turn | RCA-1 to RCA-5, RCB-1 to RCB-5, RACE-34, RACE-35 |
| See a rival's ship climb, stage, reach the orbit, come down | RACE-3, RACE-12, RACE-30 |
| Take a first from each other, retake one by a rewind, play without retakes | RACE-7, RACE-25, RACE-26, RACE-31 |
| Rewind or load an older save while a rival's flights are there | RACE-3, RACE-6, RACE-28 |
| Fly a shared flight again in a Re-Fly | RACE-27 |
| Career contracts, buildings and routes beside a rival's flights | RCI-1 to RCI-9 |
| Three and four players, places 1 to 4, an end date | RACE-34, RACE-35 |
| Read the board and its marks | RACE-14 |
| Lose the folder, and have it again; sync programs that are late | RACE-2, RACE-8, RACE-32 |
| Play with other mods, or change the difficulty | RACE-15 to RACE-17, RACE-29; the settings held in the cells of RACE-9 |

### The gaps, by how soon players meet them

| # | What no lane showed | Now |
|---|---|---|
| 1 | My ship beside a rival's in orbit: is it drawn smoothly? All lanes had the rival far away | RACE-36 |
| 2 | Landing where a rival's lander stands, with a flag beside it, and finding both after a long warp | RACE-37 |
| 3 | Coming back after weeks to many flights at once; map and Tracking Station with four players' ships | RACE-38 |
| 4 | Two players on one launch site at one time, a rival's kerbal outside, a new name and suit in the middle | RACE-39 |
| 5 | A science game, which the design expects rivals to pick: every lane was a career or a sandbox | RACE-40 |
| 6 | The end date passes while somebody flies | RACE-41 |
| 7 | Launching from site 2, 3 or 4 beside a rival who launches from the same one | open; a rule, not a gap: no two players share a site. RACE-39 has the desert pad, the only shared one |
| 8 | Experiments, reports and recoveries in a science game with a rival, over an evening | `science-two`, RACE-52a1 to b2: Ana and Bob fly CS-1 and then CS-2 in turns, the same experiments, each for their own science. Green 2026-12-28: both are paid 21.5 for the same hop |
| 9 | A rival's kerbal who walks, plants a flag or flies with the jetpack beside mine | open: RACE-39's stands. Needs a recorded walk in a race folder |
| 10 | A rival's rover or plane passing close to mine on the ground at speed | open: needs a harvested ground drive; RACE-36's cell would watch it as it is |
| 11 | A rewind to before a rival's flight while that flight is in the air beside me | open: RACE-3 rewinds with the rival far away. A stage more in RACE-36, once it has flown |
| 12 | KSP killed while it shares | open, as in section 5: the harness has no step that kills KSP |

### How to fly them

Each needs one leased `stock-tree` copy, about 28 minutes in all. RACE-36 first: it is short, and what it reads (is a
rival's ship steady beside mine?) is what V would see first.

```
python tools/ksp_lease.py claim --owner evening-lanes
python provision/provision.py --profile stock-tree --lease
python run.py --lease --id RACE-36-beside-a-friends-station
python run.py --lease --id RACE-37-beside-a-friends-lander
python run.py --lease --id RACE-38-back-after-weeks
python run.py --lease --id RACE-39-shared-pad-new-suit
python run.py --lease --id RACE-40-science-game
python run.py --lease --id RACE-41-game-ends-in-flight
python tools/ksp_lease.py release
```

The readings are written in the head of each lane. For V's eye are the pictures `race36-beside`, `race37-landed`,
`race38-map`, `race39-one-pad` and `race41-told`.

### Seen while writing them

- ~~Nothing in a flight tells a player that the game has ended.~~ Since 2026-12-28 one message comes an hour before the end and
  one when it passes, in every scene (design 7.10, `RaceEndNotices`, RACE-41). Who won is still told at the Space Center.
- A new name or suit goes out with the next scene, not in the one it was changed in: the exchange takes the look when a
  scene begins, so "Sync now" right after "Save" says there is nothing new. The page promises no more ("once your game
  has been shared again"), and RACE-39 shares it by coming back.
- What a flight leaves on a launch site is not shown once the flight is over (design 7.3), and that holds for the desert
  pad as well, which all players share (RACE-39).

### As built (2026-12-27)

- Patterns: `Race36LaneLogTests` to `Race41LaneLogTests` play the steps on the disk with the game's own exchange, import, board
  and readback code; each kind of defect named there turns its lane red. All six are green (2026-12-27 `_0206`, `_0210`, `_0212`, `_0316`, `_0218`, `_1316`).
- New in the harness and the seam: the in-game cell `RaceRivalBeside`, `fromShip` in `ListHandles kind=rivals`, `axisUT` in
  `CheatTeleport op=orbit-direct`, a control by its place in `UiAction op=setup`, `endDate = "now+<seconds>"`. Three race
  folders and two overlays. Nothing in the game changed for a player.

## 9. Ruled, nothing to build

- The Watch camera on rivals' ships, and rivals in the Space Center view: a known limitation for now.
- Without an end date a first can be retaken for as long as the players like: it takes effort, and the creator can set an end date.
- A strict game that refuses changed gameplay mods: a known limitation for now, "we are conservative at the start".
- (Second place earned nothing for a few hours on 2026-12-26. R7-13 replaces it.)
