# Async Multiplayer & Space Races - Design Document

*Design specification for competitive async multiplayer: up to four players race each other
to the milestones of the Kerbal system, each in their own game, sharing through a synced folder.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings
to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost
vessels alongside new ones. This document specifies how several players, each in their own KSP
instance with their own save and their own game clock, run a space race: everyone sees the
others' space centers, flights and flags as ghosts and scenery, and one common board shows who
reached each milestone at the earliest game date.*

**Status:** DESIGN v3 (2026-11-15; revised 2026-12-22 and 2026-12-24), partly built on the `multiplayer` branch.
Written from the owner's rulings of 2026-11-11, 2026-11-14, 2026-11-15, 2026-12-21 and 2026-12-22
(section 0), a stock-code feasibility pass on KSP 1.12.5 (section 12) and a design consultation. v2
folded in three independent reviews of v1, a measured inventory of the 1.1 code
(`docs/dev/research/multiplayer-base-refactoring-2026-11-14.md`) that sized what base Parsek needs
changed first (15.11), and two final reviews; section 13 lists the decisions still open. v3 folds
in the corrections found while writing the implementation plan
(`docs/dev/plans/multiplayer/design-corrections.md`, which stays as the record of what changed and
why; its line numbers refer to v2) and the owner's answers of 2026-11-14 and 2026-11-15. The owner
paused the work after the first tasks and resumed it on 2026-12-21. The revision of 2026-12-22
folds in a review of the plan and of this document against the code of that day, which holds what
single player gained meanwhile (Mission Rewatch, teleport test mode, map icons from the pad to the
landing), then a second, deeper review of the same day and the owner's answers on the look of the
screens, Continue and the part sets. What is built and what comes next is in the plan's
`task-index.md`; no player sees any of it before the final merge into main. **Supersedes:**
`docs/dev/done/design-coop-async-multiplayer.md`. Cooperative multiplayer is deprecated (owner
ruling 2026-11-14). Section 5 lists what this design keeps from it. **Out of scope, permanently:**
real-time synchronization; any shared vessel, shared crew or pooled economy; any way for one
player's data to change another player's game state. **Related docs:**
`docs/parsek-architecture.md`, `docs/parsek-game-actions-and-resources-recorder-design.md`
(milestones, the once-ever walk), `docs/parsek-timeline-design.md`,
`docs/parsek-ghost-trajectory-rendering-design.md`, `docs/dev/design-load-restores-the-save.md`,
`docs/dev/design-save-format-policy.md`, `docs/roadmap.md` (Phase 15),
`docs/dev/plans/multiplayer/README.md` (the implementation plan).

---

## 0. Owner rulings

These are binding. Quotes are the owner's words.

**2026-11-11**

- Competitive comes first: "we should probably build competitive multiplayer first on this
  general design stroke".
- Vessels and ledgers stay fully separate per player. Common are the other players' ghosts and
  one milestone timeline.
- A first is never final. The timeline is dynamic: any player can go back and reach a milestone
  at an earlier game date to take it. Who is first is recomputed from the timeline.
- A race is bounded by an optional real-time limit. "First to get there wins, no retakes" is a
  house rule a group can choose.

**2026-11-14**

- "i've decided its too complicated to support coop multiplayer, so that idea is deprecated".
- Up to four players. "the space centers should be exact copies of KSC but at other locations,
  and players will be automatically assigned locations so they are opposite of each other as
  possible". All on the equator, on flat land.
- "the alternate launch locations are common - meaning that any player can launch from desert
  site etc. but only a player can launch from its own ksc".
- "we need an interface so players can select name, color at the start". One distinct look per
  player, from the stock suits: "we prefer stock, but if DLCs are missing we should have
  stock-ish replacements if possible".
- "it will be a new game mode so its easier for us to isolate - will be selectable from the
  menu - just like Singleplayer, Multiplayer will support Sandbox, Science and Career modes".
- "each players sees the other players buildings, vessels, flags etc. but only as ghosts or
  non-interactable objects, so there is no interaction that could break causality for each of
  them".
- "flags of other players should be readable, so they should be clickable, not pure ghosts".
- "we will need a separate multiplayer timeline window where milestones are shown for each,
  color coded etc. so we can actually have a space race".
- "the multiplayer infrastructure will be async, based on a shared folder - preferably additive
  so its easy to integrate in each players world".
- "we need to prevent other players ghosts parking on the runway or on the launch locations -
  if a player leaves his vehicle in that exclusion area, it would just not be visible to the
  other player; to prevent weird game breaking strategies".
- "when selecting the name and color the player should also select the location where the
  shared folder is; we should analyze if we would read directly from there or copy that stuff
  inside the KSP folder"; "that location - it should be editable from settings" (4.4, 7.2).
- "the four ksc copies means that the main game KSC camera should be moved for each player to
  their location so they see their own buildings" (7.3).
- "for later (but important to mention now), we might want to support adding AI or recorded
  flights that could play as another player, so we should think if this changes anything at
  the start"; "i was thinking along the lines of how we have the auto flight tests, those
  could be the basis for a kind of AI player, with scripted or prerecorded missions ... just
  something that could allow a single player to get a feel for what multiplayer is like ...
  in game a player would see the timeline of a player and use that to challenge themselves to
  compete" (15.10).
- "we will implement on the structure of the 1.1.x build", after the design is settled;
  "important: lets really think about the ideal structure and architecture from the start, so
  we don't have a lot to refactor later" (section 15).
- "we should support allowing other players to join that multiplayer game later".
- "we should also consider some ideas about how we could prevent players just modifying the
  shared game files to cheat (but we can start with a simple version, hoping players know each
  other and are well meaning)".
- Site height: each new site keeps its natural ground height, near its exact point (decision
  card, 2026-11-14, after the terrain survey).
- Scoring: a points ladder (decision card, 2026-11-14). Each first is worth points by
  difficulty; the most points held when time runs out wins. (Since 2026-12-28 for the first stage; a
  later stage is won by the points gained in it, below.)
- Game dates are compared in whole days, and players tied on a day split the points
  (decision card, 2026-11-14, decision D1). REPLACED on 2026-11-15: dates are compared to
  the exact second (below).
- Holding flights back and sharing them just before the end date is allowed (decision card,
  2026-11-14; 7.10).
- A flight flown with the cheat menu or a debug tool does not score: it is shown on the
  board, marked, worth nothing (decision card, 2026-11-14; 7.12).
- The shared launch sites need Making History, so whether a race uses them is a setting the
  creator chooses; when it is on, joining needs the expansion (decision card, 2026-11-14;
  7.3).
- A rival's space center buildings are solid: they can be crashed into and their runway can
  be landed on, like terrain (decision card, 2026-11-14; 7.3).
- Rival milestones dated after your own game clock are always shown (decision card,
  2026-11-14).
- A milestone completed with the debug menu (Max Progression, the debug console) does not
  score either, by the ruling on debug tools above (decision D3): the race drops such
  completions from the board and marks the player as having used a debug tool. A mod can
  observe every one of them (spike S9, 2026-12-23; question Q-26; 7.12).
- The refactored base build ships as version 1.0.2. Where this document says "1.1" (the 1.1
  code, the 1.1.x build) it names that code structure, not a version (2026-11-14).
- Multiplayer ships in version 1.1.0 (2026-11-14), and version 1.1.0 holds multiplayer only
  (2026-11-15): the smaller single-player fixes made after 1.0.2 ship as versions of their own.
  1.0.3, planned then as the stable release the race is built on, was followed by 1.0.4,
  1.0.5 and 1.0.6; main carries 1.0.7 since 2026-12-27, and the race is built on whatever `main` is.
- The two single-player launch pad defects (a parked flight whose stored longitude has wound
  past the date line, and alternate launch sites read before they were built) are fixed in
  base Parsek in a work item of their own, outside this feature, so the prerefactors change
  no behavior (answer to question Q-04, 2026-11-14; 15.11).
- The ghost positioner change is rechecked by a representative set of 18 lanes, one per way
  the positioner places a ghost: "there's no point in running every single test for that,
  we can do it later at release; pick the most representative tests to run to recheck the
  ghost system after changes". The run of every lane happens once, at release (answer to
  question Q-05, 2026-11-14; 15.11).
- The Watch camera on a rival flight is not in the first build. Rivals are seen on the map,
  in the Tracking Station and as ghosts nearby (answer to question Q-07, 2026-11-14; 15.6).
- The speed test of the cloud sync programs (spike S8) runs last, after the race works end to
  end on a plain shared folder: "leave this at the end, its an external dependency". The copy
  worker and the tuning of the poll wait on it; until then files are copied on the main
  thread with the default poll numbers (question Q-03, 2026-11-14; 15.9).

**2026-11-15**

- All multiplayer work lands on one long-lived `multiplayer` branch. Each piece of work is a
  sub-branch that merges into it. Main stays clean until one final merge of `multiplayer`
  into main.
- The Multiplayer menu entry is not hidden behind a developer switch: it is always visible on
  the `multiplayer` branch, which no player sees before the final merge (answer to question
  Q-08; 7.1, 14). (The entry itself is replaced by the Start New window of 2026-12-22, below;
  the same rule holds for it.)
- The race's calendar (6-hour or 24-hour days) is the creator's own calendar setting at
  creation, shown in the setup dialog, with no field of its own; after the exact-second
  ruling below it only sets how dates are displayed (Q-09; 6.6, 7.2).
- A race save whose space center cannot be built (a planet mod changed Kerbin mid-game) is not
  loaded: one message, back to the main menu, the save untouched (Q-10; 7.3).
- Stock's "allow other launch sites" switched on mid-game in a race created without the shared
  launch sites: the race setting wins, launches from those sites stay refused and the stock
  option is greyed (Q-11; 7.3).
- One player writing the race folder from two computers at once: the game puts its files back
  twice, then stops putting them back and says so on screen (Q-12; 7.15).
- A first is announced on screen only when a rival is involved (beaten, lost to, or tied with
  in the very same second); a first no rival had reached shows only on the board (Q-14; 7.8).
- After the end date only final results are announced: one "The game has ended" message, and a
  message when a late file changes the final score (Q-16; 7.8, 7.10).
- One message an hour before the end date and one when it passes, in every scene, also in a flight
  (owner, 2026-12-28; 7.10).
- If the stock plaque window cannot show a rival flag's text (spike S7), one small Parsek popup
  may show it: a fourth new-window exception, below (Q-21; 7.7).
- A rival's ghost is labeled with its owner's name and color, in the ghost label and in the map and
  Tracking Station lists (Q-22; 7.4). The wording is of 2026-12-23, below: "Ana: Kerbal X".
- What the creator chooses, once, for everyone: the game mode; the difficulty, with the full
  stock difficulty panel (the four stock presets if the panel cannot be opened there); an
  optional end date (a real-world date and time; without one the race never ends); "no
  retakes", off by default; the shared launch sites, off by default (on means joining needs
  Making History); and the game's name. A race always has four seats. None of these changes
  after creation, and from then on the creator is a player like the others (decision cards;
  7.2).
- A player may change their own difficulty settings mid-game; nothing is blocked, and a mark
  next to their name tells everyone which settings changed (7.12). (Replaced for the
  progression settings, below: those are locked.)
- A cheat or debug tool marks every milestone the flight reaches after the tool was used, also
  after it is switched off (7.12).
- Rival ghosts can be targeted like the player's own, are never CommNet relays or control
  points, and do not show in the Space Center view in the first build (6.4, 7.7).
- Only flyable vessels a rival left behind (landers, stations, rovers, bases) stay as scenery;
  rival debris is not shown (7.7).
- A multiplayer game keeps at most 100 vessels before stock's debris clean-up drops the player's
  oldest debris, whatever their own KSP setting says (2026-12-26; 7.12).
- Anyone with the shared folder may join; there is no join password. A player who stops
  playing keeps their seat and points, and nobody can remove a player (7.2; 8, cases 6, 7a).
- The Space Race window opens in the Flight and Space Center scenes, not in the Tracking
  Station (7.13).
- The race suit is locked: kerbals always wear the suit the player picked for the game, and the suit choice of
  the stock suit picker is blocked in a race save (the owner chose this against the
  recommendation to leave the picker free; 7.4). Only the suit choice is blocked: the same
  stock window still lets the player take off a kerbal's helmet and neck ring and change the
  suit light color (owner, 2026-11-15).
- Milestone dates are compared to the exact second of game time, replacing the whole days
  of 2026-11-14 (decision D1): "we should just compare exact second when the milestone is
  achieved instead of using this tie mechanism; it's simpler and more realistic". The
  earliest second holds the first with full points. There are no same-day ties; only the
  very same second is shared, its points split exactly among those players. Players level on
  total points on the final score are joint winners, with no tiebreak step. The day length
  now only sets how dates are displayed. The owner accepted the costs knowingly (6.6).
- With "no retakes" on, any real, clean rival flight to a milestone that your game had
  already seen blocks you from taking that first earlier, even if that flight itself won
  nothing (answer to question Q-15; 7.11).
- A shared file changed after it was seen gets a neutral mark, "files in <player>'s folder
  were changed", visible to all; no points move and the last good state stays (7.15).
- The shared folder location is typed or pasted into a text field in the setup dialog and in
  Settings, checked on Validate; there is no browse button and no folder picker (7.2).
- Nothing is sent to rivals while a Re-Fly is in progress; sharing waits until it ends (7.5).
- In Science and Career every player scores under one tech tree: "how do we lock in the
  tech tree? we can't have one player using a certain progression and others using a
  different one based on research mods". In the first build it is always the stock tree:
  "for the first implementation lets go with the stock tree, but later we can add support
  for other trees" (decision card: "Always the stock tree"). Since 2026-12-24 a game whose creator
  gameplay mods has the creator's tree (below; 7.2).
- Parsek ships one versioned reference table of the stock tree and of every part of the base
  game, both expansions and ReStock+, with its node, entry cost and gameplay values: "we
  should have a reference list based on stock and dlcs and restock and restock+ that locks
  part names and their stock values, same as for the tech tree nodes, so there's no
  cheating" (7.2).
- What a game whose tree or counted parts differ from that table does is a creator setting,
  "allow play without scoring" ("we should have an option 'allow play without scoring'"),
  ticked by default (decision card; since 2026-12-29 the strict choice is made at first) and fixed after creation. Ticked, nothing is blocked
  ("without scoring, i think everyone can use whatever they want, right?"): one warning
  before the load, no flight scores while the tree differs, a flight with a changed counted
  part scores 0, and a node bought under the other tree stops the save scoring for good.
  Unticked, the game does not join and the save does not load, with one message that says
  what differs (the earlier card "Refuse to join or load"). No launch or research button is
  blocked in either state (7.2).
- Which parts count is a creator setting, fixed after creation: "we should have a setup
  toggle when the game is created to allow extra supported parts or not". The base game's
  parts always count; the creator ticks Making History, Breaking Ground and ReStock+
  separately, one checkbox per set, and a player without a ticked set simply has fewer parts
  (decision card: "One checkbox per set", replacing the single toggle) (7.2). Replaced on
  2026-12-30: every part counts (below).
- The part rule is enforced by what flew, never by what is installed: "we can just control
  scoring and in practice allow other supported parts to be used and shown in game, it just
  does not score; this way we preserve correctness but we're also flexible". A flight that
  carries a part outside the counted sets is marked and does not score, like a flight flown
  with a cheat tool (decision card: "By what flew"; 7.12). "Nobody is refused for an installed
  mod part", ruled with it, holds in a game where others may play without scoring; since 2026-12-24 a creator
  can also refuse them (below).
- Such a milestone stays visible: "in the competitive timeline we can show that a player had
  a milestone but mark it with score 0 and explainer that it had extra parts, if the case".
  The Space Race window lists it at its date with 0 points, and its hover names the parts
  (7.13).
- A later clean flight does not score a milestone that a non-scoring flight already reached;
  only a rewind and an earlier clean arrival scores it, as for cheat tools. The warning at
  launch is the protection (decision card: "No, the launch warning is enough"; 7.12).
- The progression difficulty settings are locked once a game is created: the science, funds
  and reputation rewards, the entry purchase bypass, part upgrades, resource abundance and
  kerbal experience are greyed in a race save. The other difficulty settings stay free and
  shown. For those settings this replaces the ruling above that a player may change their
  difficulty mid-game (decision card: "Lock them"; 7.12).
- Games created by the test harness score, as labelled test games (decision card "Let games
  created by the test harness score despite the test tools mark?", answer "Yes, as labelled
  test games"). Only the test tools make a test game: the automation command seam's create
  step, or the harness's fixture writer staging a race save before the game starts. The setup
  dialog cannot, no path a player can reach does, a normal game never becomes one, and a test
  game never stops being one. Every player sees the words "Test game" on the existing
  surfaces. In a test game the test-tools mark alone does not stop a flight from scoring; the
  mark is still recorded and travels, and every other mark and rule applies unchanged. In a
  normal game nothing changes: a flight flown with a cheat or test tool scores 0. This
  replaces the designer's choice that races the harness flies never score (question Q-24; 6.1,
  7.2, 7.12, 7.13, 11).

**2026-11-16**

- The spikes run on game copies of their own, never on the owner's game (Q-01); the spike branch
  is pushed to GitHub and kept there, never merged (Q-02); the two saves of the "rivals change
  nothing" lane may differ only in a fixed, listed set of clock values (Q-13; 6.4, 11).

**2026-12-21 and 2026-12-22**

- Work on multiplayer is resumed (2026-12-21). The rulings below are of 2026-12-22.
- Branches named `mp/...` may be pushed and merged into `multiplayer` after a review and green
  tests, without asking each time ("From now on", decision card).
- Pressing Start New opens a new window that asks Singleplayer or Multiplayer, before the window
  that picks the game type: "we will need a new window to pick between multiplayer and
  singleplayer, before career type selection". Singleplayer goes on to stock's own window,
  unchanged; Multiplayer opens the race setup dialog. This replaces the separate Multiplayer
  entry in the main menu, which is not built (7.1).
- Every multiplayer screen looks like stock KSP: "the multiplayer UI will have to be visually
  similar to stock ksp UI"; and again the same day: "the UI should look like stock KSP, and I was
  thinking of adding a new window for Singleplayer / Multiplayer before the career type
  selection". That binds the new window, the setup dialog and the Space Race window. The first
  two are stock's own popup windows; the Space Race window wears a copy of stock's skin (7.2,
  7.13).
- A saved multiplayer game is reopened from both places: stock's Resume Saved, as any save, and a
  Continue page under Start New, Multiplayer (decision card "Also under Start New, Multiplayer",
  2026-12-22; 7.2).
- When a game is created, the part sets ticked at first are the ones the creator has installed
  (decision card "The ones the creator has installed", 2026-12-22; 7.2). This replaces the
  assumption that none is ticked.
- Two rivals who join at the same moment and get the same space center: the later one moves to the
  next free one, before their first launch (decision card "The later one moves before first
  launch", 2026-12-22; 7.3).

**2026-12-23**

- Every icon of a rival in map view and in the Tracking Station has a tinge of that player's color,
  the small icons in the Tracking Station's list too; the player's own icons stay grey as in
  singleplayer (7.4).
- The player with the white suit has light purple as their color, because white icons are too close
  to the grey ones. The suit itself stays white (7.4).
- An own ghost's icon reads "Ghost: Kerbal X"; a rival's has the player's name in place of the word
  Ghost: "Ana: Kerbal X" (7.4). This replaces "Ghost: Ana - Kerbal X" of 2026-11-15.
- A player's name has at most 8 characters, so that these labels stay short (7.2). The game's own
  name keeps its 64. No player can be called Ghost, as the player's own replays read "Ghost: Kerbal X".

**2026-12-24**

- The creator picks the gameplay mods of a game: "when creating a multiplayer game, we need a new page
  with the list of all gameplay-altering mods with a checkbox for each so the creator can select the
  permitted mods for that game; then when another player joins they have to have those mods installed to
  be able to play" (7.2).
- Flights with those mods score (decision card "Let flights with ticked mods score points?", answer "Yes,
  parts and tech tree"). For a game with a ticked mod this replaces two rulings of 2026-11-15: the stock
  tree first, and that only the base game and the counted sets score (7.2, 7.12).
- What the list holds: "only mods which actually alter gameplay, like parts mods, strategia, mechjeb etc. but
  something like Kerbal engineer redux is not even counted, any player can use it or not"; "trajectories
  would go on the list"; "the visual mods which change the environment also don't go on the list" (7.2).
- What happens to a player with other gameplay mods is the creator's choice: "if players want to enforce
  playing with the same mods, they can do that. If they want to be relaxed and just allow other supported
  mods with scoring disabled, they can do that also. [...] if they all have the same mods, gameplay mods, so
  then scoring would be enabled. And if scoring is disabled, of course we clearly state that and notify
  them" (7.2). This replaces the answer "Cannot play until removed", given minutes earlier on a decision
  card, as the only behaviour: it is what the strict choice does. The choice is the switch "allow play
  without scoring" of 2026-11-15 under another name, on the page of the mods.
- A multiplayer game loads only a flight that is not merged yet: "let's enforce allowing loading and
  quick loading only if it's done from the current unmerged session" (7.16). It holds for F9, the
  flight's Load window and the Space Center's Load window.
- Why: a load of an older state takes back every flight, flag and first shared since, and the others
  have built on them. "Just one load of a previous game state basically wipes out all the progress",
  and loading back and forth would make everybody's board jump: "we need a consistency for multiplayer".
- What must keep working: after a crash, a bug or a Kraken attack in a flight that is not merged, F9
  goes back in that flight, because nobody has seen it yet.
- No setting for it at Create: "we should be conservative" at the start. An option for the creator was
  offered and not taken. This replaces "a player may quickload to before a shared flight" of the first
  design (1.2, 7.5); what 7.5 says about older saves stays, for a save that comes back in another way.

**2026-12-26**, after six reviews of the whole mode from the players' side. Those that are built say so; where a
section below still describes today's build, it names the ruling. The tasks are in
`plans/multiplayer/r7-owner-review.md`.

- A pasted shared folder path corrects itself, such as one in quotes: "string should auto correct" (7.2, R7-01;
  built).
- How to connect is said first: "we need to explain it clearly in the first lines of the feature description etc."
  (7.2, R7-02; built).
- The debug cheats are blocked in a multiplayer game: "we need to block these in multiplayer games, they're game
  breaking", on Infinite Propellant and No Crash Damage. This replaces "marked, worth nothing" of 2026-11-14 for
  every tool Parsek can refuse; the marks stay for what it cannot (7.12, R7-03).
- Teleport test mode "should be a toggle when creating the multiplayer game" (7.12, R7-03). REPLACED on 2026-12-29:
  "just have the teleport permanently disabled; we can allow only cheats which add funds or science, and those turn off
  scoring for that player because they cheated", and "players can test their vehicles in singleplayer sandbox mode where
  cheating is acceptable" (7.12).
- The points follow stock: "lets stay close to stock proportions", then "Exactly stock's proportions" (decision card).
  One point per 1,000 funds that stock pays for the milestone (7.9, R7-04).
- The later places earn too: "yeah we should give points for 2nd, 3rd and 4th place - not just 0", "i guess it can be
  proportional to first, 100%, 75%, 50%, 25% of max points for that event" (7.8, R7-13; built). This replaces the answer
  "Keep it as it is" he gave the same evening.
- A fly-by reached while the player is outside the flight counts for the ship it happened to (decision card "Count the
  fly-by and warn"; 7.8, R7-05). Built 2026-12-26.
- The Space Race window has a Ranking tab and a common Timeline tab at least: "it should be clear from the structure of the
  Space Race window - each player ranked with their score, and we need to show where that score comes from" (7.13,
  R7-06). Built 2026-12-27.
- "we should list launches in the Space Race window like we do milestones" (7.13, R7-07). Built 2026-12-27.
- "Synced 9 days ago" stands by each player's name (decision card, then "\"synced\" instead of \"shared\""; 7.13, R7-08). Built 2026-12-27. Holding flights back stays allowed.
- Words replace the one-letter marks, only where needed (decision card; 7.13, R7-09). Built 2026-12-27.
- "we need notification messages in the color of the player when they do something for the first time (when that event gets
  synced basically)". This replaces, for what the others do, the ruling of 2026-11-15 that a first is announced only
  when a rival is involved (Q-14; 7.8, R7-10; built 2026-12-26).
- "multiplayer saves should only be able to be opened with Parsek" (8, case 22, R7-11).
- A rival's loops and supply routes: "ghosts and map icons + trajectories should be rendered for these also". This
  replaces "a rival flight plays once, at its date" (7.7, 15.5, R7-12). Loops round one planet, to its moons and
  to planets are built 2026-12-27, supply routes and all stations and bases to 2026-12-28, tours past several planets last.
- Known limitations "for now": the Watch camera on a rival's ship, rivals in the Space Center view, and a strict game that
  refuses changed gameplay mods ("we are conservative at the start").
- A rival who stops playing (known limit, 2026-12-28): his loops round one planet fly on and on. Loops to moons, loops between planets and
  supply routes show the launches his last sync told, up to 12 ahead of each ship (12 to Duna are about 25 years), 5 or more as a rule: fewer where the game still searches for the launches of a tour, and on a slow PC. Where a launch between planets takes that PC over 0.15 s, two of each ship are told at once and the other ten follow, one in 5 seconds and one ship after the other, while he is at the Space Center or in the Tracking Station; over 0.5 s it stays at two. Then none leaves until
  he syncs again; a ship under way ends its flight. A route that was waiting or paused at that sync sends none (7.7).
- Without an end date a first can be retaken for as long as the players like: "it requires player effort; and the game creator can
  decide the end date when they create the game" (7.10).
- How it is tested first: "you should know that we will do as much of the initial multiplayer testing locally, using the
  auto-flights system with 2, 3, 4 players which will basically be scripted flights :)". So the games of two, three and
  four players are flown by the harness on one PC before a second person is asked for (`plans/multiplayer/r7-owner-review.md`
  section 5).

**2026-12-28**, after a look at the Achievements mod, from which only the idea is taken ("preferably we can take some ideas
from it instead of adding it as a dependency"):

- Achievements of our own, such as an anomaly found, back on the pad from space, flags on many worlds, all moons of a planet:
  "with points, but there are extra entries in the scoring table, don't change the scoring system we already have" (7.9, R7-15;
  not built).
- An anomaly is never named: "don't mention what the anomaly is - just mention that a player found an anomaly on a planet; if
  other players are curious they can go investigate where the flags are" (7.9, R7-15).

**2026-12-28**, on what comes after a win ("after someone won we should offer the option to extend that end date so
players can continue the game competitively and not be forced to restart; we can keep a history somewhere of who won
which end-game stage"). Built 2026-12-29 (7.10 "Stages", R7-16):

- The next stage starts when two players have chosen it: "no, we just declare a winner and the game goes on if at least 2 players sync and
  choose to continue to a new stage with points". This replaced two answers of the same evening (one player extends alone; everybody has
  synced first), and any wait of some days ("that's rather arbitrary").
- The winner is final when everybody has synced or the next stage starts, whichever comes first (decision card); until then it is "So far Ana
  leads". Asked for because of "there's not enough players synced to declare a winner".
- What a player finished before the end date counts for that stage however late it arrives: "if Bogdan ends up as the winner later, we change
  the results of stage 1". It is one correction and one message, no more: "syncing is done after every missions so its not as if any player can
  really win more than a missions worth of points to upend the results".
- What is finished between the end and the start of the next stage counts for that one ("yes").
- Milestones stay with who holds them and can still be retaken, unless the game has "no retakes" ("yes").
- A later stage is won by the points gained in it, and the leader of the whole game is shown beside the winners of the
  stages. Ruled after a simulation of the points balance: "ok, its up to them to decide if they continue".
- A choice at the end of a stage: "we should at some point offer an option to continue playing without points - so maybe there
  can be 3 options in the dialog at the end of the stage".

**2026-12-29**, on the pages of Create

- The gameplay mods of a game are all the ones the creator has installed, in a plain list without checkboxes: "yes, that's more reliable".
  It replaces the ticks of 2026-12-24 (7.2).
- The part sets stand above the mods on the same page, not beside the suit (7.2).
- "Only players with exactly these mods can play" comes first and is chosen at first (7.2).
- Every player has the same planets, also where others may play without scoring (7.2): "all players should use the same planets,
  otherwise it breaks the mod - enforce this; [...] if for example "Outer Planets mod" is selected, its used; if its not, players use
  the stock planets". So a game can be made with a planet mod, and only those with the same planets can join it. It replaces the
  refusal of every planet mod. Filled in from it (R7-17): an added planet gives points by stock's own formula, a planet mod that
  changes Kerbin is still refused, and the points of stock's planets do not move (7.3, 7.9).

**2026-12-30**

- Which parts give points: all of them. "The ticks go. Whoever has the game's mods scores with every part they own" (decision card,
  answer "All parts, same mods"): Making History, Breaking Ground, ReStock+ and Kerbal Engineer parts too. Parts of the game whose
  values were edited stay guarded, and a game made before keeps its rule (7.2, 7.12). This replaces the ticks of 2026-11-15 and
  2026-12-22.

**2027-01-02**, on counts and records (7.13, plan `docs/dev/plans/multiplayer/r9-statistics-and-records.md`; built, its lane is owed)

- Two more tabs in the Space Race window: "i would separate Statistics and Records tabs".
- What goes where: "milestones basically records the time when each player did the thing; statistics is how many times a player did the thing etc.
  records is self evident"; "the ranking can stay on the Ranking tab, no sense to add it to other pages, lets keep it simple and clear"; "i like the
  design with the columns dark gray separated by light gray"; no list of the newest records ("not really needed for now").
- "we cound what was manually achieved, not automated": what a loop or a route repeats never counts, in no total either.
- The supply record is the most of a resource in ONE delivery: "yes in one, not total".
- Anomalies discovered are a statistic, the most of them a record. The tabs show the number, never which.
- The further entries (formation, stops of one supply flight, glides, jumps and the others of the plan's section 4): "yes, we can remove later".
  Out: saved by Re-Fly, biggest asteroid.
- Debris left in orbit: "we need to count total even if players or game deletes debris".
- "make sure we architect the bean counting correctly so its modular and fast".
- The look: all eight suggestions of a design review ("yes"); a record nobody holds is an empty row ("leave the line empty") and its hover says so ("put "Nobody
  yet" in the hover text").
- After the end of a game the buttons on Ranking are "Final score" and "Current score" ("Scored phase end or something shorted.. "Today" references
  time not "current state""), and stand on that tab alone.
- The space centers are "KSC A", "KSC B" and so on, "instead of "space center n"" (7.3, built).

**UI exception.** The standing rule "no new player-facing UI surfaces" gets five owner exceptions
from the rulings above: the Singleplayer / Multiplayer window that Start New opens, the race setup
dialog, the Space Race window, the dialog at the end of a stage (2026-12-28, 7.10), and, only if spike S7 shows the stock plaque
window cannot show a rival's text, one small popup for reading a rival's flag (7.7). The first of them is the one a
single-player player meets too, at every new game; nothing else shows in or around a
single-player save. `.claude/CLAUDE.md` records them when the first one is built. That is the whole
list. Everything else the feature shows uses a surface that exists: a Multiplayer section in the
existing Settings window, hover text inside the Space Race window, one-shot screen messages for
events, and the stock confirmation dialog for the setup dialog's own confirmations and for the one
warning before a game that differs from the race content table joins or loads (7.2). Three race
blocks sit on stock controls (the "allow other launch sites" option, 7.3, the nine progression
settings of the stock difficulty window, 7.12, and the suit choice in the stock suit picker, 7.4);
all three use the standing stock-control annotation exception: the control's own disabled state and
reason text on that same control, with a click-block that reads the same predicate (for the launch
sites option, 7.3 says what happens if stock's window does not let the toggle be greyed). There is
no folder picker (the location is typed or pasted), no marker drawn at a rival's site, and no panel
on a stock screen.

---

## 1. Introduction

A race is one whole multiplayer game: up to four players who each play a full Sandbox, Science or
Career game from day 1, compared across every milestone of the Kerbal system for as long as they
play (owner, 2026-11-15). It is not a contest to reach one chosen goal first, and there are no
race types or presets: every race has the same milestones and the same points (7.9). Each player
plays their own save, at their own pace, on their own game clock. Nobody needs to be online at the
same time. A folder synced by any file-sharing service (Dropbox, Google Drive, a network share)
carries each player's public state to the others. Correspondence chess, not real-time multiplayer.

What a player shares is what a spectator could see: their flights (as recordings), their flags,
their space center, and the game date at which they reached each milestone. What a player keeps
is everything their game computes with: ledger, science, funds, reputation, contracts, tech,
facilities, roster, vessels. A rival's data only ever ADDS things to look at. It is never an
input to anything.

The race itself is a board. For each milestone on the ladder, the holder is the player who
reached it at the earliest game date. Because Parsek lets a player rewind and fly an earlier
mission, a first can be taken back: land on the Mun on day 30 and you take the first from the
rival who landed on day 42. When the race's real-time limit runs out, the player holding the
most points wins.

### 1.1 What the player sees

| Situation | What happens |
|-----------|--------------|
| Player presses Start New | A window in stock's style asks Singleplayer or Multiplayer. Singleplayer goes on to stock's own window that picks the game type; Multiplayer opens the race setup dialog |
| Player comes back to a race another day | They load it from stock's Resume Saved, like any save, or from Start New, Multiplayer, Continue, which lists only their multiplayer games |
| Player creates a race | They pick a race name, game mode, difficulty, shared folder, optional end date, gameplay mods and house rules, then their own name and look. A fresh save starts at day 1 at their space center |
| Player's KSP has other gameplay mods than the game | The creator chose: either they can play without scoring, told before joining and before every load, or they cannot play. Both name the mods to install or to remove, and nothing is changed (7.2) |
| Rival joins | They point at the shared folder, see the race and who is in it, pick a name and a free look, and get a fresh save at their own space center, on the far side of Kerbin |
| A rival joins weeks later | The same Join. A race always has four seats; any free one can be taken at any time. The newcomer starts at day 1, sees everything the others already did as ghosts and board dates, and can still take any first by reaching it at an earlier game date |
| Player launches | From their own KSC (only they can), or, when the race uses them, from any stock alternate launch site (anyone can; they need the Making History expansion, 7.3) |
| Player launches with a part that does not count: its values are not the game's, or, in a game made before 2026-12-30, it is outside the ticked part sets | It flies as usual; one message says that the ship earns no points and names the part; its milestones show on the board at 0 points (7.12) |
| Player commits a flight | Their public state is written to their own subfolder of the shared folder |
| A rival's state arrives | Their flights appear as ghosts at the game dates they were flown, in their color; their milestones appear on the board |
| Player looks at a rival's site | An exact copy of the KSC stands there as scenery. Rival rockets lift off from it as ghosts when the player's clock reaches each launch |
| A rival's flight has ended | What it left behind stays for as long as it is there in the rival's game: the station in orbit and the lander on the Mun as ghosts that cannot be touched, the flag as an object whose plaque can be read |
| Player opens the map while a rival flies | The rival's ship has one icon from the pad to the landing, in the rival's name and color, on the flight map and in the Tracking Station, as the player's own ghosts have. Inside an atmosphere there is no path line in the first build |
| A rival left a vehicle parked on a runway, a pad or an alternate launch site | Nobody else sees it. Launch areas always look empty of rivals' leftovers |
| Player flies through a rival's ghost | Nothing happens. Ghosts have no collision and cannot be docked to, boarded, grabbed or recovered |
| Player opens the Space Race window | A table of milestones by player, each cell the game date that player reached it, the holder marked in their color; points, each player's progress and the time left on top |
| A rival takes a first the player held | One on-screen message at the next sync: "Bogdan took Mun landing: day 30 beats your day 42". If it happened while the game was closed, the message comes when the player next enters the Space Center |
| Player rewinds and lands earlier | At the next sync the board on every machine gives the first back |
| Player presses F9 in a flight that is not merged yet | It goes back to the quicksave, as in single player. Nobody else has seen the flight |
| Player loads a save from before a merged flight, or one made at the Space Center | Not loaded; one message says why. To fly at an earlier date they rewind (7.16) |
| Player starts a Mission Rewatch | The replay shows the rivals as they were known when Rewatch was pressed. Sharing waits until the player is back (7.5) |
| Player opens the debug menu | KSP's cheats are off in a multiplayer game: a click says so and changes nothing, and one left on from another game is switched off at the load (7.12) |
| Player adds funds or science with a cheat | It works, and one message says that he does not score from then on. What he scored before stays (7.12) |
| Player tries to teleport | Refused, with one message that points to a single-player sandbox game (7.12) |
| The player's PC clock was wrong one evening | Only what was shared that evening can count wrong; the next share with a right clock repairs it (6.5) |
| The end date passes | The board freezes on what was finished in time and says who leads; the winner is final once everybody has synced, or when the next stage starts. Everyone can keep playing |
| Somebody won and the players want more | A dialog at the Space Center offers another stage with a new end date (it starts when two players have chosen it), playing on without points, or stopping. Whoever gains the most points in the new stage wins it; the Space Race window keeps who won which stage, and who leads the whole game. A flight finished before an end counts for that stage however late it arrives (7.10) |
| Career mode | The player's own world-first rewards, contracts and funds work exactly as in single player, whatever the board says |
| Somebody edited a shared file by hand | Every game that had seen the real file notices: the edited state is not applied, the window says that files in that player's folder were changed (it does not say by whom), and a player whose own files were touched has them restored |
| The shared folder is offline | The game plays as single player with the last known rivals; sharing resumes when the folder returns |

### 1.2 Worked example

Race "Mun or Bust", Science mode, three weeks of real time. Ana created it, Bogdan and Carol
joined. Sites: Ana at the stock KSC, Bogdan on the opposite side of Kerbin, Carol a quarter turn
away. Looks: Ana the base suit, Bogdan the slim suit, Carol the vintage suit.

```
Real day 1    Ana flies to orbit on game day 3 and commits. Her standing 1
              lists that flight and "Kerbin/Orbit: day 3".
Real day 2    Bogdan, who had not synced yet, reaches orbit on game day 2.
              His standing 1 lists "Kerbin/Orbit: day 2".
Sync          Every machine reads both standings. Board: Kerbin orbit is
              Bogdan's (day 2 beats day 3). Ana sees one message, and from
              now on a slim-suit ghost rocket lifts off from the far side of
              Kerbin on day 2 of HER clock whenever she rewinds past it.
Real day 5    Carol lands on the Mun on game day 40. She holds the Mun landing.
Real day 9    Ana is at game day 55. The board shows Carol's day 40. Ana
              rewinds to day 20, where her tech is thinner, builds a lighter
              lander, and lands on game day 31. She commits; her standing 6
              lists "Mun/Landing: day 31". The first is hers. Carol's lander
              ghost still touches down on day 40 in everyone's game; it is
              simply no longer the first.
Real day 12   Carol wants the first back. A save from before her Mun flight does
              not load: that flight is merged and shared (7.16). She rewinds to
              day 25 and flies again. This lander tips over; she presses F9,
              which goes back to the quicksave she made in this flight, lands
              well on day 30 and goes home to the Space Center, which merges
              it. Her next standing lists day 30: the first is hers. Her day
              40 lander is still there in everyone's game, as Ana's rewind
              left Ana's flights.
Real day 21   The end date passes. The board counts each player's last
              standing shared before it: Ana 167 points, Carol 99, Bogdan 93.
```

Ana's ledger never saw a row of Bogdan's or Carol's. In her own game she was paid her own
science for her own orbit on day 3 and it was never taken back when Bogdan's day 2 arrived: the
board is a comparison, not an economy.

---

## 2. Design principles

1. **Additive only.** A rival's data adds ghosts, scenery, readable flags and board rows. It is
   never an input to anything the local game computes or saves: not the ledger walk, not a
   pool, not the roster, not a vessel, not a contract, not tech, not a facility, not a
   reservation, hold or gate. This is the isolation invariant, and section 6.4 turns it into a
   mechanical gate. Remove the shared folder and the save is a normal, consistent single-player
   save.
2. **No interaction, so no paradox.** Nothing a player does can touch a rival's object, and
   nothing a rival does can change a player's game. There is therefore nothing to arbitrate,
   nothing to hold, and nothing to take back. Every conflict rule of the old co-op design
   exists to resolve an interaction this design does not have.
3. **A player's public state is one snapshot.** Each export is the player's complete public
   state at that moment. The latest one is the truth about that player; older ones are
   history. An importer never has to replay a log in order: ghosts and the present board
   need only each player's latest standing. History is read for exactly three things, and
   the few standings they need are kept on purpose (6.3): when a date first appeared (the
   no-retakes rule), what was shared before the end date (the final score), and whether a
   file was changed after it was seen (7.15).
4. **Same files, same board.** Every score is a function of the files the players wrote
   and of nothing else: not of when a file reached one machine, not of a player's calendar
   setting. No machine is special and there is no server. One exception follows from having
   no server (7.15): a machine refuses a rival's file that was changed after it saw it and
   keeps scoring what it saw, so while a changed file sits in the folder, a machine that
   never saw the real one can show a different board. The writer's own game puts the real
   file back at its next sync, and the boards agree again.
5. **Game date is the race clock; real time only bounds the race.** Firsts are compared by game
   date. Time warp gives no advantage, because it spends game days. The optional end date is
   the only place real time enters.
6. **A first is derived, never stored.** The board is recomputed from the standings at every
   sync. Taking a first, losing one and getting one back are all the same recomputation.
7. **Single-player rules hold unchanged inside a race.** Rewind, Re-Fly, Revert, the ledger
   safety rules and the committed-value rule work on a player's own data exactly as they do in
   single player. There is one exception: a quickload or a load never goes back past a merged
   flight (7.16). Nothing a rival does can lower a value a player earned, because nothing a
   rival does reaches the ledger.
8. **One writer per file, forever.** Every file in the shared folder is written by exactly one
   player. The sync service never sees a conflict.
9. **An isolated mode.** Multiplayer saves are created only through the race setup dialog and
   carry a mark. Every line of multiplayer code runs behind that mark. A single-player save
   never becomes a race save, and a race save never stops being one: the mark is stored
   where a build without race code keeps it untouched (6.2).
10. **Disclose, do not block.** A race is played among friends. Other versions of mods, mods that
    change no flight, changed difficulty settings and cheat or debug tool use are shown next to
    the player's name. Nothing is refused for them, and nothing is taken from the player's own
    game. Two
    things are held instead of shown, by owner ruling: stock's "allow other launch sites"
    (7.3) and the progression difficulty settings (7.12); a save from before a merged
    flight does not load, because that would change what the others already have (7.16);
    and a race whose creator chose that only players with exactly its mods can play refuses a
    game whose gameplay mods, tech tree or counted parts are not the race's (7.2). What costs points is one test, stated once in 7.8: a date
    scores only when it is verified, no listed tool or mark reached it (in a test game the
    test tooling excepted), and no part outside the counted sets, or with changed values,
    was on the way to it (7.12, owner rulings).
11. **Reuse before invention.** Ghost playback, map presence, the milestone rows and their
    once-ever walk, the shared window chrome and styles and the safe-write file helpers
    already exist. This feature adds the exchange, the sites, the looks, the board and its
    window.

---

## 3. Terminology

| Term | Definition |
|------|------------|
| Race | One whole multiplayer game, played by up to four players as full Sandbox, Science or Career games and scored across every milestone; not a contest for one goal. On disk: a manifest, a set of players, the ladder, an optional end date and house rules, rooted in one shared folder. |
| Creator | The player who created the race. They write the race manifest once. They have no other special role. |
| Player id | Stable GUID identifying a player, generated at first setup. The display name is separate. |
| Rival | Any other player in the race, as seen from the local player. |
| Race save | A save created through the race setup dialog. A normal Sandbox, Science or Career save with a race mark in a scenario node of its own (6.2). |
| Test game | A race created by the test tools (the automation command seam's create step, or the harness's fixture writer staging a race save before the game starts), never by the setup dialog, and named "Test game" to every player. In it the test-tools mark alone does not stop a flight from scoring; every other rule is a normal race's (7.12). Any other race is a normal game. |
| Site | One of four fixed space center locations on Kerbin's equator. Site 0 is the stock KSC. |
| Home site | The site a player is assigned. Their working space center stands there. |
| Alternate launch site | A stock non-KSC launch site (the Dessert pad and airfield, Woomerang, the Island airfield). They exist only with the Making History expansion (7.3). Common to all players. |
| Launch area | The pad and the whole runway of each of the four sites, and the pad or airstrip of each alternate launch site, with a margin. Part of the site table, so identical in every game. A rival's leftovers inside one are never shown (section 7.7). |
| Color | The one color a player's ships, orbits and messages show in. Four colors, no two players the same. `look` in the files. |
| Suit | What a player's kerbals wear. Four suits, picked apart from the color; two players may wear the same. |
| Look | A player's color and suit together. |
| Shared folder | The folder synced by the players' file-sharing service. Parsek reads all of it and writes only the local player's subtree (the creator also writes the manifest, once). |
| Standing | One immutable export file: a player's complete public state at one moment (section 6.1). |
| Payload | The files a standing's flights are played from, stored under the player's subtree, each named by id and content hash so a file never changes: per flight a trajectory and a ghost snapshot, both copies made for sharing with everything private taken out (6.3), and per tree one small tree file. |
| Share number | The number of a standing (`seq`). It alone says which of a player's standings is newer; the real-time stamp does not (6.5). |
| Leftover | What a finished rival flight left in the world: a vessel in orbit or on a surface, shown as a ghost for as long as its owner's game says it is there (7.7). |
| Game date | The game's own clock. Stored and compared to the exact second of game time; shown as a day and a time of day in the race's calendar (6.6). |
| Rival store | The in-memory, read-only set of rivals' recordings, flags and milestones built from the latest complete standing of each rival and the small tree files it names (never a trajectory or a craft file). Not part of the save. |
| Ladder | The fixed list of milestones that count in a race, each with a point value (section 7.9). |
| First / holder | For a ladder milestone, the earliest game date any player reached it, and the player or players who did. |
| Place | 1st to 4th: the order in which the players reached a milestone, by game date (7.8). |
| Board | The derived table of every player's date for every ladder milestone, the places and the points. |
| Frontier | The latest game date a player has committed anything at. Shows whether a rival is pushing forward or polishing early dates. |
| End date | The optional real-time moment after which the board is final. |
| Stage | The time from one end date to the next (7.10). The first ends at the date the creator set. A stage is named by its end. |
| Extension | The start of the next stage by two players, with its new end date. The winner of the stage before it is announced then (7.10). |
| House rule | An optional race setting chosen by the creator, for example "no retakes". |

---

## 4. Mental model

### 4.1 The shared folder

```
<SharedFolder>/                     (one sync service per race)
  race.cfg                          single writer: the creator, written once
  content.cfg                       only in a game with gameplay mods: its content table
                                    (6.1), written by the creator before race.cfg
  players/
    p_ana/                          single writer: Ana, forever
      player.cfg                    the join record: id, site slot, join stamp, the
                                    name and look chosen then; written once
      standings/
        000006.pstd                 one immutable file per export
        000005.pstd
        ...
      payload/                      every file is named by id AND content hash,
        <recordingId>.<hash>.prec   written once, before the standing that first
        <recordingId>.<hash>_ghost.craft   names it; never changed
        trees/
          <treeId>.<hash>.cfg       tree topology and the proofs of its flight files
    p_bogdan/
      ...
```

And on each player's own machine, beside the save, never synced and never named by the save:

```
saves/<save>/Parsek/Race/
  local.cfg                         this machine's settings: the shared folder
                                    location, the show-ghosts toggles, the digest
                                    of the last export, the time of the last sync,
                                    and what the player was last told
  race.cfg                          a copy of the race file, taken at create or join
  content.cfg                       the same of the game's own content table, when it has one
  own/player.cfg                    a copy of this player's join record
  own/index.cfg                     which shared file each recording version became
  own/standings/                    a copy of the standings this player exported
  own/payload/                      the payload of standings not yet whole in the
                                    shared folder, and of the last standing before
                                    the end date (6.3)
  rivals/<playerId>/                the local copy the game plays from:
    player.cfg                      a copy of that rival's join record
    standings/                      the standing in effect for that rival and the
                                    few older ones the rules need (6.3)
    payload/...                     the recording files the one in effect names
    witness.cfg                     what this machine has seen of that rival (7.15)
```

### 4.2 Data flow

```
 OWN SAVE (authoritative, private)             SHARED FOLDER
 ---------------------------------             -------------
 committed recordings, effective  --export-->  players/<me>/payload/...
 ledger milestones, flags, look                players/<me>/standings/N.pstd
        ^
        |  nothing ever flows back
        |  into the save
        |
 RIVAL STORE (derived, read-only)  <--import-- players/<rival>/standings/max
 rival recordings, flags,                      + the payload it names
 milestones, looks, sites                      (copied to a local cache)
        |
        +--> ghost playback (flight, map, tracking station)
        +--> rival flags (readable objects, never saved)
        +--> the board --> Space Race window, one-shot messages
```

### 4.3 What crosses and what never does

| Shared (public state) | Never shared |
|-----------------------|--------------|
| Committed, effective recordings, as copies made for sharing: trajectory, part events, ghost snapshot, flag events (with who planted the flag) | Funds, science, reputation and every ledger row except the milestone dates below. The save's own trajectory file holds the first three at every point, so it is never shared as it is: the copy has them set to zero (6.3) |
| Tree topology (so debris and stages replay with their parent) | Contracts, strategies, tech, part purchases |
| Vessel and mission names; one that is a kerbal's name goes out as "Kerbal on EVA", and a rescue contract's ship without the kerbal ("Kerbal's Shipwreck"); a name the player typed goes out as typed | The roster, crew assignments, kerbal stats, and kerbal names anywhere but on a flag |
| Milestone table: stock milestone id (every once-ever one, on the ladder or not), game date reached, the recording that reached it | Vessel snapshots used for spawning (rivals never spawn) |
| Leftovers: which flights left a vessel in the world, from when until when | Rewind points, quicksaves, unmerged flights, an open Re-Fly session |
| Look, display name, site slot | A route's cargo, its stock and money, and why it waits |
| The loops the player flies (7.7): which recordings, and from when until when. Of a plain one the first launch and the time between launches; of one to a moon or round the Sun its next 12 launches and its newest 40 past ones, each with its date, its turn and the orbits it is aimed on | Every other loop, which shows its flight once; the exporter logs why |
| Disclosure facts: mod list, difficulty settings and their digest, cheat and debug tool use per flight, whether test tooling ran in the save | Facility levels, tech, anything else of the career |
| Frontier (latest committed game date) | Anything from a save that is not a race save |
| With R9 (2027-01-02, not built yet): the player's totals, and for each record they set the value, the date and the flight: at most the ship's weight, value, parts, thrust, antennas and kerbals aboard as numbers, what an instrument read, the science of one transmission, the ore under a drill (with the flight's date that tells the place) and the cargo handed over by a supply flight flown by hand | Kerbals' names, the science total, a depot and its contents, what a loop or route carries, that a flight was flown again |

### 4.4 Read from the shared folder, or copy?

The owner asked for this to be analyzed. The choice is where the game takes a rival's files
from while it plays.

| | Read directly from the shared folder | Copy into the save's folder, play from the copy |
|---|---|---|
| Folder offline, drive unplugged, sync client closed | Rivals vanish, or the game stalls on a missing path | Nothing changes; the last synced rivals keep playing |
| Cloud "online-only" files | The first read of a file downloads it, which can freeze the game for seconds, possibly in the middle of a flight | The download happens in the copy step (15.9), never while a ghost needs the file |
| A file changes or disappears while a ghost is playing it | Possible: the sync client rewrites files whenever it likes | Impossible: the copy changes only when Parsek applies a new standing, at a scene change |
| Half-synced state | Must be handled on every read | Handled once, at copy time: a standing counts only when it is whole and everything it names is in the folder, and a flight plays only when its files are copied and match their proof |
| Noticing edited files (7.15) | Nothing local to compare against | The copy and the witness log are the comparison |
| Disk space | None extra | One copy of each rival flight in use (flights are small: trajectories and one craft snapshot each) |
| Freshness | Always the folder's latest | The latest as of the last sync; a sync runs at the ticks of 7.5 (a save load, entering the Space Center or the Tracking Station, a slow poll there, Sync now) |
| Moving or renaming the shared folder | The game breaks until the path is fixed | The game plays on; only sharing pauses until the path is fixed in Settings |

**Decision: copy.** The shared folder is transport only. Only the copy step touches it
(15.9), apart from the setup dialog and the location change in Settings, which check and
write it when the player presses a button (7.2, 15.9); everything the game shows and
everything it scores comes from the local copy. The
same holds in the
other direction: an export is written to the local `own/` folder first and then copied out,
so a full or missing shared folder never loses an export, it only delays it.

The copy is a cache, not data: deleting `Race/rivals/` costs nothing but a re-copy at the next
sync, and it is never included in a save, a quicksave or a backup of the save file itself.
What it keeps is bounded: what each rival's standing in effect names, the few older
standings the rules need (6.3); a file no kept standing names is deleted at an import tick
outside a flight.

**Where the location is stored.** In `local.cfg` beside the save, not inside the save file.
The location belongs to the machine (the same race folder is `D:\Dropbox\Race` on one PC
and `/home/ana/Dropbox/Race` on another), and a setting stored in the save file would be
rolled back by a quickload or a rewind to whatever it was when that save was written.

---

## 5. What is kept from the co-op design

The deprecated co-op design (`docs/dev/done/design-coop-async-multiplayer.md`) had two halves.
The exchange half carries over in simplified form. The interaction half is gone, because there
is no interaction.

| Co-op design element | Here |
|----------------------|------|
| Shared folder, one write-only subfolder per player, no server | Kept (4.1) |
| Player identity: stable id plus display name | Kept (6.1, 7.2) |
| Payload written first, envelope last, hashes gate integrity | Kept (6.3) |
| Safe-write with retry, cloud-placeholder and sync-conflict-copy handling | Kept (9) |
| Missing-parts ghosts render with the absent parts skipped | Kept (7.6) |
| Ordered packet log, per-player seq with gap detection, import journal in the save | Replaced by latest-snapshot-wins standings; no ordering between files matters (principle 3) |
| Retirement records for rewound or re-flown flights | Dropped: the next standing simply no longer lists the flight |
| "Exported" freeze on the optimizer and on ledger ordering fields | Dropped: payloads are named by id and content hash, so a rewritten recording is just a new payload |
| Foreign recordings as citizens of the committed list, with an ownership fence | Replaced by a separate rival store that the save never contains (6.4) |
| Checkpoint 0: cloning the founder's save | Dropped: every player starts a fresh save from the race manifest |
| Contract and applicant regeneration on join | Dropped (fresh saves) |
| Foreign vessel spawning and full control, tip claims, the arbitration fold, the salvage ladder | Dropped |
| Pooled economy: merged ledger walk, once-ever cross-player spends, merge debt, shared reservation, capture key, baseline pinning | Dropped |
| Held earnings, finality, heartbeats, away marks | Dropped |
| Crew ownership, crew claims, stand-in convergence, roster cap rules | Dropped: rosters are private |
| "Shared stays shared" after a load | Dropped: nothing depends on a shared flight, so a load can unshare it |
| Mod allowlist | The gameplay mods are the ones the creator has installed; who has exactly these scores, and the creator chooses whether others may play without scoring (7.2, owner, 2026-12-24); all other mods are only shown (principle 10) |
| Attribution in the timeline and Recordings windows | Replaced by the Space Race window; single-player windows are unchanged |

New in this design: the race manifest and setup dialog, the Start New window and the race mark,
the four sites with terrain and scenery, the looks, the ladder and the board, the Space Race
window, the end date and the house rules, readable rival flags, leftovers.

---

## 6. Data model

All exchange files are KSP ConfigNode text. Names below are proposals; the implementation plan
fixes them.

### 6.1 New types

```
RaceManifest (race.cfg, written once by the creator)
  raceId: string            - "race_" + Guid("N")
  name: string
  raceFormat: int           - version of the exchange format (starts at 1); the race
                              keeps it for life, and every player's game writes it
                              whatever newer one it knows (6.3)
  createdRealTime: string   - fixed-format UTC timestamp (6.5)
  gameMode: string          - SANDBOX, SCIENCE_SANDBOX or CAREER
  DIFFICULTY { }            - the difficulty every save is created from: an explicit,
                              ordered list of stock difficulty settings only, named
                              field by field (7.12); never the whole GameParameters
                              node, and no mod's custom settings node
  difficultyDigest: string  - hash of those values in that order, for disclosure
  ladderId: string          - which ladder table applies ("standard-1")
  dateUnit: string          - how game dates are compared; always SECOND in this
                              format (6.6)
  calendar: string          - KERBIN, EARTH, or a planet pack's lengths of a minute, an
                              hour, a day and a year in seconds ("60 3600 36000
                              15768000"): how long a displayed day is, the same
                              for every player (6.6); display only, it never affects
                              scoring; taken from the creator's own calendar
                              at creation (owner, 2026-11-15)
  alternateSites: bool      - the stock alternate launch sites are in use (7.3);
                              false unless the creator turns it on
  endRealTime: string       - optional; empty = no limit
  noRetakes: bool           - house rule (7.11); false unless the creator turns it on
  siteTableId: string       - which site table applies ("kerbin-equator-1", 7.3)
  contentTableId: string    - which race content table applies ("race-content-1",
                              7.2): the stock tree and the parts with their values,
                              shipped with the mod, frozen per game; or "game-" and 16
                              hex digits, the table in content.cfg (below). Absent in a
                              race made by a build that ships no table: compared with none
  PART_SETS { SET ... }     - all-parts alone in every race made since 2026-12-30: each
                              part counts; a build from before it refuses the race.
                              In an older one the part sets the creator ticked: any of
                              making-history, breaking-ground, restock-plus; the
                              dialog starts with the ones the creator has
                              installed (owner, 2026-12-22). The base set always
                              counts and is not listed (7.2)
  allowUnscoredPlay: bool   - players who differ may play without scoring (7.2); true
                              unless the creator chose that they cannot play
  testGame: bool            - a test game (7.12): written True only by the test
                              tools (the automation command seam's create step, or
                              the harness's fixture writer before the game starts);
                              absent or False in every race made from the setup
                              dialog, and absent reads as False. No path a player
                              can reach sets it. Fixed after creation like every
                              other field
  parsekVersion: string     - informational
  MOD_LIST { MOD id version ... } - the creator's mods, informational

RaceContentTable (named by contentTableId: shipped with the mod and never in the folder, or,
in a game with gameplay mods, content.cfg in the folder)
  NODE { id cost anyToUnlock hideEmpty PARENT ... }
                            - every node of the stock tech tree: id, science cost,
                              the any-or-all flag, the hidden-when-empty flag
                              (stock's own key names) and the ids it needs first
  PART { name set VERSION { sources node entryCost VALUES MODULES VARIANT ... } ... }
                            - every part of the base game, Making History, Breaking
                              Ground and ReStock+: runtime dot-form name, its set,
                              and one version per install it differs in (stock, with
                              ReStock, with ReStock+): its node, its entry cost, the
                              fingerprint of its gameplay values, its modules, and
                              one fingerprint per variant that changes values
  UPGRADE { name node entryCost }
                            - every stock part upgrade (`PARTUPGRADE`) a part names
  EXPERIMENT { id baseValue scienceCap dataScale }
                            - every stock science experiment definition
  BODY { name landed splashed flyingLow flyingHigh spaceLow spaceHigh recovery }
                            - each stock body's science multipliers
  (what is compared, and what a difference does, are in 7.2)
  content.cfg is the same text format, made by the creator's game from the shipped table (7.2),
  with three things a shipped table may not have:
    mod = <folder>|<title>|<version>, one line per gameplay mod of the game
    the part set "game", which always counts: the parts of those mods
    a part of an expansion without a "values" line: the creator lacks it, so what the
    mods make of it is not known, and whoever has it is held to nothing
    the planets those mods add
  Its id is "game-" and the first 16 hex digits of the SHA-256 of everything but the id line,
  so a changed file is not the game's. At most 16 MB and 200000 lines; race.cfg keeps its 256 KB

PlayerManifest (players/<id>/player.cfg, single writer = that player)
                            - the join record: written once, at the join, and never
                              edited. A later name, look or site travels in the
                              player's standings (LOOK below), so no shared file
                              ever changes
  raceFormat: int           - the exchange format of the file (6.3), read first
  playerId: string          - "p_" + Guid("N"), generated when the player joins
  displayName: string       - as chosen at the join; unique within the race (7.2), at
                              most 8 characters (owner, 2026-12-23); a longer one in
                              a file is cut to 8 where it is shown
  kind: string              - HUMAN (default), RECORDED or AI (15.10); the first
                              build writes and accepts only HUMAN
  raceId: string            - the race this record belongs to; a record of another
                              race in the same folder takes no seat (two creators at
                              once). Absent: this race's
  look: int                 - 0..3 (7.4), the color as chosen at the join
  suit: int                 - 0..3 (7.4), written only where it is not the suit of the
                              same number as the color; absent = that one
  siteSlot: int             - 0..3 (7.3), as assigned at the join; the one case in
                              which it changes is two joins at the same moment (7.3)
  joinedRealTime: string

Standing (players/<id>/standings/<seq>.pstd, immutable, written LAST)
  seq: int                  - the share number: per-player, rising; it alone says
                              which standing is newer (6.5)
  playerId: string          - must match the subtree
  exportedRealTime: string  - the writer's clock when the newest change in it was
                              first seen (6.5)
  lastByClock: string       - optional: the writer's clock was found to be slow after
                              an end, so the date above is the latest one known; this
                              is the date of the writer's newest standing that has it
                              from the clock (7.10)
  prevSeq: int              - the seq of the standing prevHash names (empty for the
                              first); with it a pruned older standing ("history
                              incomplete") is told apart from another file under
                              that seq ("chain broken", 7.15)
  prevHash: string          - content hash of the standing with the next lower seq
                              in this player's folder (empty for the first); makes
                              the standings a chain (7.15)
  note: string              - optional: why this standing was written when the
                              public state did not change (a heal, 7.15; the first
                              sync after an end, 7.10)
  frontierUT: double        - latest committed game date
  stopped: bool             - optional: the player chose "Stop here"
                              (7.10)
  COUNTS { at seq proof }   - optional: the writer's own standing that
                              counts for the last end that has passed, while it
                              knows of no extension from there (7.10); empty
                              seq = it has none, because it joined after the end
  NEXT { from to }          - optional: the writer chose another stage after the
                              end "from" and proposes the end "to", both UTC (7.10)
  STAGES { STAGE from to by madeAt { COUNTED playerId seq proof ... } ... }
                            - optional: every extension the writer knows,
                              its own and the others' (7.10). from = the end it goes on
                              from, to = the new end, both UTC; by = the player who made
                              it; COUNTED = the one standing of each player that
                              counts for the end it goes on from, with its SHA-256 proof;
                              for the writer their own word, for the others what the
                              writer had
  raceFormat: int
  LOOK { displayName look suit siteSlot }
                            - the player's name, color, suit (as in player.cfg) and site now (7.2, 7.3); they
                              win over the ones in player.cfg
  RECORDINGS { REC id tree startUT endUT prec ghost
         recordingFormatVersion recordingSchemaGeneration launchSite
         TOOL ... UNCOUNTED ... }
                            - one row per effective committed recording. The rows are
                              in the standing itself, so a board is checked from one
                              whole file and never waits for another; the two long
                              proofs of each payload file are in the tree file
                              instead (TREES below), because a standing goes out
                              again whole at every export. A row holds the
                              recording's game-date
                              range, its own recording format (one save can hold
                              two, so a newer one hides only that flight, 6.3) and
                              its two payload files: prec and ghost are
                              their 16-character hash names. launchSite
                              is the site's name, only in the row of a flight that
                              begins at a launch (7.13). One TOOL child
                              (kind, detail, ut) per cheat, debug or test tool used
                              while it was flown, ut = the game date it was first used
                              (7.12); the codec derives ToolsFromUT, the least of
                              those dates, and the tool ids. One UNCOUNTED child
                              (name, ut, why) per part outside the game's counted
                              part sets, or counted with changed values, that was
                              on the path to this recording's vessel, ut = the
                              earliest game date it was on that path (7.12), the
                              four earliest at most; every game checks them
                              against the payload when the payload has arrived. A TOOL, UNCOUNTED or SAVE_MARK
                              kind a build does not know still marks the date, so
                              an older Parsek never scores what a newer one does
                              not
  TREES { TREE id hash proof ... }
                            - their trees: each tree file's 16-character hash name
                              and SHA-256 proof. A tree file holds two nodes:
                              PROOFS { P id prec ghost }, the SHA-256 proof of each
                              payload file the rows name, and the production
                              RecordingTree node holding only the tree's effective
                              recordings, written by the production writer and cut
                              to one key list: what the tree reader needs; per
                              recording id, vesselName, startUT, endUT,
                              parentAnchorRecordingId, chainId, chainIndex,
                              recordedVesselGuid and vesselPersistentId (which
                              vessel continues through a merge, 7.12) and the
                              recording's format and schema generation; and
                              the terminal and endpoint keys (terminal state,
                              terminal orbit, end position, endpoint body,
                              isDebris) that leftovers are built from (7.6). No
                              other key of the save leaves it
  MILESTONES { M id ut recordingId since inOrbit ... }
                            - the player's milestone table (7.8): every once-ever
                              stock milestone, by its stock qualified id
                              (Mun/Landing, ReachedSpace); the board maps the ids
                              to ladder rows (7.9), so a ladder retune needs no
                              new export. ut is the exact game time in seconds,
                              which the board compares (6.6).
                              One entry per date on record, so
                              usually one per milestone and two after a rewind
                              and an earlier re-earn; since = the seq of this
                              player's standing in which this exact date first
                              appeared, carried forward unchanged while the date
                              stands (7.10, 7.11); inOrbit = True only on a
                              docking that was in orbit (7.9), absent otherwise.
                              A fly-by of a ship nobody was
                              flying has a child COAST: the orbit its flight left it
                              on and, in REACHED, the orbit and the sphere of
                              influence of the body, the proof of a date after the
                              end of the flight (7.8)
  LEFTOVERS { L recordingId fromUT untilUT vtype lost lost ... }
                            - what the player's flights left in the world and for
                              how long (7.7); untilUT empty = still there; vtype =
                              the leftover's vessel type, so its map icon is right
                              from scene load (empty when unknown); one lost for
                              each date at which another ship broke parts off it:
                              the date and the parts' numbers in the shared craft
  FLAGS { F recordingId site placedBy plaque flagUrl body lat lon alt rot ut pickupUT ... }
                            - every flag planted in an effective recording, read
                              from its flag events: where, by whom, the plaque
                              text, from when (ut) and until when (pickupUT, empty
                              while it stands; 7.7). The typed texts keep their line
                              ends: what a cfg value cannot hold is written as % and
                              four hex digits
  LOOPS { LOOP kind=even tree firstUT everyS startUT fromUT untilUT
          { SHIP recordingId startUT endUT drawnUntilUT ... }
          LOOP kind=listed tree fromUT untilUT number
          { WAY { SHIP recordingId part part ...
                  { BESIDE recordingId orbit clock from comes leaves then slides
                    slidesBack circlesAside wayIn ahead at at ...
                    along along ... } ... } ...
            HIDES recordingId ... parts
            LAUNCH ut turn way orbit orbit ... tilt ... hurry ... aside ... } ... }
                            - the missions the player flies again and again (7.7,
                              R7-12): launch n leaves at firstUT + n x everyS and is
                              the flight from startUT on, moved in time and nothing
                              else. fromUT and untilUT are the dates between which
                              the loop flew so (untilUT empty = it still does); a
                              loop that was changed has one row for each time. SHIP is
                              one recording with the part that is shown;
                              drawnUntilUT, when it is there, is how long it stays
                              where the recording left it. Nothing in it moves with
                              the clock, so an open loop never makes a new standing.
                              A "listed" one tells each launch (to moons, round the
                              Sun, to planets): its date, how far the whole flight is turned
                              about the axis of its body (degrees), the WAY it flies
                              (from 0), and its own orbits (body sma ecc inc lan
                              argPe mna epoch). "tilt" (body, latitude and
                              longitude of an axis, degrees) is how what was
                              recorded at that body is turned into the orbit of a
                              station there before it is turned about the body's
                              own axis; the launch's own orbits have it already. A
                              flight that is at a body twice may have several there:
                              a part takes the first, or the one its seventh word
                              names (from 1; the sixth is 0 then where it is beside no
                              station), and 0 degrees are no turn. A WAY is written once for all
                              launches that fly alike; a part is seconds after the
                              launch, the recorded date, its length, degrees beside
                              the launch's turn, and "-" for the recording, "stands"
                              for a ship that waits on the ground, which orbit of
                              the launch, or "hangs" and that orbit for a ship that
                              waits there at one place in space. Where several ships
                              fly the loop at once each has a row, the further ones
                              with their number, from 1. A build that knows neither
                              reads the first of these rows, and shows the flight
                              once for a row with "hangs". A part with a sixth word
                              is flown beside a station of the player: the number of
                              the BESIDE (from 1), which says the flight that left
                              the station, which orbit of the launch it is on, where
                              the ship is beside it (at: recorded date, metres and
                              attitude in the station's axes), between which dates it
                              comes over from its own path or leaves for it, and the
                              orbit the station had when the ship was recorded
                              (then), for a path that moves with it. "slides" are
                              the dates between which a ship that no coast brings to
                              its station slides over from its own path to there,
                              "slidesBack" those between which it slides back from
                              the station it leaves; one of the two at most.
                              "circlesAside" are two places round the body, in the
                              frame of "then", for a ship that circles before it is
                              back on its own path: it circles as far beside that
                              as the second place is from the first. With "slides"
                              it goes from the station to there, with "slidesBack"
                              from there to its own path.
                              "wayIn" goes with "slides" where the station's orbit
                              may be a wholly different one (a launch to another
                              planet): the date the ship meets its station, and the
                              radius above the air it is taken no lower than. Both
                              games move it by the same rule (Core/StationWayIn).
                              "ahead" is how many seconds after the ship's clock
                              the station is where that path moves with it: the
                              own game may aim a ship a little early or late.
                              "clock = ship"
                              is a station that goes by the clock of the ship, and
                              "from" the number of the BESIDE it comes over from:
                              the station it leaves, or the orbit it was aimed at
                              when its station was pushed on its way (no flight,
                              no "at"; nobody sees a station there).
                              "along" is the way in along the station's orbit, up
                              to the first "at": recorded date, and metres away
                              from the planet, forward and out of the plane of the
                              orbit; at least two, or none.
                              "hurry" (the number of a ship in its WAY from 1,
                              seconds, and from when until when after the launch) is a
                              ship that flies faster or slower for a time to meet its
                              station: it gains those seconds on its clock, slowly at
                              first and at the end, and its parts go by that clock; 40
                              in a launch at most. "aside" (the number of a ship in
                              its WAY from 1, from when until when after the launch,
                              metres away from the planet, forward and out of the
                              plane of the orbit) is a ship that begins to go round an
                              orbit of its own while it is still beside the station it
                              left: so far off that orbit at first, and on it at the
                              end, slowly at both ends; one a ship, 100 km at most. A
                              build that does not know it has the ship on the orbit.
                              HIDES names the
                              parts of a recording that no launch shows, by their
                              numbers in the shared craft: those of a station the ship
                              is docked at on its way. A build that
                              does not know it shows the flight once. 12
                              launches ahead, filled up when 4 are left, and the newest 40 past ones, 52 at most: a new
                              standing for
                              every eighth launch, and a launch once written stays
                              Optional: a build without it shows the flight once. At
                              most 2,000 nodes: past that the launches that have left go
                              first, then those further ahead than the next 5, then
                              the loops that ended longest ago. A row that does not read, names a
                              recording that is not shared, overlaps one before it or
                              has a kind this build does not know is left out alone
                              and counted, never the file
  STATS { S id r v ut recordingId ... }
                            - the player's own numbers for the tabs Statistics and
                              Records (7.13, R9), a row for each entry that has a
                              value: id = the entry, of an entry of a world with "/"
                              and the world behind it (peak/Mun), of one with names
                              with the name (supply/LiquidFuel); r = the number of
                              its rule; v = the value in metres, seconds, tonnes and
                              so on, rounded to what the tab shows, of a milestone
                              without points its date. A record and a milestone have
                              the date and the flight that shows it too, a total neither.
                              At most 1,000 rows. A row that does not read, or comes
                              second under one id, is left out alone; an id that a
                              build does not know is passed over. Optional: a
                              standing without it has no numbers yet. They are part
                              of what makes a standing new, but for those that a
                              rival's doing changes, and never of when a flight was
                              shared (7.5). While a mission cannot be read, what was
                              last shared of it stays
  NAMES { }                                  - mission and vessel names
  DISCLOSURE { MOD_LIST { MOD id version ... }, DIFFICULTY { }, testTooling,
               DEBUG_COMPLETION ..., SAVE_MARK ..., contentDiffers }
                            - MOD_LIST and DIFFICULTY are written as in race.cfg and
                              compared with it value by value, so neither needs a
                              digest here (2026-12-23); DIFFICULTY: the save's
                              current values of the same
                              ordered list of stock settings, so the window can name
                              which settings differ from the manifest's (7.12);
                              testTooling: Parsek's test tooling ran in this save
                              (7.12); one DEBUG_COMPLETION row (milestone id, ut)
                              per milestone completed with a debug action
                              (7.12); one SAVE_MARK row
                              (kind, detail, ut) per save-wide dated mark: a debug
                              action that adds science, funds or reputation or
                              unlocks technology used while no flight was recorded,
                              or a tech node bought while the tree differed from the
                              race content table (7.2, 7.12). All three are kept on
                              the race scenario node (RaceLink below).
                              contentDiffers: what the game's tree and counted parts
                              differ in at its last load, empty when nothing does,
                              so the window can show the player as not scoring (7.13)
  SEEN { RIVAL playerId seq hash ... }       - highest standing of each rival applied
                                               BEFORE this one was written, with its
                                               content hash: a receipt (7.11, 7.15)
  signature: string         - reserved, empty in the first build (7.15, step A)
  (last line of the file)   - the self-proof line: the byte count and the SHA-256 of
                              everything before it, as a ConfigNode comment (6.3)

RaceLink (the race mark; in the save, in a scenario node of its own, 7.1)
  raceLinkFormat: int       - version of the mark (starts at 1); registered in
                              SaveFormat.cs as the race-link row (15.7)
  raceId, playerId, siteSlot
  siteTableId, ladderId, dateUnit, calendar, alternateSites
  contentTableId, partSets, allowUnscoredPlay
  gameMode, difficultyDigest
  (identity and choices that never change after the save is created, so every
   kind of load can take it from the loaded save as is; siteSlot can change once,
   before the first launch, when two players joined at the same moment, 7.3. The
   display name and the
   look are NOT here: they are cosmetic, may change, and live in local.cfg and
   in the standings)
  The same scenario node carries two children with the lifetime of the save:
  SHARED { through }: how many of this player's standings were in the shared folder
  (7.2, 15.7), and
  RACE_FACTS (test tooling ran, the debug completions, the save marks; 7.12; which
  ship made each first fly-by and when, 7.8). A
  cold load and a quickload take it from the loaded save; a rewind, a Re-Fly start
  and a discarded Re-Fly keep what was known as well (15.7). No suit state is
  kept: the suit is the player's one for the game, and every load dresses the roster in it
  (7.4).

RaceLocal (saves/<save>/Parsek/Race/local.cfg; this machine only, not in the save)
  sharedFolderPath: string  - chosen in the setup dialog, editable in Settings (7.2)
  displayName, look, suit   - the player's name, color and suit now; they go out with the
                              next standing
  saveFolder: string        - the name of the save this file belongs to, so that a
                              copy of the save on the same PC is noticed (8, 3a)
  lastStandingDigest: string - hash of the last exported public state
  lastSyncRealTime: string  - when a sync last reached the shared folder (6.5);
                              Continue shows it (7.2)
  firstImportDone: bool     - the first import after joining has completed; until it
                              has, this game writes no standing (7.5)
  MOVED { playerId siteSlot } - the site this player moved to as the later of two who
                              joined at the same moment (7.3); it goes before the
                              siteSlot of the race mark in every save of this folder
  TOLD { ROW id ut holders ... REACHED { PLAYER id rows } } - who held each first
                              when the player was last told, and which milestones of
                              each other player they know of, so that what happened
                              while the game was closed is still announced, once (7.8)
                              A child END { winners players held } is the final result
                              the player was told (7.10)
  endSoonTold, endPassedTold: string - the end date whose message "ends in 1 hour", and
                              whose message "time is up", is done with (7.10)
  SHOW { RIVAL { playerId show map } ... } - what the player switched off of a rival: show = the
                              Space Race window's toggle, map = the filter button (7.7); no row
                              or no key means shown
  Beside it: Race/race.cfg and Race/own/player.cfg, copies of the race file and of
  this player's join record. Settings rebuilds the shared files from them (7.2).
  When local.cfg is lost, the name and look are read back from the newest standing of
  the own mirror, else from the join record: the save's copy, or, once the player has set
  the folder again, the one there. The keys may be absent until then.

RivalCache (local files under saves/<save>/Parsek/Race/rivals/<playerId>/, not named
            by the save, never exported; rebuilt from the folder if deleted)
  the applied standing, the kept older standings (6.3) and the payload files the
  applied standing names
  witness.cfg: seq and content hash of every standing of that rival this machine
               has applied, with the local time it first saw each and, when another
               player's receipt said otherwise at that moment, the hash that one names
               (7.15), and every standing it refused, with the reason and the file at
               fault, so a refused file stays refused at the next scene load, until
               the file at fault is right again (7.15). At most 2000 rows of each kind,
               the lowest numbers go first

OwnMirror (local files under saves/<save>/Parsek/Race/own/, never synced)
  a copy of the standings this player exported, to detect and undo changes
  somebody else made to this player's subtree in the shared folder (7.15),
  and the payload of the standings that are not yet whole in the shared
  folder and of the last standing before the end date (6.3)

Board (derived, runtime only; section 7.8)
```

### 6.2 Changes to existing types

There is no owner tag on `Recording`, `RecordingTree` or `GameAction`: a rival's recording
never becomes one of those in the local stores (6.4). The tree and ledger types gain no new
fields; the ledger gains one additive action type (below).

The player's own data gains two small facts that base Parsek does not keep today. Both are
additive (an optional child node, a new enum member), so neither bumps a format (the save
format policy's additive rule), and both are written only in a race save, which is marked
from its creation (principle 9), so a single-player save stays byte-identical:

- which of the listed tools were used during the flight, each with the game date it was
  first used (7.12; addition A3 of 15.11), kept on the recording. Single player detects
  them and writes log lines only, so there is nothing to derive this from at export time;
- that a committed flight's vessel was later deleted or destroyed outside any recording
  (7.7; addition A2). Today nothing records that end. It is kept in the ledger as a new
  action type, `VesselEnded` (the recording, the vessel name, deleted or destroyed), so it
  follows the effective ledger, tombstones and deduplication like a recovery row and moves
  no pool. After a rewind to before it, it stays, as single player's recovery row does
  there; a revert, a quickload and every other load of a state from before it take it back.
  A destroy event also fires when a scene unloads and when the game quits, so the destroyed
  end is taken from stock `Vessel.Die`, which runs for neither, and a vessel a recorder is
  recording is left to the recorder. A loss that Parsek itself makes good (after a rewind it
  spawns a lost vessel again, a few times) is not an end, and neither is one a committed
  later flight of the vessel makes void. A deleted vessel needs no new row: single player
  already keeps one (`VesselTerminated`).

The race mark is NOT a child of the PARSEK node. It is the node of a second, tiny scenario
module (`ParsekRaceScenario`), for two reasons the reviews found:

- A build without race code does not carry unknown children of the PARSEK node (the
  save-format policy holds named stores, not arbitrary children), so a mark stored there
  would be lost the first time an older build saved the game. A scenario node whose type the
  running build does not know is kept by stock as it is and written back (answered on
  2026-12-22 from the decompiled stock code, KSP 1.12.5: `Game(ConfigNode)` keeps every
  `SCENARIO` child as a proto with a full copy of its node, and a save writes back the ones with
  no live module as they were loaded). The save files Parsek itself rewrites, the rewind copies,
  the Discard Re-fly write of `persistent.sfs` and the test-batch crash reconcile, go through the
  same reader and writer or copy the file.
- The mark is needed before any scenario module has loaded: the sites must be applied before
  the Space Center scene builds (7.1). The game's list of scenario nodes is available as soon
  as the save is read, so the race gate reads the mark from there. For the same reason a new
  race save gets its mark before it first starts: the Space Center re-reads
  `persistent.sfs`, so the mark is added and the save written before the game starts (7.2).

### 6.3 Exchange format

- **A standing proves itself.** KSP's reader takes half a file for a whole one, so a standing
  that is still arriving could be read as a player who has withdrawn flights. The last line of
  a standing therefore carries the byte count and hash of everything before it. A file whose
  line is missing or wrong is "still arriving": it is not applied, not remembered as seen and
  not marked as changed, and the previous standing stays.
- **Completeness protocol.** Payload files are written first, the standing last. An importer
  ignores payload nobody names. A standing is complete when its own bytes are whole and every
  file it names is in the folder under its exact name. One that is not is "not complete yet": the
  previous one stays in effect for that rival, and it is looked at again at the next sync. The
  flight files themselves are copied after the standing is in effect, newest flights first, each
  checked against its proof; a file that stays wrong while nothing about it changes any more is
  treated as a changed file (7.15), and the last good standing is in effect again.
- **Latest complete standing wins.** For each rival the importer walks down from the highest
  number and applies the first standing that is complete. A half-sent newer one never holds back
  an older complete one, not even when the rival shares again before the first has arrived.
  Older standings are never applied after a newer one. A gap in seq numbers means nothing.
- **Limits on what a rival's file may cost.** A file is refused unread when it is listed larger
  than 16 MB (a standing, a tree file, a ghost snapshot) or 32 MB (a trajectory), and refused
  while unpacking as soon as it holds more than it declared, holds more than 20000 rows, or a
  number that is not finite. A damaged or made-up file cannot fill the memory of another player's
  game or put a ship nowhere. A list that costs more than its rows has a limit of its own: 2000 rows of loops, a loop's
  step of 5 seconds or more, 100 new ends of the game and 16 players counted at each (every player copies those into the own next standing), 1000 mods of
  the game, of which Join names 60, and each part set once.
- **Seq allocation.** The highest seq found in the player's own `standings/` directory in the
  shared folder OR in the local own mirror, plus one. A save rolled back by a load never
  re-uses a number, and neither does a game whose shared folder was offline or restored.
  A standing written while the folder was out of reach can find, when it is copied out, a
  file of the same seq that another machine wrote for this player meanwhile. It was never
  published, so no receipt names it: the exporter renumbers it and every later unpublished
  standing to follow the folder's highest seq. A game that finds a higher number of its own player
  in the folder than its own mirror knows writes no standing at first: its save is new or older, or
  another computer plays this seat, and a standing written from here would tell the rivals that the
  flights in the unknown one are gone. It goes on once the own history is copied back from the folder. A
  higher number that comes after that is another computer's, and a fresh standing follows it (7.15).
- **Never over a file, but to heal it.** A copy to the shared folder takes no name that is there. The same bytes
  count as sent. An own file that this game sent and that has other bytes now, or another one under the name of a
  flight's file, is written over when it stayed so for a while (7.15). A standing never is unless this game
  sent the one of that number: an own one that nobody has seen takes a later number instead.
- **Every standing is copied out, in order.** A standing is written to the local own mirror
  first and copied to the shared folder when it is reachable. Standings written while it was
  not are copied later, oldest first, so the chain in the folder has no hole of the writer's
  making. The payload goes the same way: when the exporter writes a standing it copies the
  payload files that standing newly names into the own mirror (the bytes the hashes were
  taken from), and each stays there until it is in the shared folder. The save may rewrite
  a recording in the meantime (an optimizer merge, an in-place Re-Fly); the mirror's copy
  is what keeps the older standing whole.
- **Payload identity.** A recording's payload files are named by recording id AND content
  hash (`<recordingId>.<hash><suffix>`), the naming the save's own sidecar versions already
  use (`SidecarVersions`). A recording id alone does not identify content: an in-place Re-Fly
  continuation and an optimizer merge keep the id and change the bytes. With the hash in the
  name a payload file is immutable by construction, a rewritten recording is simply a new
  file, and nothing is frozen on the owner's side. No payload file is ever the save's own bytes
  (the next two items), so its hash is computed once, when the exporter writes it; the own
  mirror's index remembers which shared file each version of a recording became, by the hash the
  save already keeps for its sidecar, so nothing is made or hashed twice. That
  16-character hash is a name, not a proof (it is the first 64 bits of SHA-1). What the
  chain, the receipts and the payload check of 7.15 compare is a SHA-256, computed once
  when a file is first copied (15.9). It is written in one place: a tree file carries those of its
  flights' files, and the standing the one of each tree file.
- **A trajectory of its own.** The save's trajectory file holds the player's funds, science
  and reputation at every point, and a save counter that rises at every save. Neither is
  public (4.3), and the counter would give one unchanged flight a new hash each time the game
  saves. So the exporter shares a copy: the same flight, in the one layout the race uses, with
  those three values set to zero everywhere, the counter set to zero, and a kerbal's name taken
  out of any event but a planted flag. The save's own file is never changed.
- **A ghost snapshot of its own.** Every ghost payload is a copy made for export. A ghost
  snapshot as the save keeps it is a full vessel node whose parts name their crew, and the
  roster is never shared (4.3); a recording whose ghost looks exactly like its vessel keeps
  no separate ghost snapshot file at all and uses its vessel snapshot, which is never
  shared either. So the exporter writes into the payload a ghost snapshot derived from the
  save's ghost or vessel snapshot. It is built from a list of what is KEPT (the vessel keys,
  the parts, and the modules and resources the ghost drawing and the part rule of 7.12 read),
  never from a list of what is taken out: besides the `crew` values of the parts, a snapshot
  also names every kerbal aboard in Parsek's own crew inventory node, and holds stored science,
  and a list of removals would miss the next such place.
- **A flight that cannot be read stays as it was last shared.** A recording file can be locked
  or damaged for one session. The flight is still the player's, so its tree's last shared row,
  with its milestones, leftovers and flags, goes into the new standing unchanged; other flights
  are shared as usual. Only a real removal takes a flight out: a discard, a load of an older
  save, or a merged Re-Fly. That holds inside such a mission too: a flight the player no longer has
  leaves even while another flight of the mission cannot be read. The new standing names the files
  of the last share, so those must still be whole in the own mirror; while one is not, nothing new is
  written.
- **Export only what is on disk.** The exporter runs after the save's sidecars are flushed,
  copies the files, and hashes the COPY. A standing never names bytes that were still
  changing.
- **What is kept.** A standing is a full snapshot, so the folder would grow without bound if every
  one were kept. A player's exporter keeps in the shared folder: the last 20 standings; every
  standing that is the `since` of a milestone date listed by the latest standing or by the last
  standing stamped before the end date (those answer "when did this date first appear", 7.10 and
  7.11); and the last standing stamped before the end date itself (7.10): of the ones with an
  earlier stamp, the one with the highest number. With stages that is one for each end, and the ones an
  extension names as counted (7.10). In a running stage every standing stamped since its start is kept until the newest standing of each
  player who has not stopped lists its end: until then somebody may still bring an earlier end, and after that nobody can. A
  standing needs no other file for the board. The
  files it names, trees, trajectories and ghost snapshots, are
  kept only for the 3 newest standings and for the last pre-end one, whose payload the own mirror
  also keeps for good so it can be put back: older standings are there for dates and receipts,
  which open no flight. The exporter deletes the rest 3 days of real time after it stopped being
  kept. Importers keep the same set in the rival cache, pruned at import ticks outside a flight, so
  the board, the final score and the no-retakes rule are all computed from the local copy.
- **Versioning.** `raceFormat` versions the exchange files. A race keeps the format it was created
  with, for good: a newer Parsek goes on writing the race's own format, and one layout for the
  shared trajectories, so one player's update never hides their new flights from friends who
  have not updated. A new format serves races created after it. So the two cases that follow are a
  safety net and not something a player should meet. A standing with a newer
  `raceFormat` is not applied: the rival's board rows are still shown if the milestone block
  parses, their ghosts are not, and the Space Race window says "Ana runs a newer Parsek". The
  board rows of such a rival are marked "not checked here", because this build cannot verify
  them (7.8). The recording format is stated per flight, because one save can hold flights of
  two formats. A flight in a newer format than the local build reads hides only its own ghost,
  and the window says "Ana runs a newer Parsek" for it too: the check of a board row reads only
  the flight's row, so its milestones are checked and scored as usual.
- **Id safety.** Every id that becomes part of a path passes the recording id validator
  first (today `RecordingPaths.ValidateRecordingId`; its pure check moves to the floor so
  the rules module can call it, prerefactor P7). The moved check uses a fixed character set,
  today's Windows set, so nothing changes on Windows: today's check asks the operating system
  which characters are invalid, so the same id can pass on Linux and fail on Windows, and a
  shared folder is read by both. An id that comes from a rival's file passes a stricter check
  before it names a file here: letters, digits, `_` and `-` only, and no name Windows keeps for
  itself (`nul`, `con`). A standing with an unsafe id is refused whole.
- **Path length.** Windows paths are limited to roughly 250 characters, and the cache sits
  under `saves/<save>/Parsek/Race/rivals/<playerId>/`. The cache uses short directory names
  (the first 8 characters of a player id, checked for collision), the setup dialog caps the
  race save's name, and the validator of the shared folder location refuses a location whose
  longest expected path would not fit. The longest expected paths, in the shared folder
  under `players/<id>/` (4.1) and in the local cache, are computed from the longest id, hash
  and suffix of each layout, which the exchange code fixes.
- **Local writes** into the shared folder are safe-writes (temporary file, then rename) with
  retry and backoff, because sync clients hold brief locks. `FileIOUtils` has the safe-write
  today, but it has no retry and logs through `ParsekLog`, so the copy step (15.9) keeps a
  small copy routine of its own with the retry. A safe-write leaves temporary names behind
  (`.tmp`, `.bak.<guid>`) that a sync client uploads like any file; the file-name grammar of
  the shared folder ignores them.

### 6.4 The isolation invariant

One rule: **no code outside the race modules and the rival ghost lane may read the rival
store, no rival data is ever written into the save, and no rival object is ever something the
stock game or Parsek's own model counts.**

- Rival recordings live in the rival store, a separate in-memory structure. They are not in
  `RecordingStore.CommittedRecordings` or `CommittedTrees`, not in ERS or ELS, and have no
  ledger rows locally.
- They therefore cannot reach, by construction: the ledger walk and the pools, the click
  reservation, crew reservation and stand-ins, ghost chains and vessel holds, the claimed
  vessel disposal gate, the spawn gate and every spawn path, rewind points and Re-Fly, the
  optimizer, Missions, Logistics (route sources and endpoints), the own Timeline window and
  the Recordings table.
- The consumers of the rival store are exactly: the rival ghost lane (flight, map view and
  the Tracking Station; not the Space Center scene in the first build, 15.6), the rival flag
  presenter, the board, and the Space Race window.

The reviews found four side channels that the rule above does not close by itself. Each is
closed by a design choice, not by a guard added later:

| Side channel | What would leak | Closed by |
|--------------|-----------------|-----------|
| Replayed flags are real, saved vessels | The playback engine itself plants a flag for any trajectory that carries flag events (`GhostPlaybackLogic.ApplyFlagEvents` reaching `GhostVisualBuilder.SpawnFlagVessel`, which adds the flag to the saved flight state). A rival flag would be saved, would count as "a flag already stands here" for the player's own flag replay, and would be a vessel stock can switch to, recover, target and scan for contracts | A rival flight hands the engine NO flag events. Rival flags are drawn by their own presenter as plaque replicas that are not vessels (7.7) |
| Map presence uses real proto vessels | A ghost with an orbit line is a vessel in the stock vessel list, which stock walks for progress, contracts and CommNet | Rival map objects are registered in the same guard set own ghosts use (`IsGhostMapVessel`), which every vessel walk already checks; each entry records its owner, so an own cleanup or rewind never unregisters a rival (15.6); and an in-game test pins that a rival ghost crossing a sphere of influence or landing changes nothing in the local progress or ledger (7.7, 11) |
| Ghost CommNet | An own ghost counts as a CommNet relay, as the vessel it replays. A rival relay would give the local player probe control and science transmission | Rival ghosts are never CommNet nodes: the rival lane is not wired to `GhostCommNetManager` at all |
| Scenery that follows a rival | Buildings whose shape follows a rival's facility levels would change collision geometry under local vessels when a rival's standing arrives | Scenery is the same in every game and never changes: always fully built (7.3). The standing carries no facility levels |

Mechanical gates, so the invariant stays true as the code changes:

- `[forbidden]` edges in `scripts/arch/modules.toml` (listed in 15.4): the ledger, roster,
  recorder, rewind, mission and route modules cannot name anything of the race. In the other
  direction: the rules module names nothing above the floor; the live half (`RaceWorld`)
  cannot name the ledger, the roster, rewind, missions or routes, and may name the
  `Recording` module only for its file codecs and data types, inside its loader; only the
  export module reads the player's own model.
- For the part of that the `[forbidden]` edges cannot express: a cell of the architecture
  suite over the text scan's type-to-module map pins that inside `RaceWorld`, types of the
  `Recording` module appear only in the loader files (a grep cannot know which module a type
  belongs to), and a grep-audit gate pins that no race file names a recorder or a recording
  store (15.4).
- A grep-audit gate in the `GrepAuditTests` family: the rival store's type names appear only
  in an allowlisted set of files.
- A headless test: load a race save with a populated rival cache, run the ledger walk and the
  save writer, and assert the outputs are byte-identical to the same save with an empty
  cache.
- A harness lane, because the headless test cannot see the stock flight state, which is where
  the side channels above would land: fly the same scripted session twice, once with an
  empty rival cache and once with a full one (ghosts, leftovers, flags, an orbiting station),
  and diff the two saved games whole. Two flown sessions never land on exactly the same
  time values (an explicit-UT warp lands near its UT, and flight physics does not repeat),
  so the diff is canonical: only a short pinned list of time values may differ, each with a
  written reason, and everything else must be identical. Byte identity is the headless
  test's (owner answer to Q-13, 2026-11-16).

How the invariant is built into the module structure, the rival data type and the rival
ghost lane is section 15 (15.4 to 15.6).

### 6.5 Timestamps

Real-time stamps use the fixed-width invariant format `yyyy-MM-ddTHH:mm:ssZ` (UTC), compared
after parsing. A standing whose stamp does not parse is refused. A standing is stamped with the
writer's PC clock as it is, read when the newest change in it was first seen (7.5); the one
exception is a clock found to be slow after an end (7.10, "A clock set back"). The share number
(`seq`), never the stamp, says which of a player's standings is newer, so a stamp lower than the one
before it is a good stamp.

Real time is the writer's own clock. It decides only two things: which standing is a player's
last before the end date (7.10), and what the "arrived late" mark says (7.12). The no-retakes
rule does not use real time at all; it uses the receipts (7.11).

**A wrong PC clock costs only the evening it was wrong** (review of 2026-12-22, replacing stamps
that always rose). The race ends on 31 January. On 10 January Ana's PC says 10 February, and she
plays that evening; the next day the clock is right. With rising stamps everything she shared
until the 31st would have been dated after the end, and three weeks of play lost. Now each share
carries the date its own clock showed, and since a share is her complete state, the next one
with a right clock holds that evening too. If she plays nothing more, the game writes one share
with nothing new to say: a new standing is also written when the player's newest one is stamped
more than 5 minutes in the future. There is no message about the clock: it would be a standing
warning, and one PC alone cannot know which clock is right. Two exceptions, both around an end, are in 7.10
("A clock set back").

### 6.6 Game dates

A milestone's date is stored exactly, as the game's universal time in seconds, and two dates
are compared to the exact second of game time (owner, 2026-11-15, replacing the whole game
days of ruling D1): the date is cut to its whole second, and the earlier second holds the
first with full points. There are no same-day ties. Only the very same second is shared,
which is expected almost never (7.8). This is a rule of the race, not a setting. The manifest
still carries it, as `dateUnit = SECOND`, so that every machine reads the rule from the file
and a later format could add another unit; this build writes `SECOND` and refuses to join a
race whose manifest says anything else.

What exact seconds cost, accepted knowingly by the owner:

- *Seat luck.* The sites are spread around Kerbin, so the Mun faces them up to about three
  hours apart. On the first direct Mun and Minmus flights that difference can decide the
  first, and it is nobody's skill.
- *The opening firsts go to the quickest launch.* The easy early milestones (reaching space,
  orbit) go to whoever flies them first in game time.
- *A seen date can be beaten by one second.* A player who sees a rival's date can take the
  first by flying one second earlier. Groups that dislike this switch on the "no retakes"
  house rule (7.11).

`calendar` fixes how long a displayed day is (a Kerbin day of 6 hours, an Earth day of 24, or
the day of the creator's planet pack, whose lengths travel in the file, so that a player without the
pack reads the same days), because the stock setting is per player and the board must read the same for everyone. It is
for display only and never affects scoring. The race takes it from the creator's own
calendar setting when the race is created, and the setup dialog shows it; it has no field of
its own (owner, 2026-11-15). The window shows dates in that calendar. Days are counted from
day 1 at game time 0, with no year, in every calendar ("day 30"), with the time of day to
the second where two dates would otherwise read alike (7.13). The window formats them
itself: Parsek's own time formatter and stock `KSPUtil.PrintDateCompact` follow the player's
own calendar setting.


---

## 7. Behavior

### 7.1 The Multiplayer mode and the race mark

**Start New asks first.** Pressing Start New in the stock main menu opens a new window with two
choices, **Singleplayer** and **Multiplayer**, and a way back (owner, 2026-12-22). No label stands
beside them (owner, 2026-12-29: "the 'Players:' text can be removed"). Singleplayer
opens stock's own window that picks the game type, exactly as it is today. Multiplayer opens the
race setup dialog (7.2). The main menu itself gains no entry. Resume Saved stays stock's and lists
race saves with all others; the Multiplayer screen has a Continue page that lists race saves only
(owner, 2026-12-22; 7.2).

The window looks like stock's own new-game window: the same skin, width and buttons, and it works
with the arrow keys and Enter as that one does. It takes stock's main menu control lock while it
is open and gives it back on every way out. Every new single-player game now passes through it,
so if it cannot be opened, Start New opens stock's window as if Parsek were not there, with a log
line. How it is reached (decompiled, KSP 1.12.5): `MainMenu.newGameBtn` is public and stock sets
its public `onTap` once; Parsek puts its own callback there and keeps stock's for Singleplayer.
No stock method is patched and no button is cloned.
The choice is always there on the `multiplayer` branch, from the phase that builds it on; there
is no developer switch, because no player sees that branch before its one final merge into main
(owner, 2026-11-15; section 14).

A race save is a normal KSP save of mode Sandbox, Science or Career, created by Parsek from the
race manifest. KSP's game-mode list is fixed, so "Multiplayer" is not a fourth KSP mode: it is
the race mark, a scenario node of its own in the save (6.2). The race gate answers two
questions from that mark, as soon as the save has been read, before any scene is built, and
every multiplayer code path runs behind one of them:

- *Does this save carry a race mark?* The space centers, the check for a changed Kerbin and for
  the race's tree and parts at a load, the launch rules, the locked settings and the locked suit
  follow this one.
- *Is the race active?* The mark, and Parsek switched on. Everything else follows this one:
  sharing, receiving, the board, rival ghosts and the race screens.

The two differ because Parsek can be off inside a race save: after a load fault, when its
safety backup failed, and during a KRASH practice flight (design-teleport-test-mode.md 14), whose
world KRASH throws away when it ends. **For the player: while Parsek is off, your space
center, the launch rules and the locked settings stay exactly as they are; only the race itself
pauses.** Nothing is shared or received, no rival is drawn and there is no Space Race window
until Parsek is back. Were there one question only, switching Parsek off would put stock Kerbin
back under the player's space center, pad and parked vessels.

- A race save is created only by the setup dialog. There is no way to turn an existing save
  into a race save: every player starts at day 1, which is what makes game dates comparable.
- A race save appears in the stock Resume Saved list like any save (its name carries the race
  name). Loading it there is the same as Continue in the setup dialog: both run stock's own load
  code, and the checks before a race save loads (7.2, 7.3) sit in that one path.
- The sites, the terrain patches and the scenery (7.3) exist only while a race save is loaded.
  One handler reconciles them at every scene load request against the mark of the game being
  loaded (which game that is on each way in is known and proven in game, 7.3): applied
  when a race save starts, before its first scene is built, and removed
  before the first scene of a single-player save by whatever route it is reached (the main
  menu, a load from inside a game, a harness load), so a single-player save always finds the
  stock Kerbin.
- Two race saves can live on one install. Each has its own mark and its own local race
  directory; going from one straight to the other, by any route, re-applies the sites for the
  new home site.
- Single-player saves never read a shared folder and never show a multiplayer surface.

### 7.2 The race setup dialog

One dialog, opened by the Multiplayer choice of Start New, with three actions: Create, Join and
Continue. Its pages are stock popup windows in stock's skin, as wide as stock's own new-game
window, like the window that opens it: multiplayer screens look like stock KSP
(owner, 2026-12-22). Create has three pages (the game, its gameplay mods, the rules) and Join two, so
that a page still fits the screen at the largest UI scale. A stock popup shows no Parsek hover text, so whatever a player
must know stands on the page.

The first page of Create and that of Join begin with how to connect (owner, 2026-12-26: "we need to explain it clearly in
the first lines of the feature description etc."; built): every player needs the same folder, synced by a program
such as Dropbox, OneDrive, Google Drive or Syncthing. Create says no more than that, since the menus show the rest (owner, 2026-12-29);
Join adds that the creator shares it in that program, and that its path on this PC goes here. One line below says how a first is won, for every milestone (owner, 2026-12-29): the earliest game date is the first. The user guide's chapter "Play
Multiplayer", the README and the release notes begin the same way. Parsek cannot tell a folder no program shares from one that is
shared, so it says this and refuses nothing.

**Create a race.** The creator sets (owner, 2026-11-15):

- the race's name, which shows in the Join dialog, in the Space Race window and in each
  player's save name;
- game mode: Sandbox, Science or Career, once, for every player;
- difficulty, through the stock difficulty options panel (the same one Start New uses; the page
  steps aside while the panel is up and comes back after it, as stock's own window does); the
  resulting settings go into the manifest and every player's save is created from them. Spike
  S6 (2026-12-22) proved it. Should the panel fail to open all the same, the creator picks one of the
  four stock presets (Easy, Normal, Moderate, Hard; owner, 2026-11-15, Q-17 in 13.A); the
  manifest stores the full settings either way;
- the shared folder's location, in the same dialog as the name and the look: a path field
  (typed or pasted; there is no folder picker) and a Validate button (exists, writable,
  empty of any race, short enough for the longest paths in the folder and in the local
  copy, 6.3); no browse button and no folder picker (owner, 2026-11-15). A pasted path corrects itself (owner,
  2026-12-26; built): blanks and line breaks around it, one pair of straight or curly quotes, as Windows' "Copy as
  path" adds them, the `file:///` and `%20` of a link and a separator at the end go when a button is pressed; a link to a folder of the
  network, such as `file://nas/race`, becomes `\\nas\race`. The
  field then shows the path that is checked and kept. Create, Join and Settings do the same; Continue opens
  the path one of them kept. No name is corrected. Under the field, here
  and in Join, always stands the sentence "Set this folder to always stay on this PC.", because
  a file a sync program keeps online only has to be downloaded when the game opens it (15.9);
- whether the shared launch sites are in use (7.3): off unless the creator turns it on. The one switch is stock's "Allow other
  Launchsites" in the difficulty panel (owner, 2026-12-29; until then a switch of ours stood on the last page too). It is off as the panel
  opens for the first time, and it holds what the panel showed as it closed. A click on one of stock's presets sets it as well: on in Sandbox and
  Science, off in Career. Where the panel cannot be opened, or without Making History, it stays off;
- on a page of its own, first a text on the parts that count (below; there since 2026-12-29, owner), then the gameplay mods of the game, which are all the ones installed here ("Gameplay mods" below): a plain
  list with the title, version and number of parts of each, and nothing to tick (owner, 2026-12-29). The page says that their
  parts count, that a mod has to leave GameData before the create to play without it, and that helpers like Kerbal Engineer
  and visual mods are never listed because anyone may use them;
- on the same page, what happens to players who differ (owner, 2026-12-24), one of two: "Only players with exactly
  these mods can play", first and chosen at first (owner, 2026-12-29), or "Others can play too, but do not score". It covers the tech
  tree, the counted parts and the physics settings as well ("Play without scoring" below); the planets have to be the
  same in every game. The creator always has the mods of the game;
- which parts count is no choice: every part does (owner, 2026-12-30), for whoever has the gameplay mods of the game. The page says:
  "All of them: KSP's own, and those of its expansions and of your mods. Players who lack an expansion can still join, with
  fewer parts." With the shared launch sites on, the last sentence says instead that only players who have Making History can
  join. A part does not count in two cases ("Parts that do not count" below): it has other values than in the game, or no
  table knows it and it comes from no mod that everybody is free to have. A game made before 2026-12-30 keeps the sets
  its creator ticked, Making History, Breaking Ground and ReStock+ beside the base game's and the game's mods' parts;
- an optional end date: a real-world date and time; without one the race never ends (7.10). It
  is typed in the creator's local time, stored in UTC, and shown to each player in their own
  local time. Check repeats an end that was typed, as it was read, and says nothing of the end when the field is
  empty or says "never" (owner, 2026-12-29). Four buttons under the field fill in the usual ends: `Never`, `1 week`, `1 month`
  and `3 months`, each at the first 20:00 that is at least that long ahead (owner, 2026-12-30, decision card "Add quick buttons");
- the house rule "no retakes" (7.11), off unless the creator turns it on;
- their own display name, of at most 8 characters (owner, 2026-12-23), and their look, picked in two rows (owner, 2026-12-29:
  "separate the color selector from the suit selector, we should be able to pick separately"): "Your color", four color bars with their
  names, and "Your suit", four pictures of the suits with theirs; the player clicks one of each. The
  pictures are photographs of a kerbal in the very suit the race puts on him, taken in the main menu
  the way stock's suit window takes its own (owner, 2026-12-23: the crew list's icons were "a bit
  squashed and unclear"). Without the vintage or the future suit's expansion the picture shows the
  suit worn in its place;
- the race's calendar: the creator's own (Kerbin or Earth days, or a planet pack's),
  shown in the dialog and written into the manifest, with no field of its own; it only sets
  how dates are displayed (6.6).

There is no player count to set: a race always has four seats. Everything above except the creator's
own name, color and suit is fixed for good once the race is created: the mode, the difficulty the saves
start from, the end date, "no retakes", the shared launch sites, the gameplay mods, which parts count
and whether others may play without scoring never change, and nothing can change them later. After creating, the creator
is a player like the others. The one setting that can change later is each player's own difficulty,
in their own game, which is disclosed (7.12), apart from the progression settings, which are locked
(7.12, owner, 2026-11-15).

The dialog cannot create a test game: it has no such choice and never writes the manifest's
`testGame` key, so every race made here is a normal game for good. Only the test tools make a
test game: the automation command seam's create step, or the harness's fixture writer staging
a race save before the game starts (7.12, owner, 2026-11-15).

Then Parsek creates the save, adds the race mark to it and writes it to disk before the game
starts (the Space Center scene reads the save file back from disk, so a mark added after the
start would be missing), writes the creator's `player.cfg`, a game's own `content.cfg` and, last of all,
`race.cfg`, and
starts the game at the creator's home site (slot 0, the stock KSC). The race file comes last so that
a crash in between never leaves a race in the shared folder that nobody can play. **Creating and
joining are all or nothing** (2026-12-22): when any step fails, the shared folder's writes included,
Parsek removes the new save and the files it has just written, touches nothing that was there before,
and the dialog says why. Only a crash of the game in the middle can leave something behind: an
ordinary save with no race.

**Join a race.** The player enters the shared folder's location the same way. The dialog
then shows the race name,
mode, end date and house rules, and who has joined with which look. The player enters a
display name (a name already used in the race is refused, so messages and the board never
show two players alike), picks their color and their suit from the same two rows as on Create (a taken color is greyed and says
who has it, a suit is never taken; owner, 2026-12-22 and 2026-12-29). The page does not say which space center they will get (owner, 2026-12-29). Joining creates the player's id; it is stored in the new save. Join
creates their save from the manifest with the race mark written
in before the start (as for Create), then writes their `player.cfg`, and starts the game at their
home site, all or nothing as for Create. A joiner whose gameplay mods are not the game's reads first on the
page that they will not score, and which mods are the reason, or that they cannot join
("Gameplay mods" below); one who has them all reads that too. One who finds
other differences between their mods and the creator's list sees them named, as information. The
summary also names the game's mods, those that are here in another version, that all parts score and whether play without scoring is allowed, shows
the race name, followed by the words "Test game" when the race is one (7.12). In a game made before 2026-12-30 it names the ticked part sets, and a set this
install lacks is named as
information ("Breaking Ground counts in this game; you do not have it: you can still join,
with fewer parts"), and so is a set it has that does not count ("Breaking Ground does not count in this game and you have it: a
ship with one of its parts on board earns no points"); a rival's craft built with it shows with those parts missing (7.7).

**Gameplay mods** (owner, 2026-12-24). The gameplay mods of a game are the ones its creator has installed as it is made, all of them
(owner, 2026-12-29: "yes, that's more reliable"; before that day the creator ticked them). A player has the same
ones when every mod of the game is installed and no other gameplay mod is; in a game without gameplay mods, when no
gameplay mod is.

- Who has the same ones scores. It is asked anew at every create, join, start over and load, for each player
  alone: who installs what was missing, or removes what was too much, scores from the next flight on.
- Who has not is asked or refused, as the creator chose ("Play without scoring" below). Both name the mods, the missing
  ones first: "This game has gameplay mods that you do not have: Near Future Solar." and "You have
  gameplay mods that are not in this game: HyperEdit." A save is untouched. F9 and the pause menu's
  Load come from inside the running game and are not asked: mods do not change without a restart.
- Another version of a mod of the game is allowed and named on the Join page. What it changes shows as
  different values, judged as below.
- **What a mod is:** a folder of `GameData`; for the vendor folders that hold several mods, the folder
  below; a dll that lies in `GameData` itself, by its file name. Upper and lower case do not matter.
- **Which ones are gameplay mods.** Parsek has a list of known folders: visual mods, libraries and helpers
  that change no flight, Kerbal Engineer among them, are never on the page and never matter; autopilots, Trajectories,
  aerodynamics, life support, crew and money mods, strategies, tech trees, teleport tools and the like always are. A folder on neither list is a gameplay mod when the
  game's loaded configs hold a part, resource, tech tree, experiment, part upgrade or planet from
  it, or one of its files patches a tree, a resource, an experiment or an upgrade. Anything else is
  unknown to Parsek: it is named (7.12) and never held against a player, a mod that is only a dll among them.
- **What scores** ("Yes, parts and tech tree"): the parts of the game's mods like stock's, under the tree,
  upgrades, experiments, science multipliers and resources of the creator's game. The race then has a
  content table of its own (below). KSP's physics settings and Kerbin stay the shipped
  table's, because the four space centers need stock's Kerbin (7.3). Every other planet is as the creator has it, whether
  a mod adds, moves, changes or removes it, and the added ones give points (7.9).
- **Why all of them:** the game's table comes from what the creator has loaded, so what a mod left out adds or changes would be in
  it, and nobody with exactly the other mods would score. A game made before 2026-12-29 with no mod ticked while some were installed has the
  shipped table; it is judged as every other: its creator does not score, or cannot load it, while they are installed.
- **Making History, Breaking Ground and ReStock+** are not on the page: their parts count, and a player may lack them.
- **An expansion the creator does not have.** A mod of the game can change its parts as well, and the creator's KSP cannot tell
  how. The game's table names such a part without values, and it counts for a rival who has it, as it is there: the owner's
  rule is that who has the game's mods scores with every part (2026-12-30). An edit of such a part is therefore not caught (7.15).
  A mod's own part that loads only with that expansion is in no table, so it stays without points in that game.
- **Known limits.** ReStock moves nodes and modules of a few stock parts, so where a mod of the game patches
  one of those, players with and without ReStock have other values and one of them does not score with
  that part. A library a mod of the game needs is not asked for by name. Nothing checks the creator's own
  values, only that every player's match them. While the automation switch is set (7.12) MechJeb, which the
  harness installs beside its tools, is not held against an install; no player's game starts that way.

**The race content table** (owner, 2026-11-15). Parsek ships one versioned reference table,
the way it ships the ladder (7.9): "we should have a reference list based on stock and dlcs and
restock and restock+ that locks part names and their stock values, same as for the tech tree
nodes, so there's no cheating". It holds:

- the stock tech tree: each node's id, science cost, the nodes it needs first, whether any
  or all of them are needed, whether it hides while empty, and the node of each part and of
  each stock part upgrade;
- every part of the base game, Making History, Breaking Ground and ReStock+: its runtime name
  (dots, not underscores), its set, and for each version of it a player may have (stock's,
  ReStock's, ReStock+'s) its node, its entry cost and a fingerprint of its gameplay values (below). The base set also holds the stock asteroid and comet parts. Stock's
  kerbal EVA parts in every suit and the flag count in every race without a row: KSP has no part config of them to list;
- every stock resource's density, unit cost, specific heat, and how it flows and is pumped, because
  they are part of every tank and engine without standing in one;
- the science value of every experiment (base value, cap, data scale) and each body's
  science multipliers, because they set how fast science buys the tree (13.B);
- KSP's own physics settings that decide how a craft flies (43 numbers and 23 curves: drag, lift, heat,
  what breaks, the crew's mass) and nine numbers of every planet and moon (size, gravity, rotation, air,
  orbit), because they change every flight and stand in no part. Two values count as the same within
  0.1 percent. The list, and what is left out, is in plan R1-19.

A dev tool generates the table on the owner's PC from three clean 1.12.5 installs with both
expansions and no mod that changes the tech tree (so the stock tree loads): without ReStock, with
ReStock, and with ReStock and ReStock+. It reads the part configs as ModuleManager left them and the
tree at the main menu. The manifest names the table
(`contentTableId`), so a table is frozen once a game uses it: a newer build adds a new id and keeps
every older one, and a Parsek update never changes what counts in a game that exists. A build that
does not know a game's table refuses the join, like an unknown ladder (`content-table-unknown`).

**The table of a game with gameplay mods** (owner, 2026-12-24). The creator's game makes it from the
shipped table and from what it has loaded: the creator's tree, upgrades, experiments, science multipliers and
resources, with what only the shipped table has of the last four kept for a player whose expansions the
creator lacks; every part of a mod of the game, in a set that always counts; and a counted stock part with
its shipped versions, unless the creator's values are none of them, since a mod changed the part: then the creator's is the only
one. It travels as `content.cfg` (6.1), and the race file and each save's mark name it by an id that holds
the hash of its contents, so nobody can change it. A joiner whose folder has the race file and not yet this one
is told that it has not arrived (`content-table-missing`). A save whose copy is gone or changed takes it from the shared
folder again before it loads, and is refused when that has none either.

**Gameplay values.** The fingerprint covers a fixed list of the values that change how a
part flies: mass, cost, crew capacity, resource capacities, heat limits and how heat is held and given off, crash
tolerance and joint strength, whether fuel flows through, the fields drag and lift are computed from; of its
modules engine thrust, flow and Isp curves, propellants with their
ratios and how they are drawn (in each engine mode), gimbal range and speed, reaction wheel torque, the
lift and drag of wings, control surfaces and parachutes, heat shield values, decoupler force, antenna
power and how antennas combine, generator, converter, drill and solar panel rates, the electricity a part
uses, air intakes, radiators, robot and wheel motors, crew needs of a command module, how much science an
experiment sends home; the same values in a
module's upgrades, because an unlocked upgrade sets them in play; and the list of its modules by
type. What stays unread is listed with its reason in plan R1-19. Cosmetic fields (model, textures, effects,
sounds, a variant that only changes looks) and modules that only draw are never part of it, so a
visual mod such as Waterfall does not change it. Attach points are not on the list either.

ReStock does more than visuals (spike S6, 2026-12-22): cost, mass and thrust stay, but it moves the
attach points of four stock parts by 4 to 16 cm, lets 11 engines be mounted on the side of a part, and
gives a few parts a node or a module. ReStock+ also changes the cost and fuel of one stock tank, halves
the gimbal range of one stock engine and adds a decoupler to the escape tower. **Both versions count**
(owner, 2026-12-22, Q-27): anyone joins, with or without ReStock; the table keeps every known
version of a part, tagged with the install it comes from, each scores like stock's own, and the
differences in attachment are accepted.

A part is a known version when all its listed values are that version's; a mix of two versions is
changed values. A module the version has and the part lacks is a change too, since the part no longer
does what it does for everyone else. So is one more module of a kind the part already has: a second
gimbal turns the engine further (the one ReStock gives an engine is in ReStock's version). A module of
a kind the part does not have at all is not a change (an autopilot module, a plume module): it is
named, and the mod list shows the mod (7.12, 7.15). A variant that changes gameplay values
(a ReStock+ tank switch) has a fingerprint of its own, and a flight is judged by the variant it flew. A
rescaled part reads as changed values. A resource with other values than the table's (a lighter
fuel), or one that is missing, makes every part that holds or uses it "changed", because each such tank
and engine is another one; a resource a mod adds is no difference.

**One tree for everyone** (owner, 2026-11-15). In Science and Career every player scores under
one tech tree. In the first build it is always the stock tree of the content table: "for the
first implementation lets go with the stock tree, but later we can add support for other
trees". A game with gameplay mods has the creator's tree, taken when it is made (owner, 2026-12-24).
Sandbox has no tree, so none is compared there; everything else is (13.B). At Create, at every
join and at every load of a race save, before its first scene (the same check point as a
modified Kerbin, 7.3), Parsek compares the game's loaded tree, the gameplay values of its
counted parts (all of the table's; in a game made before 2026-12-30 the base set and the ticked sets), the resources, the physics settings and the planets
with the table, and its gameplay mods with the game's (above). The physics settings and the planets are read as they are at that moment, because
stock's debug menu can move them while the game runs. Not a difference: an extra
node that holds no counted part and no upgrade of one and that no node of the table needs (a
mod's extra branch), and a counted part this install lacks (13.B).

**Every player has the same planets** (owner, 2026-12-29). A planet or moon with other values than the game's, one that
is missing and one that the game does not have refuse the create, the join and the load of the save in both states of
the choice below. The message names them: "This KSP is not the one this game was made for: Mun's gravity (0.1, stock
0.166). All players need the same planets." The save is untouched. In a strict game whose mods differ too, the message is the one about
the mods, because taking a planet mod out is what helps. Planets that could not be read are not known to be others: they
only keep flights from scoring, and nobody is kept out of a save because of them.

**What makes two planets the same** (R7-17). Beside its size, gravity, air, rotation and orbit, a planet has a place: what it goes around, the
direction of its orbit, where on it the planet is at the start of the game and how far it is turned then. Two of one size on one
orbit are others when one is a quarter of the way ahead. And it has a ground: Parsek reads from the planet mod's
configs what moves the ground up or down and keeps a hash of it. Colors, clouds, trees and rocks are not in it, so a
visual mod for the same planets keeps nobody out. A table from a game with mods has a `place` line for each planet; the shipped table has none
and means KSP's own 17 places. **Known limits:** what is hidden in a height map picture is not read, only its name; a mod
that changes the ground by code of its own, not by Kopernicus' configs, is not seen. A visual mod that takes a planet's whole `LandControl`
away counts as another ground, since that can lift it. A planet whose pack gives it another name after the start (Kopernicus' `cbNameLater`)
has rows, but gives no points: KSP records its milestones under the first name (todo MP-PLANET-MODS). Outer Planets Mod does not do it.

**Play without scoring.** What a difference does, one of the gameplay mods included, is the creator's choice on
the page of the mods: "Only players with exactly these mods can play" (Off, chosen at first; owner,
2026-12-29) or "Others can play too, but do not score" (On). It is the setting "Allow play without scoring" (owner, 2026-11-15: "we
should have an option 'allow play without scoring'"; put this way on 2026-12-24):

- **Off:** no race is created from the game, the game does not join, and the race save does not
  load. When the gameplay mods differ, the message names them and what to do: "This game needs mods you do not
  have: Near Future Solar. Install them and restart KSP." or "This KSP has gameplay mods that are not in
  this game: HyperEdit. Remove them from GameData and restart KSP." Else one message names what differs, the first three differences and a count ("Stayputnik unlocks
  in Basic Science here, in Start in the race's tree; 4 more differences"); the save is untouched,
  and the player fixes their mods and plays on. A check that found no difference but could not read
  everything refuses a create or a join only: a save the player has loads after the warning below, which
  then says that the game could not be compared.
- **On** (chosen at first from 2026-11-15 to 2026-12-29; a race file that does not say means On): nothing but other planets is blocked ("without scoring, i think everyone
  can use whatever they want, right?"). Before the create, the join or the load one warning says
  what differs, and that from now on this game's flights do not score while it differs and a tech
  node bought meanwhile stops the save scoring for good; Continue or Cancel, and Cancel leaves the
  save untouched. When the gameplay mods differ, the warning says so first: none of this player's flights score
  until this KSP has exactly the gameplay mods of the game, and every flight recorded meanwhile carries a mark
  (7.12); it marks no save. While the tree differs, every flight the game records carries a mark like a tool's
  (7.12), so none scores; so it is while the physics settings differ, but research bought
  then is stock research and marks no save. A flight carrying a counted part with changed values scores 0, like a
  flight with an uncounted part (7.12). A tech node bought while the tree differs marks the save
  from that game date on, for good, even if the mod is removed later, because the research stays
  bought (the dated save mark of 7.12; dates before it keep their scores). The Space Race window
  shows the player as "not scoring", with the reason in the hover (7.13).

**Parts that do not count** (owner, 2026-12-30: all the others do). A counted part whose values are not the table's. And a part
no table has, unless its mod is one everybody is free to have (a library, a visual mod or a helper, Kerbal Engineer among them): nothing says what
it should be. That is a copy a loose patch made of a stock part, with any values it likes, or a part of another version of one of the
game's mods. Such a part can be installed and refuses nobody; its flights score 0 by what flew (7.12), as those with a part
outside the ticked sets do in a game made before. The choice governs only the gameplay mods, the tree, the changed values
of counted parts and the physics settings. In the first build no launch, research or
other stock button is blocked in either state: Off refuses only the create, the join and the load.
In a game with gameplay mods the warning's texts say "this game" where they say "stock" in others.

**Joining later** (owner ruling 2026-11-14). A race always has four seats and there is no
player count to set. Join works at any time while a seat is free: an hour after the race was
created or two months in. Sharing the folder is the invitation. Nothing changes in anyone
else's save when somebody joins: their site's buildings were already standing in every game,
so the newcomer only adds a column to the board, ghosts to the sky and one on-screen message
at the next sync ("Dan joined the game"; none after the end date, Q-16). What a late joiner gets:

- A fresh save at day 1, like everyone. Game dates stay comparable because every save starts
  at day 1; the newcomer is behind only in real time.
- Everything the others shared so far: their flights replay as ghosts as the newcomer's clock
  passes each one, what they left behind appears at its game date, and the board already
  shows every date to beat.
- The same chance at every first: a first belongs to the earliest game date, so the newcomer
  takes one by reaching it earlier in game time than its holder did. Under the "no retakes"
  house rule a late joiner has seen everything already shared, so they can only take firsts
  nobody has reached yet, and later places in the rest; the Join dialog says so before they commit. (To make that true of
  the files, a game that has just joined writes its first standing only after its first
  import has completed, 7.5.)
- A first sync that may be large. It runs on in small steps, frame after frame, until it is
  done, with "still arriving" in the status text, and the game is playable meanwhile.

A join after the end date is allowed: the final score is unchanged (a player with no
standing from before the end date is not on it) and the newcomer plays "after the end"
(7.10).

**Continue** (owner, 2026-12-22). A page that lists the race saves on this PC, last played first:
the race's name, followed by the words "Test game" when the race is one (7.12), the player's own
name and look, the mode, when it was last played and when it last shared. Choosing one loads it the
way Resume Saved does, through stock's own load code, so nothing differs between the two ways in.
What decides is the race mark in the save, not the folder beside it:

- The shared folder is missing or offline: the save loads, and its row says that sharing pauses
  until the folder is back.
- The save's local race folder is gone: the save loads, named after the save, and its row says the
  game will ask for the shared folder after loading; the history comes back from there (below).
- The mark was written by a newer Parsek, or cannot be read: the row is greyed with the reason.
  Resume Saved refuses such a save with the same reason, because its home site is unknown and a
  race save is never loaded on stock Kerbin (7.3).
- Kerbin or the tech tree has changed: the row looks as usual, and the check before the first
  scene answers, as it does from Resume Saved (7.3, below).

Single-player saves and backup copies are not on the page, and nothing can be deleted from it.

Refusals, each with its exact reason: the folder is missing or not writable; the folder has no
race (Join) or already has one (Create); the race is full; the race's `raceFormat` is newer
than the build; the display name is taken; the race uses the shared launch sites and this
install lacks the expansion they need (7.3); Kerbin is modified (edge case 24); the tech
tree, a counted part's values, the physics settings or a planet differ from the race content
table, or the gameplay mods are not the game's, and the creator chose that only players with exactly its mods can
play (above; edge cases 32 and 36); the game's own content table has not arrived; the build does not know the race's ladder
or content table.

**Who may join.** Anyone who can write to the shared folder can take a free seat. Sharing the
folder is the invitation, and the folder's own sharing settings are the guest list. Parsek
adds no approval step and no join password on top (owner, 2026-11-15).

**Who may leave.** Nobody can remove a player, the creator included. A player who stops
playing keeps their seat and their points: their space center, flights, flags and board
dates stay in the race (owner, 2026-11-15; 8, cases 6 and 7a).

**Moving machines, and a lost save.** A player is their save, so:

- *A new PC, or a reinstall:* copy the save's folder, with the `Parsek` folder inside it, to
  the new install and open it with Continue. It is the same player with the same flights. If
  the folder's location differs on the new machine, Settings asks for it. If the local race
  directory was not copied, it is rebuilt from the shared folder at the first sync, the
  player's own shared history included, before anything new goes out: otherwise every date would
  look as if it had been reached today, and "no retakes" would take the player's firsts away.
- *An older backup of the save was restored:* the game plays on. Once the player flies on in it,
  the next export is a snapshot of that state, so flights made after the backup leave the race, as
  after any load of an older save (7.5). Numbering continues from what is in the folder.
- *The save is lost for good:* the first version offers nothing for it (owner ruling 2026-12-29: anyone could wipe
  a rival's flights with it). The player joins under another name while a seat is free. The shared folder holds only flights, milestones and
  flags, not the save, so the user guide says to keep a copy. The setup core can still start over in a seat (a fresh save with that
  player's id, site and look, whose first export lists no flights, so everything he had flown leaves the race); only the test lanes ask for it.
- *The same save copied and played on two machines at once:* two games write as one player.
  Every game notices (edge case 3) and says so; nothing is merged.

In a race save the existing Settings window gains a Multiplayer section: the shared folder
location, the player's display name, color and suit (all cosmetic; name and color changeable to any free one, the suit to any; the
change reaches the others with the player's next standing, 6.1),
and status text: how far the sharing is, in one line. There is no button to sync by hand in normal play, for the folder is looked at
every minute anyway (owner, 2026-12-29); Sync now appears only when sharing has stopped and waits for the player. "Synced 3 minutes ago" is said only when nothing
waits; otherwise the line says what is under way ("Receiving: 120 of 900 files are here.") or what it
waits for and what the player can do about it. Nothing waits when the player's own flights are out and every
rival's newest share was looked at and is all here; a mission whose files are missing or damaged can never go
out, and the line says that instead. A folder that is named during a scene is shared in from the next one, and
until then the line says so. Sync now ends the two pauses that wait for
the player, and is there only then: two computers wrote the same player's files (7.15), and the save is a copy (8 case 3a). It looks at the folder at once instead of within
the minute, and once more for a press that comes while a look is under way. It is grey during a rewatch, like the other buttons there, and during a flight it leaves the folder alone
(7.5). The rivals' last shared times are in the Space Race window.

**Changing the location in Settings** (owner ruling 2026-11-14). The location can be edited at
any time; the new one is validated before it is accepted:

- It holds this race (same race id): accepted. This is the normal case, a folder that was
  moved, renamed or mounted under another drive letter.
- It holds this player's own subfolder and no race file: accepted, and Parsek puts the race file
  back from its local copy.
- It is empty: accepted after a confirmation, as "move the race here". Parsek writes the
  race file and the player's own subfolder there from its local copies. The other players
  point their games at the new folder the same way, and each brings their own files. The
  confirmation says that a player who moves alone has only stopped sharing: the others keep
  racing in the old folder and see that player's last shared time grow old.
- It holds a different race, or is not writable: refused with the reason.

Changing the location never touches the save or the local copy of the rivals. While the
location is wrong or unreachable the game plays on with the rivals it has, and the status
text says sharing is paused and why.

**The one direct touch of the shared folder.** Validate, Create, Join and the location change
in Settings act on the shared folder from a button press. They are the one place where the
game reads and writes the shared folder directly rather than through the local race
directory (15.9): each goes through the race transport port on the main thread, the same port
the sync uses.

### 7.3 The four sites

**The site table.** Four fixed sites on Kerbin, identical in every race save, shipped with the
mod and named by `siteTableId`:

- Site 0: the stock KSC (footprint centre latitude -0.074, longitude -74.64; ground at 66 m).
- Site 1: the opposite side of Kerbin (ideal longitude 105.36 E).
- Site 2 and site 3: a quarter turn either way (ideal longitudes 15.36 E and 164.64 W).

The player reads them as KSC A (site 0) to KSC D (site 3) (owner, 2027-01-02: "use "KSC A", "KSC B", etc.
instead of "space center n""; `RaceSetupText.NameOfSlot`).

Site 0's centre above is the midpoint of the pad and the runway, the point the survey tool
uses. A move places the KSC by its own origin point, which spike S4a measured, so the other
sites' offsets in the table are taken from that measured origin.

The ideal longitudes are where the sites would be if spacing were exact. The terrain survey
of 2026-11-14 (`docs/dev/research/kerbin-equator-survey-2026-11-14/`, task S1) and the fine
scan of 2026-12-23 (spike S1b, 42 m between samples) measured what is there. The last column is how
far the ground jumps at the edge of the levelled patch, at the 95th percentile; the stock KSC's own is
251 m:

| Site | Ideal point | Its place | Its natural height | Step at the edge |
|------|-------------|-----------|--------------------|------------------|
| 1 | 105.36 E: dry, rough upland | 106.7 E, 1.3 degrees away | 135 m | 305 m |
| 2 | 15.36 E: open sea | 18.8 E, 3.4 degrees away (a plateau) | 520 m | 520 m (the plateau ends at the sea) |
| 3 | 164.64 W: dry, rough highlands | 166.56 W, 1.9 degrees away | 716 m | 157 m |

Site 3 stood at 162.3 W until the scan, beside a mountain side: a step of 785 m.

So every site can stand within 3.4 degrees of its ideal point, which keeps the sites opposite
for every practical purpose (3.4 degrees is 36 km on the ground and about three and a half
minutes of Kerbin's rotation). What the survey also shows is that none of that ground is at the
KSC's height: ground as low as the KSC's lies 12 degrees from site 2's point and 32 degrees from
site 3's. The stock KSC itself stands on a flattened patch in rough terrain (415 m of height
range within 3 km), so a site does not need naturally flat land, only dry ground under its
patch.

**Each site keeps its natural height** (owner ruling 2026-11-14). The sites stand at the
nearest usable ground to their ideal points and are flattened at the local ground level,
not cut down to the KSC's 66 m and not moved away to low ground. Being as opposite as
possible, and looking like part of the landscape, is worth more than identical heights. The
cost is known and small: a higher site starts in slightly thinner air and a little closer
to space, an edge of roughly one percent or less of the fuel to orbit, in a race that is
scored on game dates. The Space Race window shows each site's height so nobody is surprised.

Requirements a final site must meet: dry land under the whole
footprint; the same latitude as the KSC, so every player launches into the same inclination
with the same rotation speed; room for the full footprint at the KSC's orientation (pad to
the east); and the same terrain patch data in every game. The survey alone cannot give the
exact spots: its fine grid does not cover them all, its fine step is about 262 m, and none of
its rows lies on the KSC's latitude (-0.074). Spike S1b's scan read that row at about 40 m around
each spot and picked the places above: the whole footprint is dry at each. The space center has stood
at all three spots at the KSC's latitude (spike S4b, 2026-12-22; site 3 then still at 162.3 W).

**Slot assignment.** A human player takes the first free slot in the order 0, 1, 2, 3: two
players are opposite each
other, the third and fourth take the quarter turns. A late joiner never moves anyone, which
matters because flights already recorded launched from a fixed place. Three players therefore
sit at 0, 180 and 90 degrees rather than 120 apart; stability is worth more than symmetry.
The rule is "first free slot in that order", not "slot equals join order", because a seat can
already be taken out of order: a recorded opponent (15.10) is tied to the site its flights
were launched from and brings its slot with it.

Two players who join at the same moment, before the folder synced, can claim the same slot or
the same color. A site is never changed once its player has launched: the home site is part of the
race mark, vessels stand on it, and a load must find it where the save left it. So:

- *The same site* (owner, 2026-12-22): the later joiner (by
  `joinedRealTime`, ties by player id, so every game picks the same one) moves to the first free
  site, as long as they have not launched anything, and one message says so. The new site goes
  out in their next standing, and their buildings stand there from the next scene on. The move is
  kept in `local.cfg`, which no load rolls back, so a save from before it opens at the new site
  too. Launched means a flight, kept or waiting, or a craft in the world; of another player it is
  a flight in their newest standing, because everybody shares an empty one right after joining.
  Has the later joiner launched already, both keep the site and each is told once: it only means
  that their ghosts overlap on the pad.
- *The same color:* the later joiner's color is changed to the first free one, with one
  on-screen message; the suit stays, and so does a color or suit he picked in Settings in the same visit. A color is cosmetic and lives outside the save file (6.1), so this is
  safe at any time; it shows from the next load.

A fifth player folder (five simultaneous joins) is ignored by every game. The creator, the player of
site 0, is always seated, and site 0 is never given to anybody else. Then players who have shared
keep their seats; the join time orders only the ones who have not. Having launched decides nothing
here: it only stops the move of a site, above. So a file that arrives late with
an early join time, or from a PC with a slow clock, never pushes out somebody who has been racing.
The player left out is told once, and has shared nothing by then (7.5).

**The home site is a working space center.** In each player's game the working KSC stands at
their home site: the Space Center scene, the VAB and SPH, the launch pad and runway, recovery
distance and every stock facility behave as they do at the stock location. This is done by
moving the stock space center object onto a flattening terrain patch at the home site, the
technique the KSCSwitcher mod has used for years (section 12); the stock patch at site 0
itself never moves (below). Only one working space center per game is
needed, because each player runs their own game.

The Space Center view follows (owner ruling 2026-11-14): entering the Space Center scene
shows the player's own site, with the camera starting over their own buildings, and those are
the buildings that are clicked, upgraded and repaired. Nothing in the game still points at
the stock location: the camera, the "return to Space Center" button, recovery distance, the
tracking station's home marker and the map's KSC marker all mean the home site. A player
never sees the Space Center scene of a rival's site; a rival's buildings are only visible
from outside, in flight or from the map.

**The other three sites are scenery.** At each other site stands an exact visual copy of the
KSC buildings: solid (owner ruling 2026-11-14), not clickable, not destructible, not
upgradable, and always fully built, in every mode. The first draft let a Career site show its
player's facility levels; that is dropped, because buildings whose shape follows a rival
would change what a local vessel can collide with when a rival's file arrives (6.4). The
buildings are the same in every game and never change. An unassigned site has them too.
A copy is not cloned from the live KSC, which shows the local player's levels; it is built
from each facility's top-level model (the last upgrade level's prefab), and its facility,
destruction and click behaviour is stripped before it wakes, because those parts register
with the game by the stock building ids and two buildings with one id would share stock
state.

Solid scenery is real ground, so a player can land on a rival's runway and take off from it;
that is allowed, it is terrain like any other. Three things must be true for it to stay
only terrain (spike S5 built such copies: no scripts, only meshes and solid shapes, and a rocket
standing on one does not count as at the KSC):

- A stock building's colliders carry tags that the game reads: a vessel standing on one is
  "landed at the launch pad" or "at the runway", stock checks by name whether a launch site
  is clear, and the KSC grounds give building-by-building science. The copies must carry
  none of those tags. Otherwise a vessel parked on a rival's pad would read as standing on
  the local player's own pad, and four sites' worth of building science would exist.
- No science comes from a rival's site beyond what the terrain there gives anyone.
- Parsek's own readers of launch-site names (the launch-area retirement rule) must not match
  a copy. Nor does a name tell the sites apart: at every home site the stock names are the
  same (`LaunchPad`, `Runway`), so a rival recording's launch-site name does not say which
  site it left. The site is taken from its player's seat (`siteSlot` in the player file).

**The terrain is the same in every game.** All four flattened patches exist in every race
save, whoever is playing. A rival's ghost rolling down its runway must sit on the same ground
in every game.

**Who launches where** (owner ruling 2026-11-14):

- Your own KSC: only you. The stock launch flow from the VAB and SPH puts your vessel on your
  home site's pad or runway. There is no way to launch from a rival's site.
- The stock alternate launch sites (the Dessert launch site and airfield, Woomerang, the
  Island airfield): common. Any player can launch from them, exactly as stock offers them.
  The review found the catch: all of them come with the Making History expansion, and a game
  without it has none. So whether a race uses them is a race setting the creator chooses
  (owner ruling 2026-11-14). It is off unless the creator turns it on, so a rival without
  the expansion can join by default (owner, 2026-11-15). When it is on, joining needs the
  expansion, and the race's
  difficulty settings enable the sites from the start, so nobody has to travel farther than a
  rival to unlock one. When it is off, every player launches only from their own site. (The
  sites stock hides until a player has visited them are not part of this: they would favor
  whoever lives nearest.) The race setting maps onto stock's "allow other launch sites"
  difficulty option, which a player can switch mid-race. The race setting wins (owner,
  2026-11-15): in a race created without the sites, launches from them stay refused and the
  stock option shows greyed, whatever the difficulty settings say. This is a stock-control
  annotation under the standing exception: the option's own disabled state with the reason
  (the race was created without these sites) on that same option, and the launch refusal
  reads the same predicate as the greyed option. Two parts are certain: the setting itself
  is held off (set back at every load and whenever the stock difficulty window applies, since
  stock reads it directly, for example for the ground stations at those sites), and launches
  from those sites are refused. The option is greyed with its
  reason as the switch's tooltip (built by R2-08). The launch lists of the editor and of the
  Space Center show only the sites the race uses, so the ones stock hides until a visit never
  show up there either, and a launch site another mod adds is refused in every race, because
  the other players may not have it.

**Launch areas.** The site table also lists the launch areas: for each of the four sites the
pad (a circle around the pad's spawn point) and the runway (the whole strip, not only its
threshold), and for each stock alternate site its pad or airstrip, each with a margin.
Proposed sizes: 100 m around a pad; the strip's own length and width plus 50 m around a
runway. Because they are in
the site table, every game agrees on them. The alternate sites' areas count in every race, also in one
that does not use those sites and in a game without the expansion. The two pads (desert, Woomerang) have
the 100 m circle. The far ends of the two airfields' strips are not measured, so the Dessert airfield and
the Island airfield each have a circle of 2 km around the point a plane starts from, wide enough for the
whole strip and some land around it. They are the exclusion areas of section 7.7.

**Equal science at every site.** The KSC area and its buildings are science locations of
their own (the KSC biome and the building mini-biomes), worth real science in the first hours
of a Science or Career race. **For the player: your own space center gives the same science
wherever it stands.** Stock names the place a landed vessel stands at from tags on the colliders
and triggers of the KSC (the pad, the runway, the grounds and each building), and an experiment on
the ground reads that name before it reads Kerbin's biome map. The tags are part of the space center
and move with it. Flown at sites 1, 2 and 3 on 2026-12-23 (spike S2): a craft on the home pad is at
`LaunchPad`, on the grounds at `KSC`. So no biome override is built. Low flight over a site reads the
biome of the land around it, at the stock KSC too. A scenery copy has no tags, so it gives the biome
of its ground and nothing else.

**What is not equal, said plainly.** The sites share a latitude, so every player launches
into the same inclination with the same rotation speed, and interplanetary windows are the
same for everyone. Three things differ and are accepted:

- *Height* (the owner's ruling above).
- *The neighbourhood.* The stock KSC has a shore, water and an island airfield close by; the
  other sites have whatever lies around them. Early science flights to nearby biomes are
  therefore not identical. The Space Race window shows each player's space center and its height;
  a list of the biomes near it was meant here and is not built (todo MP-SITE-BIOMES).
- *The time of day and the Mun.* When a race starts it is morning at one site and night at
  another, and the Mun comes overhead up to three hours apart. Dates are compared to the
  second, so this can decide the first direct Mun and Minmus flights; the owner accepted
  that seat luck knowingly (6.6).

**Moving the space center cleanly.** It works, at a scene change only (spike S4, flown 2026-12-22 at
all three sites): the move takes under a millisecond, launches, recoveries and the Space Center work,
recovery pays in full, and moving back restores stock Kerbin to the last bit, so a race and a
single-player save can share one session of the game. Moving it while a Space Center is on screen
does not work (the camera stays behind), so Parsek never does. No recovery and no career needs
converting.

What a move changes, at the scene request except where it says otherwise (as built, R2-03 to R2-07 and R2-16):

- *The space center object*, by the three numbers stock places it from (radial, height, final angle).
  Stock places it from them again whenever it starts Kerbin's terrain, so the next scene builds around
  the new place. The final angle takes off the turn the city would make about its own up axis.
- *What stock remembers of the place*: the space center's latitude, longitude and surface normal, which
  every stock reader takes through that one object (recovery value, survey contracts, the warp to the next
  morning, the distance records, random surface points, music); the launch points; the space center's
  ground stations. Each is turned by the site's shift in longitude, the launch points and stations are raised by
  its height above the stock KSC's ground, and all are taken back the same way. None is read from the objects again: a launch point has no object while a scene
  changes, and in a flight near another planet the objects' positions are rounded to hundreds of metres.
- *Parts stock holds outside the space center object.* While a Space Center is open stock takes the
  carrier of its camera out and puts it back at the scene request. A race save's sites are set up just
  before that, so such parts are put back first; else a load from one Space Center straight into a race
  leaves the camera 120 m low.
- *The Space Center camera* keeps the height it has above the stock KSC, 55 to 490 m too high at the
  other sites. Parsek lowers it in every Space Center scene and places it at once, because the camera
  does not move by itself while a dialog is open. With Kopernicus installed stock's camera starts at the site's own
  height, so Parsek leaves it (R7-17).
- *With Kopernicus* the point stock measures recovery from is the middle of the space center, 312 m east of stock's
  own, at every site: Kopernicus puts it there when KSP starts, in single player too. Parsek turns it from where it
  stands. The buildings, the pad and the runway are not affected (R7-17).
- *The ground*: each of sites 1 to 3 is a copy of the patch that flattens the stock KSC, with another
  place, angle and height. Site 0's stock patch stays where it is in every game, and every race save,
  whatever its home site, has all three copies. No terrain restart is needed: stock starts the terrain
  and reads its list of patches at every Space Center and every flight. Stock's patch also answers height
  queries on the far side of the planet, where another site stands, so a copy refuses those.
- *The scenery copies*, built last. A copy is drawn only from as near as stock draws the real space
  center; from orbit it would else show through the planet.
- *The grass plates* under the buildings are part of their models and coloured for the stock KSC's
  ground. The other sites' ground is darker, so each site's row in the table has a factor for the
  plates' colour, laid over the space center and its copies without changing a stock material. A building that stock loads
  or upgrades later gets it at that moment.

Parsek's own readers of the place (single player's 50 m circles and the ghost hidden inside them) take it
from the live object, so they follow it; Parsek holds no second home position (R2-05). The map and the Tracking Station go on showing the stock KSC painted into Kerbin's surface.

The whole set is applied or undone at the scene load request, before the next scene is built. The
one scene request handler, `ParsekRaceBoot.OnSceneRequest`, calls `RaceSites.Reconcile` on every
request, the main menu included, and compares what is applied with what the game being loaded
wants: stock for the main menu or a save with no race mark, else the race's site table and home
site. A race save's first scene applies; a scene change inside one race save (flight, quickload,
revert, rewind, Re-Fly) changes nothing; any way into a single-player save (the main menu, a load
from inside a game, a harness load) restores stock first; a race save with another home site
restores, then applies (edge case 31). Which game is being loaded is not the same on every way in
(decompiled, KSP 1.12.5). From the main menu it is already the current game at the request. When a
flight save is loaded or a flight reverted, stock holds the new game in
`FlightDriver.FlightStateCache` and the current game is still the old one, so the handler reads the
cache there. When a Space Center save is loaded from inside a game, or a flight is reverted to the
editor, it is still the old one too (stock writes `persistent.sfs`, then asks for the scene). Such a
load normally stays inside one save folder, where the mark is the same. The race gate therefore
decides twice, at the scene request and again after the load, and the second answer wins and is
logged when it differs. The terrain takes the first answer: spike S4a showed that the scene request
comes before the space center is set up on every way in, and that the later event, the game's state
load, is too late for all but a launch from the editor. Apply and restore are one pair of
operations with an in-game test on both. A failed step rolls the whole set back to stock and logs
the step. A race save whose sites cannot be set up (a step fails, or Kerbin was changed by a mod
after the race started) is not loaded: the game stays at the main menu with one message naming the
reason, and the save is not touched, because loading it on stock Kerbin could destroy the vessels at
its home site (owner, 2026-11-15). The refusal is decided before the save's first scene loads, in a
prefix on `Game.Start()`, which every way into a saved game calls and which is what loads that
scene; a scene request cannot do it, since stock fires the request event and then loads the scene
anyway. Stock itself rewrites `persistent.sfs` from the game it has just read before `Game.Start()`
(the load dialog and the quickload), so "untouched" means no scene ran and no Parsek code wrote.
Spike S4a flew it: the player stays at the main menu with the message, another save loads normally,
and the file differs in its timestamp and one empty message node only. The
same prefix compares the save's tech tree and counted parts with the race
content table (7.2): it refuses the load when the race does not allow play without scoring, and
otherwise shows the one warning, Continue or Cancel, before the scene loads.

### 7.4 Looks

A player has a color and a suit, and picks the two apart (owner, 2026-12-29; until then a suit came with
one color). The color belongs to one player of the game alone, for it is how the others tell whose ship they see.
The suit is free: two players may wear the same. There are four of each, in one table; the
suits are stock's (owner preference: stock first):

| Number | Color | Suit | Needs |
|--------|-------|------|-------|
| 0 | Purple | Base suit | nothing |
| 1 | Green | Slim suit | nothing |
| 2 | Orange | Vintage suit, stock's orange one | Making History |
| 3 | Blue | Future suit, stock's blue and grey one | Breaking Ground |

A new player starts with the first free color and the suit beside it. Files from before the split name only
`look`, and mean the suit of that row.

The slim suit's EVA parts exist by name in the base game; which install folder ships them is
checked by spike S3 on a copy of the game without the expansions. The race rules name the
four suits with a list of their own, because the stock suit type cannot be named by the
headless race core.

The four colors were chosen to match the suits' dominant colors, but for the white base
suit, beside which stands a light purple (owner, 2026-12-23: white icons are too close to the player's own grey
ones); green for the slim suit (a dark olive gray, too dark for a line on the map), orange for the
vintage suit, blue for the future suit (owner, 2026-12-23; the other way round before). The color is used for that player's ghost labels and map icons, the icon
of their row in the Tracking Station's list (owner, 2026-12-23: every rival icon in map view and in the Tracking Station
has a tinge of its player's color, and the player's own icons stay grey as in singleplayer), orbit
lines, and their column and cells in the Space Race window. Four players always have
four different colors, whatever their kerbals wear.

Stock has each expansion suit in three colors, and its kerbal parts come in a light blue vintage and an
orange future suit, the reverse of the colors beside them in the table. So the race puts the orange vintage suit
(`vintage_<gender>_0`) and the blue future one (`future_<gender>_1`) on its kerbals, own and rival
alike (owner, 2026-12-23: "future suit has a lot of blue, vintage should be orange"). The glowing lines
of the future suit are the kerbal's suit light, which stays the player's choice (orange in stock).
The kerbals of the player's own ghosts wear his suit as well, so nobody changes color when a ghost becomes
the real kerbal.

**Where a DLC is missing.** The base game itself brings the base suit in four colors. A machine
that lacks the DLC shows the orange one where the vintage look would show and the blue one where
the future look would show: on the player's own kerbals if they picked it, and on a rival's ghost
kerbals. A suit is therefore always available and always distinct, with or without DLC.

- The blue one is dyed in the table's blue, whatever the player's color, on the suit's material in memory. Stock's own is mostly
  white from the front, so it could be taken for the base suit; dyed it reads as blue from all sides,
  its stripes stay visible and face and hair keep their color (seen in flight, 2026-12-23). The orange one
  needs no dye. The owner can still choose stock's untouched blue suit (card of 2026-12-23).
- Nothing is drawn or shipped, and nothing is added to the stock suit picker: both are
  stock suits the picker already lists (`default_male_3` and `default_male_0`, and the female
  ones; KSP 1.12.5, seen on a copy without the expansions on 2026-12-23). This answers Q-20 and
  makes Q-19 moot.
- On a kerbal outside, stock puts the suit on by its name (`ProtoCrewMember.ComboId`, read by
  `KerbalEVA.SetDefaultTextures`). Parsek dyes it right after that, in a running race only; nothing of
  the dye is saved.
- Inside the cockpit and on the crew portraits stock shows no such color:
  `Kerbal.SetupKerbalModel` gives every kerbal the plain texture of its suit model (decompiled,
  KSP 1.12.5), so there a replacement suit shows white for now (todo MP-OWN-CREW-SUITS). Stock's own
  expansion suits differ there too: seen on 2026-12-23, the vintage kerbal has orange sleeves inside and
  the future one a white-gray suit.

**Applying the look.**

- Own kerbals: the race suit is locked (owner, 2026-11-15; the owner chose this against the
  recommendation to leave the picker free). Every kerbal of a race save wears the player's
  suit for the game, always. A kerbal is dressed when it joins the roster (the starting crew of a new
  save, later hires and rescues), and at every load Parsek dresses every own kerbal that is
  not in that suit, so no suit state is kept in the save. The starting crew is created before
  any scenario exists, so no hook sees it join; the first load of a new race save dresses
  it. A suit changed in Settings re-dresses the whole roster at
  the next load. Stock resets a suit whose DLC is not installed to the default suit when it
  loads the save, before Parsek runs, so on a machine without the DLC the same load dresses
  the player's own kerbals in the replacement (spike S3 checks what stock does).
- The suit choice of the stock suit picker is blocked in a race save. Only the suit choice:
  the same stock window still lets the player take off a kerbal's helmet and neck ring and
  change the suit light color (owner, 2026-11-15). Stock has one way into that window, the
  suit button of a crew list row, which the Astronaut Complex and the VAB and SPH crew
  dialog both show, so one block covers every place (found by decompile; the task that
  blocks the picker, plan, looks phase, re-checks it). The block is a stock-control
  annotation under the standing exception: the suit buttons' own disabled state, with the
  reason "Your suit in this game" on those same controls, and a click-block
  on the suit choice that reads the same predicate, so a click that reaches it anyway changes
  nothing.
  In a single-player save the picker is untouched.
- Rival ghost kerbals (EVA ghosts) are drawn in the rival's suit, the one every race
  kerbal wears; the ghost build does not read the suit from the recording. Today's EVA
  ghost is built from the kerbal part named in the
  recording, and the suit styles may be separate parts: on a machine that lacks the
  expansion a recorded suit's part would be missing. An EVA kerbal is a vessel of a single
  part, so its whole ghost would fall back to the plain placeholder sphere; a kerbal in an
  external seat of a larger vessel would just be missing from that vessel's ghost. So the
  ghost build needs a substitution, not only a texture, and it covers both cases: any kerbal
  part resolves to one the machine has, dressed in the look's suit or its replacement. The
  texture is new as well: a ghost kerbal shares the stock model's materials today, so no
  ghost shows a suit color yet (addition A4 of 15.11; VERIFY in task S3).
- Rival vessels keep their own appearance. Their label, map icon and orbit line carry the
  color. A rival map vessel the player focuses shows the stock focus color instead, like any
  focused vessel. The label and the map name also carry the rival's display name, because
  colors are hard to tell apart for some players (light purple and blue for a red-blind one):
  `Ana: Kerbal X`, beside a ghost in flight as on the map and in the Tracking Station, where an own
  ghost reads `Ghost: Kerbal X` (owner, 2026-12-23; before, `Ghost: Ana - Kerbal X`).

Rosters are private. Each player has their own Jebediah; a rival's kerbals exist in the local
game only as names on ghost labels, so equal names never collide.

### 7.5 Export

A player's public state is exported as a new standing whenever it changed. At each sync tick
(below) the exporter computes a digest of the public state: the effective committed recording
set with content hashes, the milestone table, the leftovers, the flags, names, the player's own
name, look and site, disclosure facts, the player's own numbers (`STATS`, 6.1). If it differs from `lastStandingDigest` in the local race
file, it writes any new payload, then the standing (to the local `own/` folder first, from where it
is copied to the shared folder), and stores the new digest. While the newest own standing reads, it
says for itself what was shared last, and the stored digest is not asked. One whose file was
damaged before it went out is written again under the next number, since nobody else has it. One that
rivals can have, and whose file here does not read, may say something the next one would leave out. So nothing new
is shared while the save is as it was loaded or a mission cannot be read; it goes on when the file reads again (a
program may have held it for a moment), or once the player did something and every mission can be read. The
receipts (`SEEN`) are not part of the digest: seeing a rival does not by itself cause an export.

What "effective committed" means is exactly what single player already means by it (ERS): a
flight that was merged and is not superseded, retired or discarded. So:

- An unmerged flight, a flight awaiting its merge dialog and an open Re-Fly attempt are never
  shared.
- Nothing is exported while a Re-Fly session is open; sharing waits until it ends (owner,
  2026-11-15). The effective set hides the flights
  the open attempt would replace, so a standing written then would withdraw flights the
  rivals already have. The standing stays as it was until the attempt is merged or
  discarded. The exporter asks the effective state whether a Re-Fly session is open (a read
  it gains for this), not the flight scene.
- A Re-Fly merge replaces the superseded flight in the next standing.
- A flight that is still open to Re-Fly (merged, earned nothing after its separation, ended
  in a crash or was left in flight off focus; single player lists it under Unfinished
  Flights) is an effective committed flight like any other: it is shared, and rivals see it
  as a ghost. Single player closes a flight to Re-Fly once the ledger counts anything it
  earned after its separation, a milestone included, and what it earned before the
  separation stays when it is re-flown. So the date the ledger credits for a milestone is
  never on a flight a Re-Fly replaces; a flight still open to Re-Fly can hold only a later
  repeat of a milestone an earlier flight already holds. A Re-Fly merge can add a date to
  the table, and can take away only such a repeat (it matters for the board only when the
  earlier date does not score, 7.8). A date it adds is the game date of the re-flown flight,
  which lies in the past of the player's clock; it is treated like any date reached after a
  rewind: it can take a first, and under the no-retakes rule a rival flight the game had
  already seen blocks it (7.11). No rule is special to Re-Fly.
- **A player cannot load past a merged flight** (7.16), so the rule below is for the ways that are left: a
  save put into the folder by hand or by a sync program, a backup, and KSP ending early after a merge in the
  air, before the game was saved again.
- A load that drops flights (an older save that came back in one of those ways) drops them from the next standing
  (principle 7; the co-op rule "shared stays shared" is gone because nothing depends on a shared
  flight). That standing is written once the player does something new in the older save, a flight
  or anything else that changes its history. An older save is one whose flights were all shared before
  and are not those of the newest standing: one is missing or ends sooner, or one is back that the player
  took back since. So whoever plays on from an older save, and then looks into the one he left, brings
  nothing back with that. A mission that is in the air in the loaded save is
  nothing new until the player merges or discards it; discarding it counts, although it leaves the save as it was
  loaded, and so does a revert. When Parsek drops it without asking, because nothing had changed (a visit to a vessel, a craft left on
  the pad), that is still only a look. One that is begun there and discarded changes nothing. What is taken back in the newest save is shared at once. Walking from building to building, into the Tracking
  Station and back is nothing new, although the game loads its data again each time. Looking into an
  old save and going back to the newest one leaves the race untouched. A save with a flight that was never
  shared is always shared: the player had played on in it, and the game ended before it could be. A date that comes back that
  way keeps the standing it first appeared in (`since`, 7.11). The player is told once, after the
  load: "2 shared flights left the game", because under the no-retakes rule a dropped first may not
  be retakable (7.11). A flight's standings go out after it, so in a flight nothing is said: what is still
  gone when it ends is told then.
- A rewind changes nothing by itself: committed flights in the player's future are still
  theirs and stay shared.
- A flight whose file cannot be read this session is not a dropped flight: it stays as it was
  last shared, with its milestones (6.3).

**Nothing is shared or received during a Mission Rewatch, or while Parsek is off** (review of
2026-12-22). A Mission Rewatch copies the save folder, plays in an older copy of the world and
puts every file back at the end; a share sent in between would be in the shared folder and not
in the save. The race folder is part of that copy and comes back unchanged, because nothing writes
to it during the visit. For the player: from pressing Rewatch until you are back, you see your
rivals as they were known when you pressed it, and nothing goes out or comes in. Sharing continues
at the first check after your return, and messages wait for it. "Sync now", the Multiplayer settings
and the show toggles are greyed with the text Parsek already uses there, "Not available while
rewatching". The same pause holds while Parsek is off (7.1). Every
writer of race data and every import asks one predicate first (15.7), and none keeps a queue: the
first tick afterwards works from the state it finds.

**Sync ticks.** Save load, entering the Space Center or the Tracking Station, after a tree
commit or a Re-Fly merge, a low-frequency poll in the Space Center and the Tracking Station,
and the Sync now button (since 2026-12-29 only there in the two pauses it ends). During a flight the only ticks are the one after a commit and the
Sync now button, and both only export; nothing is polled and no rival standing is applied
while a vessel is flying. While copies run on the main thread (15.9; whether a copy worker
replaces that waits on spike S8, open: question Q-18, section 13), an export during a
flight writes only the local own mirror, and the copy to the shared folder waits until the
flight ends.

The tick after a commit is found by watching the effective recording and ledger sets the game
already caches: when their content changes (which flights, which ledger rows), a commit or a merge
happened. The lists themselves are rebuilt at every scene change and say nothing. The exporter adds
no second listener to the merge dialog's commit event, which is a static that only the flight scene
writes.

**Order inside a tick: export first, then import.** The standing written in a tick lists as
seen only what had been applied before the tick. And nothing is imported while a flight of the
player's own waits to be merged or has not gone out yet, a locked file or an open Re-Fly included:
what the rivals
sent keeps arriving, but it takes effect after the player's own flight is out. A flight flown
before the player's game had applied a rival's claim is therefore never stamped as "flown after
seeing it" (7.11).
The one exception is a game that has just joined: it writes no standing until its first
import has completed, so a late joiner's first standing lists everything already shared.

A standing carries the time at which the newest change in it was first seen, not of the moment its
files were ready: a flight ended just before the end date is not late because its files took a
minute. But a share is never dated before something it holds: a flight seen at 19:58 and another at
20:03 that go out together are dated 20:03, so with an end at 20:00 that share does not count.

**Leaving the game right after a flight.** A share made in flight goes to the shared folder when the
flight ends. A player who goes from the flight straight to the main menu gives Parsek up to two
seconds on the way out to copy it; what does not fit goes out at the next visit.

A share that is held says so: "waiting: Re-Fly in progress", "waiting: a flight is not merged yet",
"waiting for the next save". The status never reads "up to date" while something waits.

An export failure (folder offline) is silent apart from the status text and one log warning.
Nothing is lost: the standing is in the local own mirror and is copied out when the folder
returns (6.3).

### 7.6 Import and the rival store

The shared folder is never read while the game needs an answer from it. A copy step (15.9)
brings each rival's standings and then the payload the newest complete one names into the local
rival cache. At each sync tick the game looks only at the cache: for each rival it finds the
highest-seq standing that is complete (6.3), checks it against the witness log and the chain
(7.15), and records it as that rival's applied standing. Then it rebuilds that rival's part
of the rival store and recomputes the board. The board never waits for a flight's files: it reads
the standing alone, so points are right within seconds of a sync, and the ghosts follow.

**A first sync of a long race** can bring thousands of files. Files that are already on the PC are
copied a little in every frame, not one per poll, so it takes minutes of a running game and not
hours, and the status text counts them ("receiving 340 of 2100"). Only files a sync program keeps
online are held to the slower pace of 15.9. A newcomer's own first share waits until each rival's
newest complete standing is in effect, never for one that is still half sent. One that a sync program
keeps online is waited for until it is here; a folder that cannot be read is given three polls.

One older standing is fetched too: when the race has an end date and a rival's newest standing
is stamped after it, the copy step also brings the highest-numbered one stamped before it, if
this machine does not have it. Without that, a machine that did not sync between the two would
show another final score than the others (7.10).

- **The board updates at once**, in any scene.
- **Ghosts update at scene changes.** While the player is in flight the new rival ghosts wait
  for the next scene load, so nothing appears or vanishes around a flying vessel.
- **The rival cache is outside the save.** A quickload, a rewind or a revert does not roll
  rivals back: their world does not depend on the local timeline. At every load the rival
  store is rebuilt from the cache, and only from the cache.
- **Flights load lazily.** The rival store is built from the standing (ids, game-date
  ranges, leftovers, milestones, flags) and the rival's tree files. A tree file is a small
  config file and holds what a leftover needs and the standing does not: the end position,
  the terminal orbit, the endpoint body, the terminal state and whether the vessel is
  debris. No trajectory or snapshot file (`.prec`, `.craft`) is opened when the store is
  built. A flight's trajectory file is opened when its ghost is first needed, so a scene load
  does not parse every flight of every rival (15.13); until then the ghost engine skips that
  flight with a neutral reason of its own (`HostFiltered`, the next free number when it lands,
  20 today), never as a finished flight.
- **Missing parts.** A rival recording that uses parts the local install lacks plays as a
  ghost with those parts skipped, and the Space Race window notes "Carol uses parts you do not
  have". The loader removes those parts before the ghost is built and logs them once per
  flight, not once per part. Kerbal EVA parts are kept, so a kerbal in a suit part of an
  expansion this machine lacks still reaches the look substitution of 7.4 and shows.
- **Text from other players is cleaned.** Names of players and vessels, site names and plaque texts
  come from files anybody can write. Formatting tags, control characters and extra line breaks are
  taken out and the length is limited, once, on the way in, so a name cannot repaint the window or
  fill the screen.
- **Missing bodies.** A rival flight to a body the local install does not have (a planet
  pack on one side) is not played; its board row shows, and still counts, marked "cannot be
  watched here".
- **Removal.** A recording the rival's latest standing no longer names leaves the rival store;
  its ghost, its leftover and its flags go with it. Cached files that no kept standing
  names are deleted at the next import tick outside a flight; the 3 days of 6.3 are the
  shared folder's.

### 7.7 What a rival's world looks like

Rival ghosts play at the game dates they were recorded, against the local player's clock.

- **A flight in the local past** is over: only what it left behind shows.
- **A flight in the local future** plays when the local clock reaches it, like any committed
  future flight of the player's own.
- **Rival ghosts are only seen.** They have no collision, cannot be docked to, boarded, grabbed,
  transferred to, flown, renamed, recovered or terminated, and no stock action reaches them (the
  existing ghost guards). A refused click says whose ship it is, such as "Kerbal X is Ana's ghost
  and cannot be flown", never that it is the player's own recording. They are never CommNet relays
  or control points: only the player's own ghosts relay, and a rival's network never changes the
  player's game (owner, 2026-11-15; 6.4). Their connections are not drawn either: "no need to show
  connections of other players, thats their own private stuff" (owner, 2027-01-01). A rival's flight plays at its date; a loop of his plays again, below.
  They can be targeted for navigation, like the player's own ghosts, for example to fly alongside
  one or measure a distance (owner, 2026-11-15).
- **A rival's loops** (owner, 2026-12-26; R7-12, the plain ones and the ones to moons and planets built 2026-12-27). A mission the rival loops flies again in the
  player's game, as ship, map icon and orbit line and in the Tracking Station. The date is always the player's own: a rival who is
  behind, ahead or has stopped playing has the launches of that date, because a loop round one planet flies on and on.
  Before the first launch the flight is there once, at its date. A loop that was turned off, changed or deleted has its old
  launches up to the date the rival's game noticed it, then the new ones or none; a ship under way is gone at that date without an
  explosion. A ship that ends in orbit or on the ground stays there until its loop takes it away, as in the rival's
  own game. A change shows at the next scene. When the rival's clock goes back, his loops are cut at that date.
  - *Which ones:* without a dock: round one planet one ship at a time (a launch leaves after the one before is over), on whole turns of the
    planet or with no orbit in it. Loops to moons and from an orbit round the Sun fly launch by launch, as many as the rival's game listed
    (up to 12 ahead); after the last one there is none until he plays on. Loops between planets do too, each launch on its own arc, up to 12 of
    each ship; of a trip that takes longer than the time to the next window all ships are seen that are under way. The rival's game works these arcs out
    outside its flights only and beside its own, so nothing it draws changes. Loops that dock with a station in space, from the ground or from another station, do too (below). Every other loop shows its flight once. A short flight that never reached an orbit, such as a plane's, is one only when its loop interval
    is longer than the flight; at the shortest interval the rival's own game flies several of it at once.
  - *At a station:* the ship docks with the rival's station as the viewer's own game draws it: the leftover of the flight that the row names. One
    that is not shown there, or stands over 50 km from where the row has it, is taken from the row, so the ship docks where its owner sees it. A
    vessel of the local game is never asked, whatever its id: the stretch is written out as samples over the ground when the copy is made
    (`RivalFlight.Beside.cs`), at most 2 cm off the station's orbit between two. A station that moved changes the plan of its owner's game, and the row at his next sync.
    A ship that starts at a station leaves the rival's station in the same way. At a base on the ground it flies its own path; once
    the base was moved, no launch that starts there is told. While it is docked on its way, only the ship is drawn (`HIDES`, 6.1), since the station stands there by itself. Docked for more than about a quarter of an hour, it has samples for the
    minutes round the date that is shown only, written again as the clock goes on, and is on the station's own orbit before and after them and with a clock too fast to see the difference (`RivalFlight.Stay.cs`). A launch that flies beside a station,
    not docked, for longer than a lap up to 1,300 km over Kerbin is left out. A ship that comes to its station a little early or late flies its way there faster or slower and comes back to its clock after the dock, as its owner sees it. A ship that is led in along the orbit of its station (at Duna and Ike) is told so: how far it is ahead or behind, above and beside, along that orbit. A tour past several planets, or out and home again, is told launch by launch like a flight to one planet.
    Left out is a ship that waits on an orbit while it is on the way from one station over to the next.
  - *Supply routes* (built 2026-12-27) are told like the loops to moons, always launch by launch, since a ship may stay home. While the route sends its ships
    the next ones are told ahead. From the sync on that finds a ship at home, none to come is told until one leaves again, and one that was told and stayed home
    is taken back; those that flew stay. Before a pause that waits for a run to end, and for "Send once", only the ship under way is told. A paused or deleted route ends its
    row at the date the rival's game noticed it, and a ship under way is gone then, as in that game. When a station is moved while a ship is on its way,
    that ship flies on to its next dock along the path it left on, as its owner sees it (`LaunchStretches.OnItsWay.cs`). What it carries, what a station holds,
    what it costs and why it waits are not in the file, nor that it is a route. A route that cannot be told, by the
    same reasons as a loop, shows its recorded flight once and nothing after it. A flight has a loop or a route, never both.
  - *What the viewer does:* no loop code of his game runs for it. A launch is a copy of the flight with later dates in a place of its own
    (`RivalPlaces`), so everything that draws a flight draws it. The files are opened once per scene. Near the
    player its ship takes the places left over after the flights that are under way (`RivalGhostRoom`), and in a fast warp one
    copy a frame is moved on. The copy of a launch that is told by itself is put together from its parts (`RivalFlight.Launch.cs`): each part of the
    recording with later dates and turned in space about its body's axis, an orbit of the launch's own where it has one, a ship that waits on the
    ground where it stands, one that waits in space at that place, and nothing in a gap. All of it, samples, orbits, events and the map, goes through one turn. Each looped ship keeps its one map vessel from launch to launch; at most 300 of a player are drawn.
- **From one recording to the next** a rival's ship is drawn without a gap, as the player's own ghosts are
  (`RivalSeams`): where a flight was cut the next piece takes over the ghost, and at a dock, an undock or an EVA the ending
  ghost is drawn on until the next ones are built. Through a longer time that nobody recorded it stays on its orbit, or
  where it stands on the ground (`RivalPauses`). A ship that leaves the Sun stays on its open path too, as the own one does.
- **As the player's own ghosts are drawn,** a rival's ship that breaks up piece by piece loses only the parts it really lost at
  each step (`RivalBreakups`), goes on without a jump where its samples end and its orbit begins (`IOrbitsJoinPoints`), and
  lands on the ground of this PC, also with another terrain detail (`RivalGroundLift`).
  *Known difference:* a station a rival left is drawn moved onto the last samples of its flight, as an own ghost is, and a ship
  of his that docks with it goes along, so on this screen the two meet. In his own game the station is the real vessel, on its
  orbit without that shift. So this player can see the pair some way off from where the rival sees it: 76 m in
  `bdock-station-flown-recorded`, 39 m in `bdock-redock-transfer-recorded`, 19 m in `duna-two-stations-recorded`, and under 2 m in the other 13
  committed flights with a station.
- **Leftovers.** After a flight ends, what it left stays visible from that game date on: a
  vessel left in orbit stays on its orbit with an orbit line and a map icon in the rival's
  color; a vessel left on a surface stays where it stood. A recovered or destroyed vessel
  leaves nothing.

  How long a leftover stays is something only its owner's game knows: the vessel may later be
  flown again, recovered or deleted in the Tracking Station, and none of those is a shared
  flight. So the owner's exporter says it: the standing's `LEFTOVERS` block lists each
  flight that left something, with the vessel's type (for its map icon), from which game
  date, and until which (the start of the next flight of that same vessel, the moment another
  flight docked to it, boarded or grabbed it, its recovery, or the moment the owner's game found
  it gone; empty while it is still there). The viewer shows a leftover exactly inside that window.
  The dates are those of the owner's whole timeline: a station that a later flight brings down
  goes at that date, also while the owner's clock is before it after a rewind. A vessel that stood
  for less than a second between two flights is no leftover. The type is the one the owner sees,
  so a type they chose for the vessel is shared too.
  Parts that another ship broke off it while it stood are gone in the rivals' games from that date on, without an explosion.
  A ship that was falling when another ship took it along does not crash in the rivals' games: its replay ends at that date.

  What a leftover looks like is the flight's own ghost held at its last moment (the staged,
  deployed look the flight ended with), not a second snapshot. It is an ordinary entry of
  the rival ghost lane with no mode of its own: the loader extends the flight's end to the
  leftover's end (an empty end becomes a finite horizon) and, for a vessel left in orbit,
  appends an orbit tail; the engine already holds the last pose past the last point and
  plays an orbit tail. So it obeys the same distance rules and the same ghost budget as any
  ghost (15.6, 15.13), with the lowest priority. Debris is not kept (owner, 2026-11-15):
  only flyable vessels a rival left behind (landers, stations, rovers, bases) leave a
  leftover, and the exporter lists no debris in `LEFTOVERS`, so a rival's spent stages do
  not clutter the sky. Debris still plays with its parent while the flight itself replays.

  How it is built (R3W-11, R3W-12), as rules for the player:
  - The map and the Tracking Station show every leftover from the moment its flight is over, wherever it is.
    Nothing is loaded for that: the mission's file says the last orbit or the last place on the ground.
  - In flight, a leftover is drawn as a ghost when the player comes near: its files are opened from 80 km on, and a
    ghost is drawn from 50 km on.
  - A craft on its way out of a planet's or moon's reach is shown until it crosses the edge of that reach
    (the sphere of influence) and is gone from there: no shared file says where it goes next. A moon it
    would meet on its orbit is not seen either; its owner's game shows both.
  - Between two recorded pieces of one flight a rival's ship is drawn as the owner's own ghost is: on its orbit when that stays
    up, on the ground where it stands, anywhere else where it was for up to 5 seconds.
  - When a scene holds as many ghosts as it may (24), eight places are kept for flights under way, so parked
    stations never keep a launch from being seen.
  - A craft whose last recorded place is more than 1 km from the place where it came to rest has its icon at the
    right place and no ghost, rather than a ghost in the wrong one.
- **Flags** are the exception the owner asked for: a rival's flag can be walked up to and read. It
  goes at the date a kerbal took it down, or the owner removed it in the Tracking Station, or it was
  knocked over in a flight that is shared. A
  rival's planted flag, listed in the standing's `FLAGS` block, appears from the game date it was
  planted as a **plaque replica**: a flag model with the rival's flag texture when its path
  (`flagUrl` in `FLAGS`) names a texture this install also has, as every stock flag does, and the
  default flag texture otherwise (a flag's texture is a path inside its writer's install, and a
  custom flag file is not shared), plus a click target, which opens the stock plaque dialog with
  the rival's text. It is not a vessel. This is a change from the first draft, which reused
  Parsek's own flag replay: that replay creates a real flag vessel, which the game saves, which
  stock lets a player switch to, recover and target, and whose stock states re-enable taking it
  down. A replica has none of those problems by construction: nothing to strip at save, nothing in
  the vessel list, nothing a contract or a stock action can find, and no collider to trip over. The
  model is a copy of the stock `flag` part's own, posed as stock's planting animation leaves it (spike
  S7; as built, R3W-24).
  - It is drawn within 2.5 km of the player's vessel. A left or right click on it from up to 50 m opens the
    stock plaque dialog, with the rival's name for the place, the text without formatting tags, and then
    three lines of their own: which kerbal planted it, which player it belongs to, and the exact date (owner
    2026-12-23): `Planted by Jebediah Kerman`, `Player: Ana`, `Day 31, 2:14:05`. The date is the race's (7.13), so
    it is the same for every reader. The date that Parsek writes behind a plaque's text in the planter's own game
    is taken off when the flag is shared. The controls answer again when it is closed.
  - The Parsek popup that was allowed in case the stock dialog could not show the text is not needed.
  - It stands at the height it was planted at, so with other terrain detail settings than the rival's it can be a
    little too high or too low.
- **Launch areas stay clear** (owner ruling 2026-11-14). Whatever a rival left inside a launch
  area (section 7.3) is not shown to other players: no leftover, no map icon, no orbit or
  surface marker, no flag. The rule is: a rival leftover whose position is inside a launch
  area is not shown, and a rival flag planted inside one is not created. It applies to all
  four sites' pads and runways and to the alternate sites, in every game, and it is decided
  by the viewer's game from the recording's end position and the site table, so it does not
  rely on what the rival's game says. The owner still sees and uses their own vehicle in
  their own game (apart from the existing single-player rule below); the flight itself, its
  replay up to the moment it parks, and any milestone it reached are unaffected. A parked
  vehicle that later moves out of the area in a new flight is shown again from that flight
  on.

  A ship whose mission still goes on beside it is not parked yet (13.B, built 2026-12-27): when the pilot climbs
  out on the pad and walks about, the ship's own recording is cut ten seconds after its last event, and the ship
  vanished beside him. It stays in view until the last flight of the same mission is over that was under way then
  and that ends on the ground within 2.5 km of it, and an hour at most. A launch tower is not kept by the rocket
  that flew away. The viewer's game works it out; nothing about it is in the shared files.

  This extends a rule single player already has: a flight that ends parked on the KSC pad or
  runway start spot, or on a stock alternate site, is retired and never becomes a real vessel
  (`SpawnCollisionDetector.DecideLaunchSiteEndOfFlightRetirement`, 50 m circles: the KSC
  pad and the runway's start spot come from `LiveHomeSpaceCenter`, the other launch sites from
  `LaunchSiteExclusionZones`). The race rule is wider (whole runways, all four sites, flags) and applies
  to what is SHOWN. Both use one pure shape test over plain coordinates (a
  circle or a strip, longitude wrapped), each with its own areas: single player keeps its
  50 m circles, the race passes the site table (prerefactor P1). In a race save the
  single-player circles follow the moved home site, because they are read from the live space center
  (R2-05, flown at sites 1, 2 and 3 on 2026-12-23).

  While a rival's flight is being replayed its ghost is shown wherever it is, launch areas
  included: a launch has to start on a pad, and a ghost cannot block anything. The first
  draft also hid a ghost that stood still in a launch area for 60 seconds during a replay.
  That is dropped from the first build: a ghost blocks nothing, a flight ends when it is
  committed, and the rule had loopholes of its own (a slowly creeping rover). It stays as an
  option if play shows a need (13.B).
- **One map icon from the pad to the landing.** A rival's ship has one icon for its whole
  flight, launch and descent included, and a landed leftover keeps it, in the owner's name and
  color, on the flight map and in the Tracking Station: the same as the player's own ghosts
  (settled 2026-12-22 from the owner's ruling of 2026-11-15 that rival ghosts show "on the map
  and in the Tracking Station"). Inside an atmosphere a rival has the icon but no path line in
  the first build. The icon needs the flight's trajectory file, so it can appear a moment after
  the scene opens.
- **During a Mission Rewatch** rivals are drawn like the player's other missions: ghosts, icons
  and leftovers of the replayed date. The `[` and `]` keys step only through the rewatched
  mission and never land on a rival, Watch and Focus on one answer "Not available while
  rewatching", and Set As Target is hidden for the visit, as for every ghost there. Outside a
  rewatch rivals can be targeted as before.
- **Where rival ghosts show.** In flight, in map view and in the Tracking Station. The Space
  Center scene shows a rival's buildings and no rival ghost in the first build (owner,
  2026-11-15): that scene
  has its own playback code, separate from the flight scene's engine (15.6), and the sites
  are a quarter of the planet apart.
- **One broken flight costs only itself.** A rival's flight whose files or place cannot be worked out is missing
  from the view, the map or the list for a while, and tried again; every other rival's flight goes on, and so
  does the player's own.
- **Watching.** The Watch camera does not follow a rival ghost in the first build (owner
  answer, 13.A). The camera code identifies what it follows by its position in the player's
  own list, and the groundwork that changes that (prerefactor P3b) is deferred. A rival
  flight is seen on the map, in the Tracking Station and as a ghost nearby, while the local
  clock is inside it. A flight in the local past is seen the way the player's own past is:
  by rewinding to before it. Following a rival ghost with the Watch camera (a camera,
  nothing else) comes with P3b, and a viewer that replays any rival flight at any time,
  outside the local timeline, is a later addition (7.15, hardening).
- **Hiding.** The Space Race window has one show toggle per rival, for performance and for
  players who want a quiet sky. It hides that rival's ghosts, leftovers and flags alike.
  Until the window exists (phase R4), every rival is shown.
- **The filter buttons** (owner, 2027-01-01; R7-18). In map view and in the Tracking Station stock's
  filter bar ends with one button per rival, up to three, behind the CommNet button, in the order of
  the space centers. (Map view in flight has its CommNet button by the clock; there they follow the last type button.) It is a square in the rival's color; the hover is the name. It has no
  number, unlike stock's (owner, 2027-01-01: "can we hide the 1 2 3 numbers for the color filters?"). It works as stock's buttons do: a click takes the
  rival's icons, orbit lines and Tracking Station rows away or brings them back, a right click leaves
  that rival alone among the rivals, or brings all back. Only what the map shows changes: the ships
  themselves, what they left and their flags stay, which is what the toggle above is for. A rival
  that toggle hides has a grey button that says so. The choice is kept in the save (`local.cfg`, 6.1);
  in a Mission Rewatch it holds for the scene.
- **Stock's own filters** reach the rivals' ships too: "the regular filters should affect also the
  other players vessels - like hiding by type etc." (owner, 2027-01-01). A ship is on the map when
  the button of its type and the button of its player are on. The player's target stays, as in stock.
- **The Tracking Station list.** Rival objects with a map presence appear there the way own
  ghosts do, under the same filters, and follow the same toggle.

### 7.8 Milestones and the board

**A player's milestone table.** For each ladder milestone, every game date at which one of
the player's effective committed flights is on record as reaching it, earliest first, each
with that flight's recording id. Entries are keyed by the stock milestone id (`Mun/Landing`,
`ReachedSpace`), not by the ladder row, and the board maps each to its ladder row (7.9), so
a retuned ladder needs no new export. It is derived from data single player already keeps: the
ledger's milestone rows, which exist in all three game modes and which the once-ever walk
already credits to the earliest date. Nearly always that is one date. A second one exists
only after a rewind: stock records a milestone once, so a flight flown AFTER the date on
record reaches nothing new and adds no row, while a flight flown after a rewind to before
it, reaching the milestone at an earlier date, adds an earlier row; the walk then credits
the earlier one, and the later flight's row stays for as long as that flight is committed.
The date that counts for a player is the earliest of their dates that scores (the board,
below). The later row stays in the effective ledger after the earlier re-earn (the walk only
stops counting it as the one that pays), and the no-retakes rule of 7.11 reads it.
(Checked in the code by the review: milestone events are captured in every mode; the walk
credits the first in game-date order; after a rewind a milestone is open again until the
clock passes the committed row, so an earlier re-earn is recorded; rows follow their flight
through optimizer splits.)

**The replay is the proof.** A milestone entry counts only if the standing lists a flight
that covers its date: the recording it names, or another recording of the same tree, whose
game-date range (carried in the standing) contains the date within one second. The same-tree
allowance matters because a flight is cut into several recordings (at a staging, at an
atmosphere boundary, by a Re-Fly) and a milestone can fall on a boundary. An entry that fails
is shown as "unverified" and scores nothing. Notes from the review:

- **A fly-by needs no pilot, so there the orbit is the proof** (owner, 2026-12-26; built, R7-05). Stock reports
  the first fly-by of a body for every ship in the game, also while the player is in the Space Center or the
  Tracking Station or flies another ship. The ledger then names no flight, or the wrong one, and its date is the end of
  the time step stock saw it in, up to half an hour late at the highest warp. The ledger stays as it is. In a
  multiplayer save stock's call also tells which ship it was, and the race keeps that with the second the ship crossed the
  border (`RACE_FACTS`). The share books the fly-by to the ship's own flight that covers the date or, when there is
  none, to its last one before it, with the date that flight's last orbit gives. Every PC then checks from the shared file
  alone: the ship was left alone from the end of that flight to the date (its LEFTOVERS row: no later flight, dock, board or
  recovery), and by the elements in the row it crosses the body's border inwards within one second of the
  date. Everything else stays unverified: a ship that was never recorded, one that was touched before, an orbit that
  leads elsewhere, and a second body met on the way (only the orbit the flight ended on is followed). The recorded orbit may
  differ from the second stock saw by a minute and a thousandth of the way. The fly-by of a flown ship is dated by the
  crossing as well.
  - A dropped piece can cross first, also one that was never recorded (past the limit of recorded debris; stock's number
    of the launch, `mission` in the fact, tells its mission). The date is then that of a ship of its mission: by the orbit it was
    left on, else the piece's own date when the mission was being flown then (by a
    Re-Fly only when the ledger names it), else the moment a ship of the mission was
    flown in over the border later on. With none of these it is unverified.
  - A Re-Fly has the ship and the launch of the flight it replaces, but it is another way. Being flown at the old date it
    shows nothing: the date counts only when the new flight left the ship on an orbit that leads there. When the new flight gets
    there itself, stock reports that and the later date counts. A flight the optimizer cut or joined is still the same one.
  - While a shared mission is flown on, its rows are those of the newest standing, and the fly-by is not
    shared a second time without a flight.
- Stock completes the "return from" milestones when the vessel touches down on Kerbin
  (checked in the stock code: on the change to landed or splashed), not at recovery, so they
  fall inside the flight.
- A few Kerbin firsts are rows the ledger holds without naming a flight. For those the
  exporter names the flight whose range covers the date; if there is none the entry stays
  unverified (edge case 12). Once shared with one flight, such a date keeps that flight whatever is
  flown later, so that it never reads as a new date under "no retakes" (7.11).
- A milestone reached while the save was played without Parsek is taken over into the ledger
  when Parsek is back, but nobody recorded the flight. It stays unverified, 0 points, also when
  some other flight happens to cover the date (edge case 12). So does one reached in a flight that
  was then discarded: KSP paid it and the ledger keeps it, but the flight that could show it is gone.
- A Re-Fly never replaces the flight whose date the ledger credits (7.5). One that replaces
  a flight holding only a later repeat removes that repeat, and the earlier date stays: a
  Re-Fly tombstones only eligible rows of the superseded subtree, and never a row that
  names no flight.
- A milestone row tagged to a flight that is not among the effective recordings is dropped
  from the table, with a log line; it is never credited to a different flight.

A deeper check of the trajectory against the claim (on the Mun's surface and at rest, for a
landing) is a later hardening (open question 13.C.4).

**The board.** For every ladder milestone m and every player p, the date d(p, m) or nothing.
Only a date that scores can hold a first. **A date scores** when all of these hold, and this
one test is what the board, the "no retakes" rule (7.11), the final score (7.10) and the
window's hover (7.13) read:

- it is verified (above);
- no listed tool was used on its flight before it (any recording of its tree, 7.12); a
  flight recorded while the game's tech tree differed from the race content table carries
  such a mark from its start (7.2); in a test game, and only there, the test tooling is
  left out of this check (7.12);
- no save-wide mark of that game is at or before it: a debug action that adds science,
  funds or reputation or unlocks technology used outside a flight, or a tech node bought
  while the tree differed (7.2, 7.12);
- no part that does not count (7.2: one with changed values, or, in a game made before 2026-12-30, one outside its part sets)
  was on the path to the vessel that reached it at or before it (7.12);
- a docking was in orbit (7.9).

A date that fails the test is shown on the board with its mark and every reason in its
hover, at 0 points, and is skipped when the holder is decided: it takes no points and it
keeps none from the next player, and the player's own next date, if they have one, is read
instead. A date the player's game completed
from the debug menu, outside any flight, is not on the board at all (7.12). The first is the
earliest scoring date, compared to the exact second of game time (6.6), and its holder takes
the milestone's full points (owner, 2026-11-15). Being one second earlier is enough.

**The later places** (owner, 2026-12-26; R7-13). The other players who reached the milestone follow by the same rule, each with
their own earliest scoring date: 2nd gets 75%, 3rd 50% and 4th 25% of the row's points, each rounded to a whole
number, a half up (`RacePoints.OfPlace`: a row of 25 gives 25, 19, 13, 6). A player has one place in a row, and a later date
never costs the others anything: whoever takes a first moves the rest one place down.
Only players who reached it in the very same second are level, which is expected almost never. They stand at the same place and
share the points of the places they take, so two level firsts of a row of 24 get (24 + 18) / 2 = 21 each and the next player is 3rd.
That share is the one place a fraction can appear, so the smallest exact form does: the
board counts points in twelfths internally (at most four players can share a second, and 12
divides by 2, 3 and 4), so a share is a whole number of twelfths and "level on points" is exact.
The window shows totals to two decimals. A player's score is the sum
over the milestones they reached. "Holder" stays the word for who is 1st, and messages about a first that changes hands
are about 1st place only.

The board is recomputed from the applied standings at every sync and whenever the local
player's own table changes. Nothing about it is stored.

**Rows this install cannot fully read.** Two marks say what this install cannot do with a
row, and they mean different things for the score:

- A flight to a body this install does not have (7.6) is marked "cannot be watched here".
  Its date is still checked, because the check above reads only the standing, so the row
  scores like any other.
- A standing in a race format newer than this build reads (its `raceFormat`, 6.3) is
  marked "not checked here". Its rows count as the standing states them, and stay marked.
  This is the one case in which two machines can show different boards from the same
  files, and the mark is what tells the players so; updating the older build removes it.
  Recordings newer than this build, in a standing it can read, mark no row: the check reads
  only the standing, so those rows are checked as usual and only their ghosts wait (edge
  case 14).

**All dates are shown** (owner ruling 2026-11-14): a rival's milestone appears on the board
with its game date as soon as it is shared, even when that date is ahead of the local clock.
You always know what you have to beat. Together with joining later this means a late joiner
sees every date before flying anything; that is the ruling's intent, and the house rule of
7.11 is the answer for groups that do not want it.

**Messages.** When a sync brings another player's first date for a milestone, one on-screen message says so, with the day and
the place: "Bogdan: Mun landing, day 31 (2nd)" (owner, 2026-12-26; R7-10, built). When a sync changes the holder of a milestone
the local player held or now holds, one message says so ("Bogdan took Mun landing: day 30 beats your day 42",
"Mun landing is yours now: day 42"). One date is told once: if it does both, only the second message comes. A message about what
one player did is in that player's color (7.4); the others keep stock's. A date that gets no points is told when it gets some. More than two things at once become
one message for each player: "Bogdan: 5 milestones, 2 taken from you"; the
window has the detail. These are events that changed something, which is what a screen message
is for. Messages name a player in words; names are unique within a race (7.2), so a name
cannot be confused with another player's. When both dates fall on one game day, the message
gives the time of day to the second ("day 31, 2:14:05 beats your day 31, 3:01:44").

**Beaten while you were away.** What a rival took while the game was closed is told too. The save's
local race file remembers who held each first when the player was last told (`TOLD`, 6.1), the
first sync after a load is compared with that, and what changed is posted when the player enters
the Space Center or the Tracking Station: "Bogdan took Mun landing: ...", or, for more than two,
"Bogdan: 5 milestones while you were away, 2 taken from you". It is said once, and a date that is taken back and flown again is
no first time. The
load itself posts nothing, and neither does the very first sync of a newcomer. A first the
local player takes is announced only when a rival is involved (beaten, lost to, or tied
with in the very same second); one that no rival had reached posts nothing, and the window
shows it (owner, 2026-11-15; KSP itself says what the player reached). After the end date only final results are posted: the one
"The game has ended" message, and one message when a late standing changes a finished stage, with every stage that has another winner by it. The moment the end passes is said by itself (7.10).
Changes to the board of the present after the end show in the window and are not announced
(owner, 2026-11-15). While a later stage runs, the messages are those of a running game again (7.10).

### 7.9 The ladder

The ladder is a fixed table shipped with the mod (`ladderId`), so every machine scores alike.
It is built from the stock world-first progress milestones, keyed by the same stock ids
Parsek already records: a body's step is `Body/Step` (`Mun/Landing`, `Mun/Orbit`), the
returns are that body's `ReturnFromFlyBy`, `ReturnFromOrbit` and `ReturnFromSurface`, and
reaching space is the bare `ReachedSpace`, with no body. Those ids are stable and do not
depend on the game's language. A ladder row may unite two stock ids (a landing or a
splashdown); a standing's milestone entries keep the stock id and the board maps it to its
row (7.8).

**The points follow stock** (owner, 2026-12-26: "Exactly stock's proportions"; R7-04, built 2026-12-26).
One point per 1,000 funds that stock pays for the milestone in a Career game on Normal, rounded. Stock's formula (`ProgressUtilities.WorldFirstStandardReward`, 1.12.5, with the values of its
`Contracts.cfg`) gives at a body other than Kerbin: fly-by 20,000, orbit 19,200, landing 24,000, surface EVA or flag 9,600,
return from orbit 19,200, return from the surface 24,000 (36,000 with an atmosphere), each times 1 + 0.3 x (R - 1), where R is the
body's recovery value: Mun 2, Minmus 2.5, Duna, Ike and Eve 5, Gilly, Dres and Jool 6, Moho 7, the moons of Jool 8,
Eeloo 10. Careers flown by the harness were paid exactly that (Mun fly-by 26,000, orbit 24,960). Science cannot rank them: stock pays 2
for almost every one.

| Body | Fly-by | Orbit | Landing | EVA or flag | Return from orbit | Return from surface |
|---|---|---|---|---|---|---|
| Mun | 26 | 25 | 31 | 12 | 25 | 31 |
| Minmus | 29 | 28 | 35 | 14 | 28 | 35 |
| Duna, Eve | 44 | 42 | 53 | 21 | 42 | 79 |
| Ike | 44 | 42 | 53 | 21 | 42 | 53 |
| Gilly, Dres | 50 | 48 | 60 | 24 | 48 | 60 |
| Jool | 50 | 48 | - | - | 48 | - |
| Moho | 56 | 54 | 67 | 27 | 54 | 67 |
| Laythe | 62 | 60 | 74 | 30 | 60 | 112 |
| Vall, Tylo, Bop, Pol | 62 | 60 | 74 | 30 | 60 | 74 |
| Eeloo | 74 | 71 | 89 | 36 | 71 | 89 |

Kerbin: reaching space 16, orbit 24, and four rows that are new on the ladder: return from orbit 24, rendezvous 24, spacewalk 12,
docking 5. A docking counts in orbit only; stock's own node also takes one on the ground.

The table is written in `LadderStandard1` (93 rows, 4560 points; the extra entries below in `LadderAchievements`), so a mod that changes what stock pays changes no board.
It keeps the id `standard-1`: no player has a game with the points of before. From the release on, a change of points is a
new id beside the old table.

**The planets of a planet mod** (R7-17; it follows from the owner's rule of 2026-12-29 that a selected planet mod is used, and
he can change it until the release). A game made with a planet mod has the rows above for each planet and moon the mod adds, with the same
formula: a planet with R 10 gives what Eeloo gives. One without a ground has no landing, no EVA and no return from
the surface; one with air gives 36,000 funds' worth for that return. R is the creator's, from the game's table (7.2),
so everyone has the same points. They stand after the stock planets, outward from the sun, each planet before its moons. Another star has
none. The rows and points of KSP's own planets stay as they are, also when a mod moves them (Outer Planets Mod
makes Eeloo a moon of Sarnus: still 74 for a fly-by), and a planet that a mod removed keeps rows nobody can reach. There are
no extra entries for added planets. With Outer Planets Mod: 14 planets and moons more.

**Extra entries: achievements** (owner, 2026-12-28: "with points, but there are extra entries in the scoring table, don't
change the scoring system we already have"; R7-15, built 2026-12-28; flown green by RACE-54). The 93 rows above keep their points, and the places, the proof
and the marks of 7.8 hold for the new rows as for every other. 23 rows, 683 points, so a full table is 116 rows and 5243 points.
The owner chose the kinds; the exact rows and points below were filled in from his rule that points follow stock, and he can
change any of them until the release.

| Row | Points | Reached when |
|---|---|---|
| An anomaly on a world: Kerbin 5, Mun 17, Minmus 19, Eve, Duna and Ike 28, Gilly and Dres 32, Moho 36, Laythe, Vall, Tylo, Bop and Pol 40, Eeloo 47 | 472 | the player finds the first anomaly there, whichever it is |
| "Space center landing", "Runway landing", "Launch pad landing", at the own space center | 5 each | stock counts it: a landing there from flight, by a ship that has been in space. "Space center" is the grounds, such as beside the pad |
| Landed on both moons of Kerbin | 35 | the later of the two landings |
| Landed on all five moons of Jool | 74 | the last of the five |
| Flags on 5, 10 and all 14 worlds | 21, 30, 36 | the flag that makes the number; Kerbin does not count |

- **Points.** An anomaly is worth what stock's formula gives for a point of interest at that world, one point per 1,000 funds as
  above. Stock gives a free technology in place of funds for the green monoliths; the row is worth the same. The three landings bring
  no funds in stock and get what it pays for a stunt at Kerbin. Stock has nothing like the last two kinds: all moons is worth one more
  landing on the dearest of them, and the flags one more flag at Duna, at a moon of Jool and at Eeloo.
- **An anomaly keeps its secret.** The window, its hovers and the messages say "Mun anomaly" and "Ana: Mun anomaly, day 31 (1st)", to every
  player, never which one it was or where. Who is curious looks for the finder's flag or watches the flight. One row for a world, so
  a second anomaly there brings nothing and nothing tells whether two players found the same. The shared file
  holds stock's own id (`POIMunUFO`), as for every milestone, and no screen shows it.
- **Launch sites are no anomalies.** Seven of stock's points of interest are launch sites (the island and desert airfields,
  Woomerang and four more to be discovered) and count for nothing here.
- **No anomaly at the door.** Of the monoliths on Kerbin that are always in one place, the one two kilometres north of stock's launch pad does not count: only the
  player who has stock's own space center would have it there. No other stands within 10 km of any of the four.
- **The three landings are three places.** Stock looks for the word `KSC`, `Runway` or `LaunchPad` in the name of what the ship stands on.
  The grounds are named `KSC`, the first-level runway `Runway` and the first-level pad `LaunchPad` (flown, RACE-54 of 2026-12-28: they
  did not bring the space center landing). The second-level runway is `KSC_Runway_...`, so a landing there brings two.
- **An anomaly stands in the same place for everybody,** the green monoliths too, whose places stock draws anew for every save. Create and
  Join draw them from the game's own id, so the flag beside one leads the others to it.
- **A set is as good as its parts.** Only landings and flags that score by themselves count toward the moons and the flags, so one made with
  a cheat, or not proved, does not complete a set. A landing here is a landing or a splashdown, as in the table above.
- **Left out:** buzzing the tower, because stock looks for it at the place of its own space center, where only one of the four
  players lives; what the others cannot see, such as funds, reputation, contracts and technology (4.3); and what needs new data in
  the shared files, such as a single stage to orbit or a landing at a pole.

A docking's proof is a key of its own in the standing, `inOrbit` on its milestone (6.1): the docked ship starts a new
piece of the recording at that second, and the exporter writes the key when that piece began in orbit. The piece of two ships that docked while the player flew a third one has no start
situation of its own; there the snapshot it begins with says it (R7-14). A date without it, on
the ground or on a path that ends in the air, is on the board at 0 points and the hover says why. Stock completes the
node once in a career, so a player whose first docking was on the ground gets the row only by going back to before it.

- **Steps:** fly-by, orbit, landing, a kerbal on the surface (a surface EVA or a planted flag, whichever came first:
  one step), return from orbit and return from the surface at each body, and the six rows near Kerbin. The Sun is not
  on the ladder.
- **Left out:** the stock altitude, speed, distance and depth records (continuous values that
  reward grinding); first launch (everyone has it in the first minute);
  and, by choice, a landing, splashdown or surface return on Jool and every step at the Sun,
  although stock defines landing, splashdown and the returns for every body.

Points the review raised, for the play test to settle rather than this document:

- **Flybys are cheap in bulk.** One tour of the Jool system collects five moon flybys: 310 points
  for one flight, about what every step at the Mun and Minmus gives together; the play test decides whether flybys of
  moons count less.
- **Water.** On a body with seas (Laythe, Eve) stock has a separate splashdown step. The
  ladder counts "landing or splashdown, whichever came first" as the landing.
- **Crewed or not.** Stock world firsts do not ask whether a kerbal was aboard, and neither
  does this ladder. A group that wants "a kerbal on the Mun" has the kerbal-on-the-surface
  step, which needs one.

The ladder is the same in all three modes. In Sandbox every part is available on day 1, so a
Sandbox race is about flying and planning; in Science and Career it is also about building the
science to unlock the parts early. Science is the expected default (it has the tech race
without the money). In Sandbox the first days decide a lot, because nothing gates the
flights; the setup dialog says so next to the mode.

### 7.10 The end date

A race may have a real-time end date, a real-world date and time the creator sets or leaves
empty (owner, 2026-11-15). When it has passed, the board is final: for each player
it counts their last complete standing stamped before the end date, which is the one with the
highest share number among those with an earlier stamp (6.5; a standing whose payload is not
all in the folder never counts, 6.3). The Space Race window names who leads (the winner once that is final, "Stages")
and shows the final score. Players level on total points are joint winners; there is no
tiebreak step (owner, 2026-11-15). Everyone
can keep playing and sharing; later standings still drive ghosts. A milestone reads "after the
end" when it first appears in a share with a higher number than the player's counting one, so a
wrong clock on one evening never puts that word on a milestone that counts.
A player with no standing stamped before the end (one who joined after it, 7.2) is not on
the final score.

- **The final score is a function of the files.** It is computed from the standings in the
  folder (each player's exporter keeps their last pre-end standing for good, and its payload,
  6.3), not from when a file happened to arrive on one machine. Every machine that has the
  files, and a build that reads all of them (7.8), shows the same final score.
- **Holding back is legal** (owner ruling 2026-11-14). A player may fly in private and
  share at the last hour; the race has no referee to say when a flight "should" have been
  shared. What a player risks by holding back is the sync itself: a standing that is not in
  the folder cannot count.
- **The clock is the writer's own,** but for a clock set back after the end ("A clock set back", below). A standing stamped before the end that a machine first sees
  more than 1 hour after the end date (a tunable constant) is marked "arrived late" on every
  machine that saw it late (7.12). The hour is for a sync that is slow: a share of the last evening
  gets no mark. "First saw" is the earliest time the machine saw the date in any share of that player from
  before the end. A machine that joined later, or that lost its copy, says nothing about what it saw then.
  A late share still counts, so a result can still change after the end date, when such a file arrives. Among friends a wrong clock is visible and talked about; a
  group that wants more gets it from the hardening steps of 7.15.
- **Said once.** "The game has ended" is posted once for the end date, not once per session: a
  game started a week later says nothing again, because the local race file remembers the
  result that was told. Every player sees the end date in their own local
  time; the file holds UTC.
- **One hour before, and when it passes** (owner, 2026-12-28). In every scene, also in a flight, one stock screen
  message comes a real hour before the end, with the time that is left and the hour of day: "This game ends in 1 hour, at 21:00.
  Only what you have finished by then counts". Who opens the game inside that hour reads it then. When the end passes, a player in a
  flight reads "Time is up: the end date of this game has passed. The next sync shows the result". Elsewhere the look at the
  shared folder shows it within a minute, so there "The game has ended" is that message, and "Time is up" comes only
  when no result is there after 90 seconds. Who opens the game after its end reads the result alone. The end is a real date: warp, rewind
  and loads do not move it. `local.cfg` keeps for which end each was said (`endSoonTold`, `endPassedTold`, 6.1), so a
  load says nothing twice, and another end date has its own two messages.
- **No end date:** the race simply continues, and the board always shows the present.

**Stages** (owner, 2026-12-28; R7-16). After an end the players can go on for points with a new end date. "Finished" below means that the flight was
landed and merged: a flight landed at 19:50 and merged at 20:05 counts after an end at 20:00. In player words:

1. *Who leads, and who won.* At the end the game says who leads: "So far Ana leads with 122 points. Bogdan has not synced since the end." The winner is
   final once **everybody has synced** since the end, or when **the next stage starts**, whichever comes first. At a later end only the players who chose
   that stage or synced while it ran are waited for, so one who left long ago holds up nobody. Nor does one who pressed "Stop here". Nobody is declared the winner
   either while a share that counts there or counted at an end before it is still on its way: what was gained is not known then.
2. *Two players start a stage.* Whoever chooses another stage proposes its end, from 7 days to half a year ahead; the buttons `1 week`, `1 month` and `3 months` fill one in. The others see that when they sync.
   The stage starts as soon as a second player chooses it too: with one click, for the date that was proposed. Both have synced after the end by
   then, since a choice travels in a share. A choice stays open without a limit, and its player can change the date or take it back until the stage
   starts. A stage that runs holds for everybody and never changes its end. A game without an end date has no stages.
3. *Who wins.* The first stage is won as above, by the most points. A later one is won by the most points **gained in it**: for each milestone,
   the points of the player's place at the end of the stage less what they had for it at its start, never below 0. So everybody
   starts a stage at 0, and nobody loses points in it for what a rival retakes. Players level are joint winners. With no
   points gained by anybody there is no winner.
4. *The whole game.* The points of all milestones go on adding up beside it, and the leader is named wherever the winners of stages are.
5. *A finished stage.* What a player finished before the end counts for that stage, whenever it arrives, also when the next stage or the one after it is
   running. If that gives a stage another winner, its line in the history changes and one message tells everybody; it is no gain in
   the stage in which it arrived. A player syncs after every mission, so this is one mission's worth of points. What is finished between the end and the start
   of the next stage counts for the next one. Nothing else changes a finished stage.
6. *Milestones* stay with who holds them and can be retaken; with "no retakes" what a game had seen blocks in every later stage too.
7. *Everybody is in it.* The two who chose start the stage for the whole game. Who was away, chose to play on without points, or stopped can play in
   it at any time, from 0 points like the others. Joining stays open too: a newcomer is not in the stages that are over.

How every PC gets the same result from the files alone (principle 4):

- **Each player names their own counting share.** The first sync after an end always writes a standing, also with nothing new in it, and
  `COUNTS` in it names the writer's last standing stamped before that end, by number and proof. Only the writer is sure to have all of its own standings; a
  rival's folder can be missing one that is still under way. When that first standing is itself stamped before the end, because what
  is new in it was seen before (7.5), it is the one that counts and has no `COUNTS`; a second one, stamped now, follows at once and
  names it. Every later standing works it out anew, until the writer knows of an extension from that end. A game whose clock reads a time before the
  end again leaves it out, so an evening with a fast clock promises nothing.
- **A choice is a row in the player's newest share** (`NEXT`): the end it follows and the end it proposes. One that follows another end than the last
  is void, so an old one starts nothing.
- **The start is a row too** (`STAGES`). A game writes it when its own player has chosen another stage and the newest share of another player has a
  choice for the same end: at the click for the second player, or at the next sync when both chose before they heard of each other. The new end is the earliest
  of the proposed ones that is still 7 days ahead. With none left the choices stay, and the next one who chooses sets a new date, which
  then starts the stage at once. Every game that applies the row repeats it in its own shares, so it does not leave the race when a player starts over or stops.
  Ends are read from shares only.
- **What counts for a finished stage.** For each player their own word: the first share that carries an extension takes their own COUNTED entry from their
  own COUNTS, or from their own last standing before that end, and every later one repeats that entry, whatever a clock says by then. So who was away while the
  next stage started corrects the result with their first share. While a player has not spoken, what the others wrote for them counts: the last
  standing stamped before the end that they had here. A standing that is named but still under way fills in when it arrives. The current end goes by the same word: the
  standing that a player's newest COUNTS name counts, also when a later one from before the end is there, which only a second computer writing in their name leaves (7.15). A player without an entry is not in that result.
- **Two at once.** Two pairs can start a stage before they hear of each other, or one pair twice. It is still one stage, and the **earlier** of the
  new ends holds for everybody (the same end set twice is shown as made by the player with the lower id). Where the others' COUNTED entries for a player who has not
  spoken differ, the one with the **lower** number counts, and an entry counts before none. (One number with two proofs is a changed file, 7.15; the smaller proof counts.)
- **Out of touch.** One player alone starts nothing, so somebody whose folder does not sync cannot lead a game of their own away from the others. Two pairs who are
  out of touch for a whole stage can: when they meet, an end that was gone on from holds before one that was not, then the earlier one.
- **A clock set back** (2026-12-29; owner's rule that a finished stage changes only by what was flown before its end). A share made after the end on a
  PC whose clock reads a time before it would count as finished before the end. The rule: **when your own newest share and a rival's newest are both
  dated later than your PC's clock shows, and one of them after the end, your clock is slow, and the game goes by the later date.** Example: the game
  ended on 31 January, and Bogdan and Ana synced in February. On 20 February Bogdan's PC says 20 January. What he flies now is dated like the later of the two
  shares, so it counts after the end, the window says the game has ended, and a next stage gets an end that is far enough away.
  - *Later* is more than 5 minutes, as in 6.5; for a rival's date from before the end more than a day, because many clocks are off by hours. One date alone
    changes nothing, and neither do those of two rivals: that is what a clock that ran fast looks like.
  - A share that was dated this way says so and names the date of the player's newest share that was dated by the clock (`lastByClock`, 6.1). Only dates from a clock are signs, for a rival and for
    the player. So two PCs that both ran fast for an evening do not hold each other in February, and once the clock has passed the player's own last date the rule is over.
  - While the PC's clock reads a time before the player's own newest share and the end is still to come by it, nothing goes out until the rivals' newest shares were read, once
    since the clock went back and once in each loading of the save. Without the shared folder it waits for the folder, or for the clock to pass that date or the end. What waited was flown without the news of
    that look, and its share says so ("no retakes", 7.11).
  - Everybody else goes by the date in the file, so all PCs show the same result. No message. How long something lies in the folder still goes by the plain clock.
- **Known limits of it.**
  - As without the rule: the player's own newest share, or every rival's that was read, is older than what the slow clock shows, or a rival's from before the end is less than a day later;
    all of them are from before the end; two slow clocks at once; the player's own newest share does not read.
  - A clock that stays slow comes past the player's own last date by the clock. From then on it is taken for right, as it is after one slow evening, and the next sync dates the player's
    flights before the end again, also those that an earlier share had dated after it.
  - New with it, and only for a player whose own clock showed a later date than now at an earlier share: when a rival's clock ran fast too, one of the two past the end, what the player shares
    is dated after the end until that rival has synced with a right clock or the player's clock has passed that earlier date, whichever is first; and when the
    shared folder is away from then until after the end, what was flown meanwhile is dated when the folder is back.
  - "No retakes": a player who leaves the Space Center in the middle of such a first look and flies again shares both flights as flown with what that look had read.
  - Once a player's game knows of the next stage its word for the old one stands, whatever a clock says.
- **One chain.** So the ends make one line, each stage starts where the one before it ended, and at most one stage runs.

**The dialog at the end of a stage** (owner, 2026-12-28). At the Space Center, once for each end, when the rivals were looked at for
the first time after it, a stock popup in the look of the setup dialog takes the place of the message "The game has ended". Who is flying
gets the message and finds the dialog on coming home. It does not come over another dialog, in a Mission Rewatch, or when
the next stage is known already. Who has another window open then, as KSP's welcome window in a new career, gets the message first
and the dialog when that window is closed.

> **The game has ended.** So far Ana leads with 122 points. Bogdan 69, Carol 31.
> Carol has not synced since the end, so this can still change.
>
> - **Play another stage:** "You choose its end date. It starts when one more player chooses it too, and everybody starts at 0 points."
> - **Play on without points:** "As before, with your rivals. If two players start another stage later, you are in it, with what you flew since the end."
> - **Stop here:** "Saves the game and goes to the main menu. You keep your points and can come back at any time."

When a rival has chosen already, the text goes on "Ana wants to play another stage, until 28 Feb 2027, 20:00." and the first button reads:

> - **Play another stage:** "Starts it now for everybody, until 28 Feb 2027, 20:00. Everybody starts at 0 points."

When only the player has, it goes on "You chose another stage, until 28 Feb 2027, 20:00. It starts when one more player chooses it too."; the first button "Changes the end
date you proposed." and the second begins "Takes back your choice."

When everybody has synced the first line is "Ana wins with 122 points. Bogdan 69, Carol 31." and nobody is named below it. From the second stage on it names the leader or
winner of the stage with the points gained in it, then "Whole game: Ana leads with 191 points." The first button leads to a page with the date, filled in 4 weeks
ahead, except when a rival's date only has to be accepted. When the date a rival chose is less than 7 days away by now, the text says that it has to be a new one, and the
stage starts at once with the one the player sets. The button is greyed only until the player's own last share is out:
"What you flew has to be synced first."

- **A choice is only the player's own,** and can be made anew: "What next..." beside the winner's line in the Space Race window opens
  the dialog again while no stage runs. Closing the dialog changes nothing. When a stage starts, everybody is in it.
- **Without points** is what the race does after an end today: flights, rivals' ghosts and milestones go on and nothing new is
  announced. When a stage starts, what was reached since the end gets its places and points and is told in one line for each player.
- **Stop here** writes one more standing, with `stopped` in it (6.1). Seat, points, stations and flags stay (7.2). Opening the save again and
  syncing writes one without it. The game goes to the main menu when that standing
  lies in the shared folder, or at once if the folder cannot be reached. A choice for another stage goes with it.
- **Messages,** each once. They stand in the place of the dialog for who is flying:
  - At the end "The game has ended: so far Ana leads", later "Stage 2 has ended: so far you lead"; with everybody synced already "The game has ended: Ana wins".
  - When the last one has synced "Everybody has synced: Ana wins".
  - "Ana wants to play another stage, until 28 Feb 2027, 20:00. To join in: What next... in the Space Race window" in Ana's color.
  - When the stage starts "The next stage has started and ends on 28 Feb 2027, 20:00", and "Ana won stage 1" for who was not told a final winner before.
  - When a late share changes who won "A late share changed stage 1: Carol wins it now", one message with every stage it changed; before the next stage
    "A late share changed the final score: ...".

**What was weighed** (`docs/dev/plans/multiplayer/r7-owner-review.md`, R7-16, has the numbers). With points that go on adding up the winner of the first
stage wins the second far more often than chance. With points gained in the stage that is close to chance, and a late joiner can win. The price is that ships kept
just before their arrival over an end help in the next stage. No rule on dates can tell them from flights honestly under way, and holding back
is legal; it can win a stage but never the whole game, whose leader is therefore shown.

### 7.11 House rule: no retakes

The owner's optional rule: "first to get there wins, no one-upping". It is the creator's
choice at creation and off by default; normally a first can be retaken by reaching it at an
earlier game date, and one second earlier is enough (owner, 2026-11-15; 6.6). Under the
rule, a flight your game had seen blocks you however much earlier you fly. It is the answer
for groups that dislike a seen date being beaten by one second. Create says under the switch what it does as it is
set, and Join says the same where the rule is on (owner, 2026-12-29): off, "Once your rival hits a milestone or achievement first, rewinding and
flying earlier can take back first place! This allows players who joined later to compete."; on, "Once your rival hits
a milestone or achievement first, it is theirs! Rewinding and flying earlier cannot take back first place. Players who join later can only be first
where nobody has been yet." With no server and no
trusted clock, the rule is
stated so that every machine computes it from the files alone, without any real-time stamp:

**You cannot take a first you already knew about.** Each standing records, in its SEEN block,
the highest standing of each rival its writer's game had applied before writing it, and each
milestone entry records the standing in which that date first appeared (`since`). A player's
date for a milestone is **blocked by a rival** when a scoring entry of that rival for that
milestone (any of them, if the rival lists two, 7.8) had already been seen by the player's game
when the player's date first appeared. Under this rule the holder is the earliest date that is
not blocked. A blocked date still earns a later place (7.8): it stands behind every rival whose scoring date its player's game had seen,
however early it is, also behind one who is blocked too, so flying a milestone after the others is worth 2nd, 3rd or 4th place here too. With nobody else left who may be
1st, the places begin at 2nd. Two players who each reached the Mun before seeing the other's claim compare by
game date as usual, to the second; once a player's game has seen a rival's Mun landing,
flying an earlier one no longer takes it.

Details the reviews asked for:

- **Improving your own date never hurts you.** If a player held a date before seeing the
  rival's and later flies an even earlier one, the earlier one is "seen" and does not count,
  but the first one keeps counting for as long as its flight is still shared. The exporter
  lists both.
- **A block lasts only while the rival's claim stands.** If the rival's flight leaves the
  race (they loaded an older save), their claim is gone and the milestone is open again for
  everyone who had seen it.
- **Only a date that scores can block.** A rival's date that fails the test of 7.8 (unverified,
  tool-marked, after a save-wide mark, or reached with a part outside the counted sets or with
  changed values) holds nothing, so having seen it blocks nobody. "Scores" here means the test of
  7.8 alone: any real, clean rival flight your game had seen blocks you, even one that itself won
  nothing because it was "seen first" under this rule (owner, 2026-11-15). So the rule never depends
  on a chain of other players' receipts and cannot loop on edited files. A date that becomes a
  scoring date later blocks from the standing its entry names as `since`. The standings kept for
  good cannot say in which standing it first scored; the two differ only when a flight added later
  covers an older unverified date, which the exporter does not produce.
- **A missing `since` standing blocks nothing.** If the standing a player's entry names as
  `since` is neither applied nor kept, the receipts it carried cannot be read: the date is
  not blocked, and its cell is marked "history incomplete". The rival's folder keeps those
  standings for good (6.3), and in a race with this rule a PC that never had one fetches it, so a
  player on a new PC has the board that the others have. They are asked for all at once, after the
  newest one is in. The board and a newcomer's first share do not wait for them; a message that a
  first changed hands does, so none is told that such a standing takes back a moment later.
- **A dropped first can be lost for good.** A player who held a first, brings back an older save
  from before its flight (no longer with F9 or Load, 7.16; a backup still can) and flies it again
  has, by then, seen the rivals' claims. That is the rule working; the message after such a load
  (7.5) says a first left the race.
- **It is an honor rule with evidence, not a lock.** A player who never lets their game sync
  never "sees" anything. What the files give is evidence: every standing says what its writer
  had seen, the others hold receipts, and a group can read from the window who had seen what
  when a date appeared. The window shows a blocked date as "seen first" with the standing
  that proves it.
- A late joiner has seen everything already shared, so they can only take firsts nobody has
  reached yet, and later places in the rest; the Join dialog says so before they commit. A recorded opponent (15.10) sees
  nothing and blocks nobody.

The standings that answer "when did this date first appear" are the ones the exporter keeps
for good (6.3), so the rule is computed from the local copy even when the folder is offline.

### 7.12 Disclosure

Each standing carries facts that are shown next to the player's name in the Space Race window
when they differ from the race's:

- **Mods:** the list of loaded plugins with their versions. Other gameplay mods than the game's (7.2) are named as
  the reason why the player is not scoring; what else shows here is another version, or a mod that
  changes no flight or that Parsek does not know.
- **Difficulty:** a player may change their own difficulty settings mid-game, and nothing is
  blocked (owner, 2026-11-15), apart from the options a race holds: stock's "allow other launch
  sites" (7.3) and the progression settings below. The standing carries the save's difficulty
  settings (`DIFFICULTY` in `DISCLOSURE`, 6.1). "other settings" stands under the player's name in the window
  when a value is not the manifest's (7.13), and the name's hover names the settings, and the mods that are not in
  the manifest's list in that version; what does not fit is a count. "The difficulty settings" are an explicit, ordered
  list of STOCK difficulty settings only, named field by field, every one a gameplay setting of the
  stock difficulty panel: the eleven fields of stock's difficulty block
  (`GameParameters.DifficultyParams`); three switches of `GameParameters.FlightParams` that the
  same panel shows (reverting a flight to the launch, reverting it to the editor, and quickloading:
  `CanRestart`, `CanLeaveToEditor`, `CanQuickLoad`; the last stays the player's own choice, and 7.16 holds
  whatever it says); the nine career values of
  `GameParameters.CareerParams` (starting funds, science and reputation, the five gain and loss
  multipliers, and the reputation lost for a declined contract); thirteen settings of stock's
  Advanced section (`GameParameters.AdvancedParams`: negative funds, the G-force and pressure
  limits, kerbal experience and immediate level-up, part upgrades, building impact damage and the
  rest; its two Mission-only settings are left out, since a race is never a Mission game); and the
  seven CommNet settings (`CommNet.CommNetParams`: require signal for control, plasma blackout,
  range and DSN modifiers, the two occlusion multipliers, extra ground stations). That is
  forty-three settings. Never the whole `GameParameters` node: a `CustomParameterNode` is included
  only when it is one of those two stock types, named by exact type, never Parsek's own settings
  and never another mod's, so changing one of those never marks a player and never leaves the save.
  **The progression settings are locked** (owner, 2026-11-15): nine of the forty-three, the ones
  that change how fast a player earns and spends their way up the tree, keep the values the race
  was created with. They are the three reward multipliers of `CareerParams`
  (`ScienceGainMultiplier`, `FundsGainMultiplier`, `RepGainMultiplier`), the entry purchase bypass
  and resource abundance of `DifficultyParams` (`BypassEntryPurchaseAfterResearch`,
  `ResourceAbundance`), the two part upgrade switches of `AdvancedParams` (`PartUpgradesInSandbox`,
  `PartUpgradesInCareer`) and its two kerbal experience settings (`EnableKerbalExperience`,
  `ImmediateLevelUp`). They are held the way "allow other launch sites" is (7.3): set back to the
  race's values at every load and when the stock difficulty window closes, greyed in that window
  with the reason (the stock-control annotation exception), and, if one is found changed when the
  window closes, set back with one screen message that says why. Three of the nine (the entry
  purchase bypass, resource abundance, kerbal experience) have a control in stock's new game window
  only, so there is nothing to grey for them in a running game. The other
  thirty-four stay free and are shown as other settings, apart from "allow other launch sites", which is
  held the same way in a race created without the shared launch sites (7.3). The starting funds,
  science and reputation act only when a save is created, so they need no lock.
- **The debris limit is held** (owner, 2026-12-26). It is no difficulty setting: "Max Persistent
  Debris" belongs to the KSP install (`GameSettings.MAX_VESSELS_BUDGET`, 250 in a new one), and each
  player can raise it or turn it off. In a race save it is at most 100, for everybody, so that a long
  game does not slow down under dropped stages; a player's own lower number stays. What the number
  means is stock's: it counts every vessel of the save, ships, flags and asteroids too, and while there are more, each save drops
  the oldest vessels of type Debris and no other. A stage dropped a moment ago is therefore the last to go. Everything with a
  command part or a crew cabin, a flag, a kerbal and a contract's vessel is no debris; a station
  module without either can be, and the player keeps it by giving it another type in stock's rename
  window. A vessel left out of a save is gone when that save is next loaded; its recording stays and
  replays as before. Map ghosts do not count, the rivals' neither. The limit is applied only while
  stock builds the save (`RaceDebrisLimit`, `FlightStateGhostBudgetPatch`), so the player's setting is
  never changed and their single-player games keep it, and it holds while Parsek is off. The players'
  boards and skies cannot differ by it: debris is not shared as a leftover (7.7), so each player only
  ever has their own. Nothing says it on screen.
  Fly and Switch-To still reach the vessel they were asked for. Stock saves, then names the vessel by its
  place in the live list, where the debris it has just left out of that save still counts, and so lands in
  a later vessel; it does that at its own 250 too. In a race save the place is looked up in the saved list
  (`RaceVesselFocusPatch`). A debris piece the player flies, or asks to fly, is never the one left out.
- **Cheat and debug tools, per flight.** Each recording entry of a standing says whether a
  tool from a fixed list was on or was used while that flight was recorded. The list is
  explicit, because "a cheat" is not one switch:
  (Since 2026-12-26 Parsek refuses these tools in a race save, "Blocked in a multiplayer game" below, but for those that
  add funds or science. The marks stay for what Parsek cannot refuse, such as another mod
  that does the same behind its back, and for the test games.)
  - the stock cheat options (`CheatOptions`): infinite propellant and electricity, no crash
    damage, unbreakable joints, ignore heat, ignore the EVA construction mass limit, ignore
    kerbal inventory limits, ignore the agency mindset on contracts, set position by middle
    click, and the like;
  - the debug widgets. Hack gravity (the `HackGravity` widget) is not a cheat option, and
    Parsek refuses its switch in every game it runs in (owner, 2026-12-07), so a refused click
    marks nothing; a gravity another mod changed still marks;
  - the stock debug actions that move a vessel (set orbit, set position, rendezvous), when they
    reach a flight on the timeline: the stock buttons are refused (below), so
    what is left is another mod calling the action directly; in Science and Career, the ones that
    add science, funds or reputation or unlock technology or progress (max tech, max facilities,
    max experience, repair, the console's funds, science and reputation sets); and the debug menu's
    Physics, Difficulty, Kerbal and contract screens, the heat switch of its Resources screen,
    comets and the object thrower. Spike S9 (2026-12-23) saw them once per press and nothing in
    ordinary play. Two exceptions: the comet tools could not be pressed, and the Difficulty screen is
    seen by looking once a second, which counts as observed (the lead, 2026-12-23); the same setting
    changed in stock's own settings window is a difficulty difference, not a tool. What a mod cannot
    see is listed below;
  - Parsek's own test tooling (the in-game test runner, the automation command seam, the
    autorun hook), the "test-tools mark". It is kept twice:
    - *On the save:* a race save in which any of it ran says so for good. The fact is kept
      on the race scenario node and exported as `testTooling` in the standing's
      `DISCLOSURE`, shown next to the player's name. The seam marks the save when it is
      armed and the runner and the autorun hook when they run, so no single command has to.
    - *On each flight,* like every tool of this list (a `TOOL` child of the recording's
      entry, with its first-use date). The seam is armed when the game starts with the
      automation switch set and stays armed until the game quits, so in such a game every
      recording carries the mark from its start: a recording started while the seam is
      armed carries it from its first second. In a game started without the switch, a
      recording carries it from the game date the in-game test runner or the autorun hook
      first ran while that flight was recorded, and a flight recorded with none of them
      running carries nothing, even in a save whose `testTooling` is set.
    - *Injected recordings* are written by a script before the game starts, so Parsek
      cannot see them: nothing injects into a race save, and the injector either stamps the
      mark or refuses a race save.
    So every flight the harness flies carries the test-tools mark: in a normal game it
    scores 0, like any tool-marked flight; in a test game (below) the mark alone does not
    stop it from scoring.
  - the debug actions that add science, funds or reputation, unlock technology, or max the
    facilities or the crew's experience (the lead, 2026-12-23), used while no flight is being recorded (in the Space Center, the Tracking Station or the
    editor): such a use marks the whole SAVE from that game date, like the test tooling
    mark but dated. Every milestone at or after it fails the test of 7.8, whatever flight
    reached it. The standing lists each use as a `SAVE_MARK` row of its `DISCLOSURE`
    block, the same row a tech node bought under a different tree writes (7.2). A mod sees all
    of these actions (spike S9). They are told by the debug button, not by the technology
    unlocked: the Mission Builder unlocks it through the same stock call;
  - a tech tree that differs from the race content table, in a race that allows play
    without scoring (7.2): every recording made while it differs carries it like a tool
    used from the recording's start;
  - physics settings, or a planet, that differ from the table (7.2): the same, each named by itself. No
    save mark comes of them.
  Not on the list, because they change nothing a rival could not also do: part clipping,
  non-strict part attachment, the biome overlay, and the debug menu's pause on unpack, which only
  pauses the game.
  A flight flown with a listed tool **does not score** (owner ruling 2026-11-14): its
  milestones are shown on the board, marked, and count for nothing. A flight is cut into
  several recordings, so the mark follows the flight, not the cut. Each recording keeps,
  per listed tool, the game date the tool was first on or used; its standing entry carries
  one `TOOL` child per tool with that date, and the earliest of them is the recording's
  tools-from date. A milestone date is marked when any recording of its tree has a
  tools-from date at or before it. So every milestone the flight reaches after a tool was
  first used is marked and does not score, also after the tool is switched off, because a
  tool's effect lasts (owner, 2026-11-15). A tool first used after the date, in the same
  recording or a later one, does not reach back.
  To score such a milestone the player has to reach it again without the tool at an EARLIER
  game date, after a rewind to before the marked flight, or in a save loaded from before
  it. A clean flight flown after the marked one adds no date, because stock records a
  milestone only once (7.8). Using a tool on the way to a first is therefore expensive, and
  the mark on the flight says so as soon as the flight is merged.

  **Blocked in a multiplayer game** (owner, 2026-12-26: "we need to block these in multiplayer games, they're game
  breaking"; R7-03, built). In a save with the race mark, Parsek on or off:
  - *Switched off at every scene,* with one message when something was on: every `CheatOptions` switch but the four free
    ones below, the armed object thrower, and the switch that stops drills and converters from heating.
  - *Refused at the click,* with one message, the control showing what it was: those switches; the buttons for
    reputation, technology, facilities, experience and progress, and the console's commands for them;
    the contract tools; create a kerbal and the kerbal material page; the comet tools; the sliders and switches of the
    Physics pages. Hack gravity is refused in every Parsek game already.
  - *Free:* clipping parts and the free part angles in the editor, the biome view, the pause at unpacking, everything that only
    shows something, and the Difficulty page, whose settings stock's own window has too (they are disclosed, and the
    progression ones are held).
  - *Allowed, at a price* (owner, 2026-12-29): the buttons and console commands that change funds or science. The player's
    scoring ends at that date: what he scored before it stays, nothing dated after it scores, and his column says
    "not scoring" (7.13). One message tells him, with the first such cheat: "You changed your funds with a cheat.
    From now on you do not score in this game." After a rewind to before it he scores again, until its date comes
    back ("The mark travels with the cheat", below). In a save Parsek is off in after a failed load nothing would
    note the cheat, so there these are refused with the rest, and so is a console command with "NaN" or "Infinity" for an amount.
  - *No teleports* (owner, 2026-12-29): set orbit, set position, rendezvous and `/rendezvous` are refused in every multiplayer
    game: "Teleporting is off in multiplayer games. Try it in a single-player sandbox game." A ship is tried out
    there, where cheats cost nothing.
  - *Not blocked:* a test game of the harness, but for the teleports of the debug menu, which its tools do not use.
  - What was switched off stays off, also in a single-player save opened afterwards, where the debug menu switches it on
    again. A physics value changed before the load is not put back; the content check compares it (7.2).

  **Practice is for single player** (owner, 2026-12-29; until then teleport test mode was allowed in a race). The
  single-player teleport test mode is unchanged, and a refused teleport leaves no mark.

  **The mark travels with the cheat** (settled 2026-12-22 from two owner rulings: a cheat belongs
  to its moment and survives a rewind, and everything after the tool is marked). Cheat funds
  in on day 10 and rewind to day 5: a first on day 6 scores, because the money is not there yet;
  from day 10 the money is back, and so is the mark. A save loaded from before the cheat has
  neither. So for funds, science and reputation the mark is read from the ledger row the cheat
  itself left, never from a list beside it.

  Two rules of the capture. A tool first used in a stretch that is cut off a recording (a quickload
  to before it, the uneventful end Parsek trims from a landed or orbiting flight) goes with that
  stretch; money cheated in is still marked by its ledger row. A teleport marks a flight only when it
  moved the vessel being recorded.

  Little of this is stored today. Single player keeps a cheat currency change as a ledger row and
  detects a changed gravity and a cheat teleport with log lines only. The per-flight fact is new
  capture in base Parsek, kept on the recording so it follows optimizer splits and merges (addition
  A3 of 15.11).
- **Parts that do not count, per flight** (owner, 2026-11-15 and 2026-12-30). A milestone date does
  not score when a part that does not count (7.2) was on the path to the
  vessel that reached it, at or before its second: one whose gameplay values differ from the race content table (7.2;
  the hover says "changed values"), or, in a game made before 2026-12-30, one outside its part sets. Every other part counts,
  those of the expansions, of ReStock+ and of the game's gameplay mods like the base game's. A flight recorded with other
  gameplay mods installed does not score as a whole (7.2). A flight with such a part is shown, marked, at 0 points. The path
  is the vessel's own history (the designer's reading of "carries", 13.B):
  - the recording the milestone entry names, the recordings before it in its chain, and its
    ancestors through every split up to the launch;
  - at a dock or a boarding, the merged vessel's own recording counts every part it holds from the
    moment of the merge; the walk goes on up the vessel that continues through the merge (told apart
    by its launch identity: the launch guid, the craft's persistent id only where a guid is unknown,
    since two vessels built from one craft file share that id), not up the partner it absorbed, so a
    station holding a mod part marks a flight from the dock on, and the station's own launch never
    reaches back;
  - a part an engineer attaches counts from the attach event, and stowed cargo (a part in
    an inventory) from the first recording whose ghost snapshot shows it;
  - an unrelated sibling vessel of the same launch is not on the path and marks nothing. (The tool
    mark keeps its own, tree-wide reach, as ruled.)
  Parts left standing on the ground at liftoff, those carrying stock's launch clamp module, never
  count against a flight (`LaunchClamp`). Part names are compared in the game's runtime form (dots,
  not underscores), with the snapshot's numeric suffix removed, the way the ghost builder reads
  them. In a game made before 2026-12-30 a part whose mod is neither the game's nor a ticked set does not count whatever it does
  (13.B): one from a mod that Parsek takes for visual or for a helper, say. Since then such a part counts.
  The exporter writes the result into the standing: per recording, one `UNCOUNTED` child per such
  part on its path, with the earliest game date it was there and why (outside the sets, or changed
  values), but never more than the four earliest: the first date alone decides what scores, and each
  stage of a ship repeats the ship's parts. The board reads only the standing. Every game that imports the standing checks the part
  names against the payload it copied (the ghost snapshots, the attach events and the tree file); a
  part's values are not in the payload, so a "changed values" child is the writer's own finding. A
  mismatch is treated like a changed file (7.15): that standing is not applied, the last good state
  stays, and the folder gets the neutral mark. A mismatch is one thing only: the files show such a part on the
  way to a recording before the first date the standing lists for it. A listed part that the files do not show is
  none, because they lack stowed cargo and every flight that was replaced. Where the files leave open from when a
  part was aboard, where one cannot be read, and in a race without a content table there is no finding; the
  board counts the standing's own rows until the check is done. A standing this build cannot read (a newer race
  format, 7.8 "not checked here") counts as its children state.
  As with a tool, a later clean flight does not score a milestone a marked flight already reached,
  because stock records a milestone once; only a rewind and an earlier clean arrival scores it
  (owner, 2026-11-15). The protection is a warning while Revert still works: when a flight starts
  with such a part on board, and again when one arrives later (a dock, an engineer's attach), one
  screen message names the parts: "This ship earns no points: <part names>" as it leaves the launch site, and "This ship earns no more points:
  <part names>" later, because what it reached before that keeps its points. It is an event that
  changed the flight's status. Nothing marks the parts in the editor; an editor mark would need a
  new owner exception, and the owner can ask for it later (13.C). The Space Race window lists which
  installed parts do not count in this game (7.13).
- **Milestones completed from the debug menu.** Max Progression (right click: four early
  milestones; left click: 392, on every body) and the debug console's `b4d455` complete stock
  milestones outside any flight (both reach `ProgressNode.CheatComplete()`; the old cheat window is
  gone in KSP 1.12.5), so no flight carries a mark and the completion could be
  credited to a flight that covers its date. Such a completion **does not score** either
  (owner decision D3): the standing lists each one the player's game observed, as a
  `DEBUG_COMPLETION` row of its `DISCLOSURE` block, and the board drops that milestone date
  entirely, so it holds nothing and blocks nothing, and marks the player as having
  completed milestones from the debug menu. A mod sees every one of these completions (spike S9).
- **Out of reach of the tool marks** (spike S9, 2026-12-23):
  - a mod that moves a vessel without stock's own teleport methods;
  - a thrown object: only the switch that arms the object thrower is seen;
  - a switch turned on and off again between two looks, which come once a second;
  - more than 2000 milestones completed from the debug menu in one save: the rest is on the board, marked by the
    press itself.
  Not measured yet, so neither proven nor out of reach: the comet tools. The spike's copy of the game
  had no comet page.

**Test games** (owner ruling 2026-11-15, decision card "Let games created by the test harness
score despite the test tools mark?", answer "Yes, as labelled test games"). The automated
flight harness proves the race on real flights, and every flight it flies carries the
test-tools mark, so in a normal game none of them could ever take a first. A race the test
tools create is therefore a test game, and it is labelled as one:

- **Who makes one.** Only the test tools can make a test game, and two of them can. The
  automation command seam's create step (`RaceSetup action=create`) makes one in a running
  game; the seam exists only in a game started with the automation switch set. The
  harness's fixture writer stages one as a race save before the game starts; it writes the
  same manifest through the same writer, from the test project, never from the shipped
  game's screens. Either way the race manifest carries `testGame = True` (6.1), fixed at
  creation like every other setting. The setup dialog cannot make one (7.2), no path a
  player can reach sets the key, a normal game can never become one, and a test game never
  stops being one.
- **Everyone sees it.** Every player of a test game sees it named as one: the race name,
  followed by the words "Test game", in the header of the Space Race window (7.13) and in
  the race's summary where a race is joined or listed (the Join summary and the Continue
  list of 7.2). These are existing surfaces: no new window, badge or message.
- **What changes.** In a test game the test-tools mark alone does not stop a flight from
  scoring. The mark is still recorded on the flight and on the save, still travels in the
  standing (the `TOOL` child and `testTooling`), and still shows next to the player's name
  and in the cell's hover. Every other mark and rule applies unchanged: the cheat options,
  the debug widgets and debug actions, milestones completed from the debug menu, parts
  outside the counted sets or with changed values, a tech tree that differs, and the save
  marks. A harness flight that set its orbit through a stock debug action scores 0 in a
  test game too.
- **A normal game is unchanged.** A flight flown with a cheat or test tool scores 0.

For example, the harness creates a test game through the seam and flies player A to orbit
on day 3, then, in a second save of the same race, player B to orbit on day 2. Both flights
carry the test-tools mark. The board gives the orbit first to B with its full points and
shows the mark in both cells' hovers. Had the same two flights been flown into a race made
from the setup dialog, both would score 0 and nobody would hold the orbit. A person who
joins a test game by hand plays by the same rules as the harness's players (8, case 38).

A standing stamped before the end date that the local machine first saw more than 1 hour
after it is marked "arrived late" locally (7.10), in the hover of each of its dates: "Synced before the end, but
it reached you only after it."

What is known of a player's files is said at the player's name, with the settings and mods, and never moves a
point: files in the folder were changed and how it was noticed (7.15); the player saw another version of
somebody's share than this game did; the player has a newer Parsek; and which parts of the player's ships this
game does not have, known once one of their flights was opened here. A planet that is missing needs no such line:
who has other planets than the game cannot join it (7.2).

### 7.13 The Space Race window

**Ruled on 2026-12-26 and built** (R7-06 to R7-09): Ranking, Timeline and Milestones, from the sketch the owner picked ("Ranking looks nice",
"first Timeline version is still the best"), and words in place of the one-letter marks. **Ruled on 2027-01-02 and built** (R9-05): the
tabs Statistics and Records, and the same look on all five.

A new window, present only while a race is active (7.1), opened from a button in the main Parsek
window. **It looks like every other Parsek window** (owner, 2026-12-29, in place of "like stock KSP" of 2026-12-22, which stays for the
Start New window and the setup pages). It is a Parsek window on the shared table frame (A6). A stock popup window would
not do for a table: it would hold hundreds of text objects, jump back to the top at every sync, and
carry no hover text, and here the hover says why a date scores or not. It follows KSP's UI
scale like every Parsek window; the board itself is new drawing (the existing log-table window has
four fixed text columns and cannot draw a column per player). Like every Parsek window it exists in
the Flight and Space Center scenes, the two scenes that host the Parsek UI, and not in the Tracking
Station (owner, 2026-11-15).

- **Top line:** the tabs Ranking (which the window opens on), Timeline, Milestones, Statistics and Records; race name, followed by
  the words "Test game" when the race is one (7.12); time left or "final". Under it one sentence says what the tab shows.
- **The same on every tab:** four dark gray columns with the window's light gray between them, the players in the order of the Ranking and
  then the free places. Beside a name stand "you" and the words "not scoring", "files changed" or "other settings" where one applies, in a
  line of their own where a narrow column has no room. All tabs but Ranking have the names alone there: no points and no places. Who was
  first or holds a record has the whole cell filled with their color, in black and bold; one of several in the same second has a pale one.
- **After a game's end** Ranking, and only it, has the buttons "Final score", "Current score" and "What next...": "As it stood at the end date.
  This decides the winner." and "With everything flown since. It doesn't change the winner." The other tabs always show the current state.
- **Ranking:** over a column stand the place (those level have the same number), the name, the points and a bar as long as its part of the
  leader's. Under it the space center and its height ("KSC B, 135 m"), how far the player's shared flights go ("flown to day 64", "you are on day 61") and when this
  PC got their last share, in days on the wall ("synced today", "synced 9 days ago"). The own column says "in your folder", since
  Parsek cannot know whether the others have it. Then what the points are made of: each world with its sum, a click folds
  it, and under it every milestone reached, with day, place and points. A date after the own day is tinted. At
  the bottom what the player can do next, the most points first: what flying on brings (behind the dates that are over, or 1st
  before one still ahead) and what going back brings (1st place of a date that is over; not in a game with "No
  retakes"). It is gone after the end, until a later stage runs, and for a player who is not scoring. Nothing says "points ahead" or "behind" (owner).
  **The stages** (7.10) stand at the top of this tab: "Whole game: Ana leads, 191 points", then a line for each finished one, "To 31 Jan 2027:
  Ana won, 122 points". A click shows the board as it stood then. While a later stage runs, the columns go by the points gained in it, with
  the points of the whole game beside them.
- **Timeline:** one row for each game day with a launch or milestone in it, in two shades by turns, each player's in
  their column with ship, place and points. Launches that brought no milestone are gathered up to the next thing that did, "Hopper 13 +2,
  3 launches". A line says which day the player is on; what is below it is tinted, and the line says whose it is. A column
  ends with "flown to day 64". The tab opens on the own day. Past 60 lines the days fold by hundreds with their sums,
  and the own hundred is open. A switch hides the launches and the ships' names.
- **A launch** is a shared flight that begins at a launch: from a launch site, the first of its mission and of its launch. A Re-Fly, a
  flight flown on from the Tracking Station, a kerbal outside and debris are none. The standing says it (`launchSite`, 6.2).
- **Pointing at a milestone** lights the same one in every column, and the hover says what the Milestones tab says. Where the date is ahead
  of the own day, a click offers Parsek's Warp to Time.
- **Words, only where needed** (owner, 2026-12-26), the same on every tab and never more than one at a date or a player; every
  reason is in the hover. A date that does not score says "0 points" ("0 points, day 31"; in the columns in the place of the place and
  the points). One first synced after the end that would score says "after the end", in the columns in the place of the day and the
  "1st". Without room the time of day goes first, then the day, and never the words; only a column with less than 80 px left for the
  milestone's name leaves "after the end" to the hover. Beside a player's name stands "not scoring", else
  "files changed" (7.15), else "other settings" (7.12). Nothing stands there for a mod that changes no flight or another version of one.
- **Milestones, header:** a rival's name is the switch that shows or hides that rival's flights.
- **Milestones, table:** ladder milestones as rows, grouped by body, and with those of their world the ones without points; one column per player.
  The worlds nobody has been to share a line, "12 more worlds", and a click folds a world. A cell shows
  the game date that player reached the milestone, or nothing. The holder's cell is
  highlighted in their color. What is known against a date, or beside it (7.8), its hover says. A date
  reached with parts outside the counted sets is listed at its date with
  0 points, and its hover names the parts ("0 points: flown with parts
  outside this game's list: <part names>"; owner, 2026-11-15), or says "changed values"
  for a counted part whose values differ. So is a docking on the ground ("0 points: a docking
  counts in orbit only."). A date that fails the test of 7.8 for several
  reasons lists every one. A player whose game differs from the race content table, in a
  race that allows play without scoring, shows "not scoring" beside their name, with
  what differs in its hover (7.2). So does a player whose game has come to a mark on the whole
  save, because nothing from its date on scores. A points column shows what the row is worth.
- **Parts that do not count here:** the header says how many installed parts do not count
  in this game ("12 installed parts do not count"), and its hover names them (the first
  ten and a count), so a player can see them before building with them.
- **Dates** read "day 31": days counted from day 1 with no year, in every calendar, with
  the time of day to the second in the hover. Dates are compared to the second (6.6), so
  when two dates in one row fall on the same day, both cells show the time of day too
  ("day 31, 2:14:05"). The window formats them itself, because the existing date formatters
  follow the player's own calendar setting.
- **A cell's hover** says at which game date that flight flies, which is where to rewind to
  see it: "It flies on day 30", "Rewind, or rewatch one of your flights from day 30, to see it" once
  that day is past, and "Flying now: look for it on the map" while it flies. Sending the Watch camera to the flight's ghost from the cell comes with the camera
  groundwork for rival flights, not in the first build (7.7).

It shows nothing of anyone's ledger.

**Statistics and Records** (owner, 2027-01-02; plan `docs/dev/plans/multiplayer/r9-statistics-and-records.md`; built). Two more tabs: Milestones says when,
Statistics how many, Records the best single one and who holds it. The rules for players:

- Only what was flown by hand counts, never what a loop or a route repeats. Neither tab gives points.
- A flight counts up to its first tool, uncounted part or mark on the save, as for a milestone.
- Equal values: the earlier date holds the record; the same value at the same second: both hold it.
- A landing is one that stays down for 10 s after at least 10 s off the ground. A dock counts once, for both ships together.
- A stage that was dropped with nobody aboard and not flown afterwards is no crashed ship.
- "First splashdown", "first supply flight", "into orbit in one piece" and "into orbit by jetpack" are milestones without points, and no records.
- Each resource that a player delivered has a row of its own, mod resources too. Kerbin counts as no world visited or landed on.
- Every player works out their own numbers and shares the results; the others only compare. Nothing else waits for the numbers.
- The ground holds the same ore for every player of a new game, so that "richest ore spot" compares; a game made before has no such record.
- A record nobody holds is an empty row, and its hover says "Nobody yet" and what the record is.
- All tabs but Ranking show the current state, also after the end of a game.

How they look, as built (R9-05; the owner took all eight suggestions of a design review):

- **Statistics** has the groups Flights, Explored, Fleet and Supply, all open. Nobody wins a count, so no cell is marked. What has a most says it, "5 of 16";
  a 0 is a gray 0; a cell nobody counted yet is empty, and its hover says why.
- **Records** opens folded and keeps what was opened until the scene changes, as every list of the window: "Records held", then a line for each group (Speed, Distance, Ships, Explored,
  "Supply: most in one flight", Landings, Instruments, Hall of shame) with how many of its records each player holds, and nothing for none. The hall of
  shame is in its own line alone, never in "Records held". Below a thin line the worlds, in the order of Milestones, each with the records that name it.
- The holder's cell has the ship and the day at its left and the value at its right: a long name ends in "...", and where the day has no room either,
  only the bottom line says them. The bottom line begins with the record: "Kerbin, highest peak: Bob, 4,030 m, with Mountaineer on day 60. Ana 2,210 m,
  Cora 1,160 m. The highest ground that ...".
- A number counted by an older rule, from a player with another version of Parsek, is gray, and its hover says so. A record that does not count reads "does
  not count, 4,030 m" in gray, and its hover has the reason a milestone would have.
- Resources have the names the game shows. Minutes are "min", because "m" is metres.
- One routine draws all three tables from finished rows (`UI/SpaceRaceTable.cs`, pure), which are made again only when the board, the width or what is
  open changes. What an entry is, its group, unit and order stand in `RaceCore/Stats/StatTable.cs` alone.

### 7.14 Career, Science and Sandbox

Nothing is pooled, so the three modes differ only in what each player's own game has.

- **Sandbox:** no science, no funds. The board is the whole game.
- **Science:** each player earns and spends their own science. A milestone a rival reached
  first still pays the local player nothing less: stock pays science only for experiments, and
  those are private.
- **Career:** each player has their own funds, reputation, contracts and strategies. Stock's
  world-first rewards are paid by the player's own career when the player first reaches the
  milestone in their own game, whatever the board says. The board never writes to a ledger, so
  the ruling "never reduce what a player earned" holds by construction.

All players of a race play the same mode with the same starting difficulty settings, because
their saves are created from the same manifest. In Science and Career they also score under
the same stock tech tree with the same progression settings (7.2, 7.12), and in every mode
the same parts count, with the same values (7.2).

### 7.15 Fair play: what stops someone editing the shared files

The shared folder is plain files that every player's sync client can write. Parsek's code is
open, and everything runs on the players' own machines with no server to referee. So nothing
here can make cheating impossible: a determined player can build a changed copy of the mod.
The aim is narrower and reachable: an edit made by hand to the shared files is NOTICED by
every other game, an honest player's files cannot be quietly changed by someone else, and a
claim on the board can always be checked by watching it. The first build ships the simple
version; the hardening steps are listed so the formats leave room for them.

**The simple version (first build).** Suited to friends who mean well.

1. **Everyone writes only their own subfolder.** The importer reads a player's data only from
   `players/<their id>/` and ignores everything else in the folder.
2. **Standings are numbered, never rewritten, and chained.** Each standing names the hash of
   its payload files and the number and hash of the same player's previous standing.
   Changing an old file breaks the chain behind it, and the number tells a standing that is
   simply gone (history incomplete) from a chain that does not connect.
3. **Every game remembers what it saw.** For each rival, the local rival cache keeps the
   number and hash of every standing it has applied (the witness log, outside the shared
   folder). Every standing a player exports also lists the latest standing of each rival it
   had seen, with its hash: a receipt the other players hold for you. A rival standing that
   changed after it was seen, a chain that does not connect, or a number that went backwards
   is not applied: that rival's last good state stays, and the Space Race window says
   "files in Ana's folder were changed", with the reason, visible to every player; no
   points move (owner, 2026-11-15). The wording is deliberate. Without
   signatures nobody can tell WHO changed a file in Ana's folder, and the likeliest victim of
   an edit is Ana herself, so the mark describes the folder and accuses nobody. An older
   standing that is simply gone is "history incomplete", not a change: owners prune (6.3),
   and the newer standing is applied as usual. A receipt that contradicts a file is shown as
   a disagreement naming both players. A game that never saw the real file (a late joiner,
   a rebuilt cache) has no earlier state to keep, so it applies the file it finds and shows
   that disagreement; until the writer's game heals the folder (item 4) its board can
   differ from the others' (principle 4). The race file is treated the same way: each game
   keeps the copy it took when it joined, and a `race.cfg` that differs from it is not
   applied and is marked. A `race.cfg` that is missing altogether is no quarrel: the game of any
   player whose own subfolder is there puts its copy back. What a game refused it remembers, so a
   refused file does not come back into effect at the next scene load. It remembers which file was
   at fault, too: when that file changes (the sync program finished it, or the writer's game put it
   back), the standing is looked at again, and the mark goes if all is well. Only a fault in the
   standing's own bytes stays refused for good. A later standing that names the same bad file is not
   used either, or sharing once more would undo the refusal. So two players with the same files end up with the
   same board, even when only one of them looked while a file was bad.
   Three rules make this safe to act on. A sync program at work looks like an edit for a
   moment, so a changed file, a missing newest standing and a chain that does not connect count
   only when three polls in a row, about a minute apart, found the same; one that contradicts a standing this game has seen counts at
   once. A folder that is not there, or that could not be listed, says nothing about what was in it.
   And when a game finds two standings that do not connect and has seen neither, it cannot tell
   which one was changed, so it uses neither and goes on with the one before them. A game that took
   a changed file as its first sight of that number, while another player's receipt already named
   another one, takes the one the receipt names once that is in the folder; a game that saw the real
   file first is moved by no receipt, or whoever edits a file could write the receipt for it too.
   The mark says after the sentence how the change was noticed: a file is not as it was, there
   are two versions of one standing (that player may be playing on two computers), the
   standings do not connect, or the newest one is gone.
4. **Your own files heal themselves.** At every sync the exporter compares its subfolder in
   the shared folder with its local copy of what it wrote.
   - A file it wrote that was changed or deleted there is put back from the own mirror. When the
     mirror's copy is damaged too, the next export makes a flight's file again from the save, and what
     the save no longer has cannot be put back; the others keep the newer standing they already applied.
     What is no longer kept (6.3) stays away.
   - One look proves nothing here either: a file counts as gone or changed when two polls, about a
     minute apart, found the same, and not while the folder is still being filled. A file is read
     only when its size or its write time changed since it was last found right, and one that the sync program
     keeps online is not opened for this.
   - A standing it did not write (a higher number than its own latest) is not deleted, since
     it may be this same player's export from another machine or from before a restored
     backup. Instead the game writes a fresh standing after it at once, with a note saying
     which numbers it replaces (`replaces 12..14`). It does so only when its own history was all here
     before; otherwise the unknown one may belong to that history, and nothing is shared (6.3). It may belong to it
     too while the player has done nothing in the loaded save and the game has shared nothing from it (an older backup, whose later
     standings the sync program still brings): then one that goes on from the newest own one of the load, or from
     a later one, is taken in, in whatever order they come. A standing
     is a full snapshot, so whatever the unknown files
     claimed is replaced, and the others see the note and clear the mark.
   - The same files changed back again and again means two games write this subfolder (the
     same player playing the race on two computers at once, 8 case 3). The game puts its
     files back twice; when one is wrong again within ten polls each time, it stops sharing and says on
     screen that two computers write the player's files (owner, 2026-11-15). Fresh standings after unknown ones count the
     same way. The stop has a way out:
     close the game on the other computer, then press Sync now in Settings, or load the save
     again; the game then tries again by the same rule, and the message says so.
   Either way the player is told once on screen, but for a `race.cfg` that was put back: any
   player's game does that, and it is no quarrel.
5. **The replay is the proof** (7.8). A date on the board counts only when the flight behind
   it is shared and covers that date, and anyone can watch it happen at that date.
6. **Disclosure** (7.12): other mods than the creator's and changed difficulty settings are shown next to the
   player's name, and a flight flown with a cheat or debug tool, or with a part outside the
   counted sets, is marked. Every game checks the parts a standing states against the
   payload once that has arrived, and a mismatch is treated as a changed file (item 3).
7. **A file cannot hurt the game that reads it.** Files over a fixed size, files that unpack
   to more than they declare, and files with impossible numbers are refused (6.3), and text is
   cleaned before it is shown (7.6).

What the simple version catches: a typo-level or text-editor change to any shared file,
anybody writing into somebody else's subfolder while that player still plays, a claimed date
with no flight behind it, a quietly replaced history. What it does not catch, said plainly:

- a player who changes their OWN save or recordings consistently before the mod exports
  them, or who runs a changed mod;
- somebody writing as a player whose game is no longer running to heal it (taking over a
  seat that went quiet), or copying another player's flight files into their own folder and
  claiming the flight. Both are closed by signed standings (step A), and the second is also
  visible without them: the same flight appears under two names;
- a made-up row for a new end of the game (7.10) that names another player as its maker: any one player's file can move the end;
- a name made to look like another player's, with letters that look the same.

**Hardening, for later, in order of value.**

- **A. Signed standings.** Each player gets a key pair when they join; the public half is in
  their `player.cfg` and every other game pins it the first time it sees it. Each standing is
  signed. Then nobody can write a standing in another player's name even if the victim's game
  is not running to heal it, and a swapped key is itself a detected change. (Spike S12,
  optional, checks that the signing classes of the game's runtime work in KSP and how fast;
  the format reserves a signature field from the start.)
- **B. Flight check.** Instead of trusting the claimed milestone table, each game checks a
  rival's claim against the recording itself and marks the cell when it does not hold:
  - *The claim check:* at the claimed date the trajectory really does what the milestone
    says (at rest on the Mun's surface for a landing, a closed orbit around Duna for an
    orbit).
  - *The teleport check:* the recording is continuous. The offline recording analyzer has
    no continuity rule today, so this is a new rule (15.4); it would run over a rival's
    recording and over the player's own alike, and catch a craft moved by an editor or a
    debug tool.
  - *The sky check:* the planets and moons are a clock nobody can edit. A flight to the Mun
    or beyond crosses from one body's surroundings to another's at a place and time that only
    fit where those bodies were at that game date. A flight whose dates were shifted earlier
    by editing the file no longer lines up, and the check says so. This is what makes a
    faked earlier date hard beyond Kerbin orbit.
  - *The launch check:* the flight starts at that player's own site or at an alternate site.
  - *A replay viewer:* play any rival flight at any time, outside the local timeline, from
    the board. The first build can only show a rival flight while the local clock is inside
    it (7.7); the viewer makes "anyone can watch it" true without rewinding.
- **B2. An end the clock cannot move.** The final score trusts each writer's own stamp
  (7.10). A stricter rule for groups that want it: a standing counts for the final score
  only if another player's standing, itself stamped before the end, lists it as seen. That
  needs the others' games to run near the end, so it is a house rule, not the default.
- **C. Parts against the clock** (Science and Career). Each standing could list the game
  date at which each tech node was unlocked; a flight using a part before its node's date
  would then fail the test of 7.8. It only checks the player's story against itself, and it
  publishes tech progress, so it is the weakest step and optional.
- **D. A sealed race** as a house rule: an agreed list of all mods, no cheat menu, all difficulty
  settings fixed. The gameplay mods, the part sets and the progression settings already are (7.2, 7.12); with
  the checks above the rule would add a differing mod list and changed difficulty
  settings to the test of 7.8, turning those marks into "does not score".

**What stays out of reach, said plainly:** a changed build of the mod, a player's own save
edited so that everything agrees with itself, and help from tools outside the game. The part
and progression rules have their own known limits, each a candidate for later hardening:

- the gameplay mods are told by their folders in `GameData` (7.2): a renamed folder, or a dll no list
  knows, is not caught;
- the table of a game with gameplay mods is the creator's own word: their values are everyone's;
- a module of a kind the part does not have at all, added by another mod (an autopilot module, a plume
  module, but also a reaction wheel on a fuel tank), is not in the part's gameplay values; the mod list
  shows the mod (7.2, 7.12). One more of a kind the part has is a change;
- the drag shape of a part is not compared: KSP keeps it in a file it writes itself
  (`PartDatabase.cfg`), different with ReStock's models, and a player can edit it there;
- of a planet the oceans, the shape of its air above sea level and what is inside a height map picture are not compared (7.2);
- a slider of the debug menu's physics screen moved while no flight is recorded is seen at the start of the next
  recording or at the next load; moved during a flight, within a second (7.12);
- a player with ReStock builds with slightly other attach points and a few more side-mounted engines
  than one without; the owner accepted it (2026-12-22, 7.2);
- a counted part's changed values are found by the writer's own game, against the shipped
  table; the payload does not carry them, so other games cannot check that finding. The same holds for a part no table has (7.2);
- an edited part of an expansion that the creator of a game with gameplay mods does not have (7.2);
- facility costs and limits, contract packs and strategy mods are not in the race content
  table;
- science earned by a flight that does not score still buys research in that player's game.

Against all of those the answer is the same as at a table of friends: the board shows every
flight, and anyone can watch it.

**On detection** the rule follows principle 10: mark and explain, keep the last good state,
never delete anything of a rival's, never touch the local player's game. A mark changes no
score: the last good state keeps scoring, because the mark cannot say who is at fault. This
is the one place where what a machine remembers decides what it scores (principle 4).

### 7.16 Which saves a player can load

Owner ruling of 2026-12-24 (section 0). In a running multiplayer game F9 and Load open only a save of the
flight that is being flown, as long as that flight is not merged.

**Why.** In single player a load may go back as far as the player likes: only their own game changes. Here
every merged flight has gone to the others. Their boards count its firsts, its ghost flies in their games, its
flag stands on their Mun, and under "no retakes" it decides what they may still take. One load of an old
save would take all of that back at once, and loading old and new saves in turn would make every board
jump. A flight that is not merged is another matter: nobody has seen it. So a lander that a bug, a crash or
the Kraken destroyed can be flown again from its quicksave, and nobody notices.

**The rule.** A save opens when all three hold (`RaceCore/RaceLoadRule.cs`):

1. It is of this multiplayer game and this player (`raceId` and `playerId` of its race mark).
2. It was made during a flight (its GAME node's `scene`). A save made at the Space Center never opens: there no flight
   is open, so there is nothing that may be flown again.
3. It has every merged flight of the running game, each as a merged one: its recording is there, in a
   mission that is neither in the air nor waiting for its merge, and does not end sooner (a hundredth of a second is
   let go: a written number can lose its last digit).

The third is what "not merged yet" means in a file. A quicksave of the open flight holds that flight as the
one in the air. Once the flight is merged, the running game has a merged flight that the quicksave has not, and
the quicksave is refused. The rule asks what is merged, not what was shared: a merged flight can wait for
the sync, and must not vanish between two looks at the folder.

**What it means for the player**

| The player | What happens |
|---|---|
| presses F9, or picks a quicksave in the flight's Load window, in the flight it was made in | loads |
| flies on with a ship that was merged before, and presses F9 | loads: the older part is in the save as merged |
| comes back after KSP itself crashed or was closed in a flight | usually refused: the game's last save had the flight in the air, and starting again at the Space Center merges it as of that save, as in single player. The ship is where that save has it, and is flown on from the Tracking Station. Only if KSP had not saved the game since the flight began does the quicksave load |
| comes back after KSP crashed right after a merge in the air, and loads a save made after that merge | loads, and the merged flight is back: a save may have more than the running game, never less |
| loads a quicksave of a flight that is merged since: by going to the Space Center or the main menu, by switching to a ship that is far away, or by a merge in the air | refused |
| loads a save made at the Space Center, the newest one too | refused |
| loads a save of another multiplayer game, of another player, or a single-player save | refused; the main menu opens those |
| uses Rewind, Re-Fly, Revert, Mission Rewatch, or Resume Saved in the main menu | as always: they do not come through this rule |

Two messages name the reason: "Not loaded: a multiplayer game loads only a save made during a flight that is
not merged yet." and "Not loaded: that save is from before the flight of Mun Lander was merged, and other
players may have seen it. To fly earlier, use Rewind." A save of another game reads "Not loaded: that save is
not of this multiplayer game."

**Why Rewind is still free.** A rewind takes back nothing: the merged flights stay in the timeline and stay
shared, and what is flown after it is added (7.5). It is the way to an earlier date.

**While Parsek is off in the save** (after a load fault) the second condition is not asked: the
way out is to load a save, and the player may have none that was made in a flight. The first and the third hold, read from what Parsek loaded and writes back untouched.

**Where it sits.** On `QuickSaveLoad.onQuickloadPipelineFinished` (F9, Alt+F9 and the flight's Load window) and
`KSCPauseMenu.onPipelineFinished` (the Space Center's Load window), as Harmony prefixes
(`Patches/RaceSaveLoadGuardPatch.cs`). Stock hands both the parsed file, and has changed nothing by then. The race load
gate of 7.1 is too late for this: stock has written the loaded save over `persistent.sfs` before it starts the
game. The rule goes by the race mark, so a single-player save never meets it.

**What it does not hold.** The main menu opens `persistent.sfs` only, which stock and Parsek keep up to date;
a player who replaces that file by hand, or brings the save folder back from a backup, does get the old state.
Then 7.5 applies: nothing is taken back while they look, the flights that are missing leave the race once they play
on, and everybody's board follows. Stopping that would take a lock on the player's own files, and 7.15 says why
there is none.

**Chosen by the designer** (13.B): that no Space Center save loads, although one with every merged flight would
take nothing back from the others. It is the plain reading of "the current unmerged session", and easy to loosen
later.

**After KSP itself crashes** a quicksave could give back a little more than the last autosave, or a moment before a
mistake. It is refused all the same (13.B): the restart has merged the flight, the first exchange after it may
share it at once, and a rule that asked "but was it shared yet?" would answer differently from one minute to the next.

**Later, if the owner wants it:** a setting for the creator that allows older saves. It was offered with this ruling and
not taken; the reasons above are the ones to answer first.

---

## 8. Edge cases

1. **A rival's standing is half synced.** The standing itself cut short, or a file it names not in
   the folder yet: the newest complete one stays in effect, or takes effect if this game has not
   applied it yet; retry at the next sync. A rival who shares often is not held back by that. A
   flight file still being copied leaves the points alone and only its ghost waits (6.3).
2. **Sync-service conflict copies** (`... (1).pstd`, "conflicted copy"): ignored, named in a
   log warning. With one writer per file they can only come from misuse (case 3).
3. **Same player id on two machines.** Both write `players/<id>/`. Standings with equal seq and
   different content: the importer takes neither, warns naming the two-machine cause, and keeps the
   last good one. Each of the two games also puts back the files it wrote (7.15), which would undo
   the other's files forever; so a game puts the same files back twice, then stops and says on
   screen that the race folder is being written from two computers (owner, 2026-11-15). Close one
   of the two, press Sync now, and sharing goes on (7.15). The supported way to move machines is to
   copy the save and play it in one place at a time (7.2).
3a. **I copied my race save under another name on the same PC.** Both would write as me. The copy
   notices that the save it came from is still there: it shares nothing, and the status line and
   the Continue page say that it is a copy. Sync now in the one I want to keep
   goes on with it. A save that was only renamed goes on at once.
4. **Two joiners claim one slot or one look.** Section 7.3: the later joiner moves to the next free
   site if they have not launched yet, else both keep it (owner, 2026-12-22); a
   clashing look is changed for the later joiner. A fifth folder takes nobody's seat who has
   already shared.
5. **The shared folder is offline or gone.** The save plays on with the cached rivals. If the
   folder is deleted for good, every player's save is still a complete game; relinking a new
   folder under the same race id restarts sharing from each player's next standing.
6. **A player quits the race.** They keep their seat and their points (owner, 2026-11-15):
   their last standing stays, so their space center, ghosts, flags and board dates remain,
   and their slot and look stay taken. Nobody can remove a player. The window shows their
   last shared time.
7. **A player joins late.** They start at day 1 like everyone and are behind only in real
   time. Game dates are comparable because every save starts at day 1. Nobody else's save
   changes (7.2).
7a. **A fifth friend wants in.** Refused: four seats, four sites, four looks. A seat is not
   freed when a player stops playing, because their flights and dates stay in the race
   (owner, 2026-11-15).
7b. **Somebody edits a rival's standing in the shared folder to give them a worse date.**
   Every game that had already seen the real file refuses the changed one; the rival's own
   game puts the real file back at its next sync (7.15).
7c. **A player edits their own latest standing by hand to claim an earlier date.** The date
   has no flight behind it that covers it, so it shows as unverified and scores nothing; if
   an already-seen file was changed, the window says that files in that player's folder were
   changed (7.15).
8. **"I rewound and my rival's ghosts are still there."** Yes: rivals do not depend on your
   timeline. Their flights replay as your clock passes them again.
9. **"I pressed F9 and it says the save is from before a merged flight."** The flight went to the others when
   I left it, so it stays. I rewind to its launch, or to any earlier date, and fly again; if I arrive earlier,
   the first is mine at the earlier date (7.16).
9a. **I bring back an older save by hand,** from a backup for example. KSP opens it from the main menu. The
   flights it lacks leave the race once I play on from there (7.5), and one message after the load says so.
   If I only look around, and put the newest save back, nothing has changed for anyone. Under the no-retakes
   house rule a first lost this way may be gone for good, because by now the rivals' claims have been
   seen (7.11).
10. **A Re-Fly of a flight the rivals already have.** A flight that can still be re-flown is
    shared like any other. Only a flight that earned nothing after its separation can be
    re-flown, so a Re-Fly never removes the date the ledger credits; at most it removes a later
    repeat of a milestone held earlier. The merged attempt replaces the old flight for the
    rivals at the next sync (their ghost of it changes). If the attempt reaches a milestone, its
    date is the game date of the re-flown flight and follows the usual rules, the no-retakes
    rule included (7.5, 7.11). An open attempt is never shared.
11. **Two players reach a milestone on the same game day.** The earlier second holds the
    first with full points; the later player holds nothing for it, even two minutes later
    across midnight or on the same morning (6.6, 7.8).
11a. **Two players reach a milestone in the very same second.** Both hold it and share its
    points exactly (7.8). Expected almost never. Players level on total points on the final
    board are joint winners; there is no tiebreak (7.10).
12. **A milestone reached with no recording behind it** (a row the ledger holds without a
    flight): the exporter names the flight whose range covers the date; if there is none it
    is listed as unverified and scores nothing (7.8). A fly-by of a ship that was left on its
    way there is the exception: its orbit shows it (7.8). A row tagged to a flight that is no
    longer effective is dropped, never credited to another flight.
12a. **I played some days with Parsek removed.** What I reached then has no flight to show, so
    it is unverified and scores nothing, even if another flight of mine covers the date (7.8).
13. **A rival uses parts I do not have.** The ghost draws without them and the window says so.
14. **A rival runs a newer Parsek.** If their standing's race format is one this build reads, their
    board dates are checked and score as usual, and only the flights in the newer recording format
    stay without a ghost until I update; their older flights still fly. If the race format itself
    is newer, their rows count as stated, marked "not checked here" (7.8). The window says which.
15. **Two rivals launch from the same alternate site at the same game date.** Their ghosts
    overlap. Cosmetic.
16. **My vessel flies through a rival's space center.** The buildings are solid scenery, the
    same in every game. Crashing into them is a crash, as into any terrain.
16a. **I land on a rival's runway and take off again.** Allowed; it is ground. My vessel is
    not "at the runway" for any stock or Parsek rule (7.3), and if I leave it there the
    rival and everyone else simply do not see it (7.7).
17. **I land next to a rival's lander.** It is a ghost; nothing can touch it. Its flag can be
    read.
18. **A rival planted a flag where I am about to land.** The flag cannot be knocked over or
    removed, and it is not an obstacle: the lander passes through it (7.7).
18a. **A rival parks a huge craft on the runway of an alternate site, or drives a rover onto
    my runway and leaves it.** Nobody else sees it (7.7). In their own game it is retired or
    stays as their vessel, by the single-player rules.
18b. **A rival plants a row of flags across a launch pad.** Not created in anyone else's game
    (7.7).
18c. **A rival's base stands 200 m from a runway.** Outside the launch area, so it shows. The
    margins are the line; they are part of the site table and the same for everyone.
18d. **A rival's ghost taxis out, waits ten minutes on a shared airstrip, then takes off.** It
    is shown throughout: a ghost in a replay blocks nothing. Only what is LEFT in a launch
    area is hidden (7.7).
19. **The end date passes while I am in flight.** The board freezes at the next sync. A flight
    committed after the end date is "after the end". It counts for the next stage, if somebody starts one (7.10).
19a. **We go on after a win** (7.10). Ana won the first stage with 122 points to Bogdan's 69. In the second he gains 115 and she
    69: he wins it, and Ana still leads the whole game with 191 to 184.
19b. **Bogdan was on his way to Jool when the first stage ended.** His five moon fly-bys count for the stage in which he shares
    them. If no stage follows, they say "after the end".
19c. **Carol has not synced since the end.** "So far Ana leads". Carol's flight, finished before the end, arrives an hour later and puts her ahead; everybody has synced
    now, so "Carol wins". Had Ana and Bogdan started the next stage before that, Ana would have been announced as its winner, and the same flight would still
    make Carol the winner of stage 1, with a message to everybody. It is no gain of hers in stage 2.
19d. **Ana chooses another stage until 28 February and Bogdan, before he hears of it, until 10 February.** Two have chosen, so it starts at the next sync of either, and the
    earlier date holds. On 10 February they can go on again.
19e. **I chose to play on without points, and Ana and Bogdan start a stage.** I am in it like everybody, my flights since the end included.
19f. **I stopped, and come back in the middle of the third stage.** I play on where I was. What I gain from then on counts.
19g. **Nobody else wants another stage.** My choice stays on offer, and the game goes on without points. I can take it back. With one rival who never comes back there is no
    further stage.
19h. **Bogdan reads my choice six weeks later, and its date has passed.** He sets a new date, and the stage starts at once.
20. **My PC clock is wrong.** Only the evening it is wrong is affected, and the next share with
    a right clock repairs that too, because every share holds my whole race. Example: the race
    ends on 31 January, and on 10 January my clock reads 10 February. That evening's share is
    dated after the end, and my own window may say the race is over; from the 11th on
    everything is dated right and counts, the 10th included. Starting the game once with a right
    clock before the end is enough, but for the two limits in 7.10 ("A clock set back"). Parsek shows no warning about it; rivals see a last-shared
    time in the future, or "arrived late", and can say so (6.5).
20a. **My PC clock is set back after the end.** The game ended on 31 January and my rival and I synced in February; now my
    clock says 20 January. My game goes by the later date of our two newest shares: it still says that the game has ended, and what I fly
    now does not count for the finished stage (7.10, "A clock set back").
21. **I change difficulty settings mid-race.** Allowed; the others see which settings I
    changed (owner, 2026-11-15; 7.12). The one exception is stock's "allow other launch
    sites" in a race created without the alternate sites: the race setting wins, launches
    from those sites stay refused and the option is greyed with the reason (owner,
    2026-11-15; 7.3).
21a. **I want to give a kerbal a different suit.** Not in a race save: the suit buttons of
    the stock suit picker are greyed there with the reason "Race suits are locked to your
    race look", and every kerbal wears my race look; I can still take off the helmet and neck
    ring and change the suit light color (owner, 2026-11-15; 7.4). Changing my look in
    Settings re-dresses the whole roster at the next load.
22. **I open the race save with multiplayer code missing** (an older Parsek build, or Parsek
    removed). The race mark is a scenario node of its own, which the game keeps and writes
    back even when no installed code knows it (6.2), so the save is still
    a race save when the right build opens it again. But the sites are not applied by a
    build that does not know them: a player at site 0 notices nothing, while a player at
    another site finds their space center back at the stock location and their vessels at
    the home site standing on unflattened ground, where stock may destroy them. An older
    build cannot warn about this, so the release notes of the first race build do: do not
    open a race save with an older Parsek. The owner ruled on 2026-12-26 that such a save opens only with Parsek, and since R7-11
    KSP refuses it without the right build.
    - Every save file of the game says `version = 0.0.0.Parsek` and keeps the real one beside it as `parsekRealVersion`;
      the list file beside it (`.loadmeta`) says the same. Parsek puts the real version back in the parsed file before stock
      reads it (`RaceCore/RaceSaveLock.cs`, `Patches/RaceSaveLockPatches.cs`; the switch is `RaceSaveLockIo.Writes`).
    - KSP without Parsek, or with a build older than this, lists the save as incompatible, and nothing opens it. The file
      stays as it is. Why not a plain old version: stock's save upgrade could then run over it when a mod
      brings upgrade scripts (`docs/dev/research/race-save-lock-2026-12-27.md`).
    - It goes by the mark in the file, never by the race gate: a save whose mark does not read, or in which Parsek is off,
      is locked and opened too. A file without a mark is never touched.
    - A write that does not come through stock's save code only leaves the lock off, and the next one sets it. When
      a patch that opens a locked save did not apply, nothing is locked.
    - By hand the save opens anywhere once `version = 0.0.0.Parsek` reads `version = 1.12.5` again (user guide).
23. **A single-player save is loaded after a race save in one session.** The sites, patches
    and scenery are removed at the scene load request, before the single-player save's scene
    builds, whether the load comes through the main menu or from inside a game (7.1). A
    harness lane pins both routes.
24. **Kerbin is changed by a planet mod.** A planet mod that leaves Kerbin as it is can be played (7.2). The site table assumes stock Kerbin. A race refuses
    to start on a modified Kerbin and says why (a refusal, like a newer format or a missing
    expansion the race needs, because terrain parity is not a matter of taste). A race save
    already under way whose space center cannot be set up (Kerbin changed after the race
    started) is not loaded: the game stays at the main menu with one message and the save
    is left untouched, since loading it on stock Kerbin could destroy its vessels (owner,
    2026-11-15). The refusal is decided before the first scene loads (7.3). Any other planet that is not the
    game's refuses the same way since 2026-12-29 (owner), also where others may play without scoring (7.2).
25. **Three players; site 3 is empty.** Its buildings stand, fully built like every site, and
    nobody launches from them.
26. **My site starts at night and my rival's in daylight.** Yes: the sites are spread around
    Kerbin. Time warp to morning costs a fraction of a game day (7.3).
27. **A rival recovered a lander weeks ago and I still see it.** Not after the rival's next
    export: their standing says until when each leftover was there (7.7). Before that export
    arrives, the old state shows.
28. **A rival flew to a body my install does not have.** The flight is not played here; its
    board row shows, marked "cannot be watched here", and still scores (7.6, 7.8).
29. **I want to change my name or my look mid-race.** Both are cosmetic and live outside the
    save: the Multiplayer section of Settings changes them if the new name or look is free,
    and the others see it at the next scene after their next sync. My kerbals wear the new
    look from my next load (7.4).
30. **I rewind to retake a first in Science or Career and cannot afford the parts I used
    later.** The single-player rule holds: science my committed future spends is reserved.
    A retake is flown with what I really had at that date. That is the price of a retake.
31. **Two race saves on one install.** Each has its own mark and local race directory. The
    sites are reconciled at every scene load request against the loaded game's mark, so
    going from one race save straight to another with a different home site moves them
    (7.1).
32. **I install a gameplay mod in the middle of a race,** a tech tree or a part pack that the creator did
    not have. Before my save loads I am told which mod it is and that none of my flights score while I have
    it, and I choose Continue or Cancel. In a race that only players with exactly its mods can play, the save does not
    load until I remove the mod and restart KSP. What I flew before keeps its points, and from the next load without
    the mod on I score again. Nobody can add a mod to
    a race that exists, the creator neither (7.2). The same happens when I remove a mod of the game.
33. **I fly a part that does not count.** Those of the expansions, of ReStock+ and of the game's mods all do. One whose values
    a patch of mine changed does not: the flight flies, records and
    shows as a ghost like any other. At launch one message says that the ship earns no points and names
    the part. Its milestones are on the board at 0 points with the part named in the hover;
    a later clean flight does not win them back, only a rewind and an earlier clean arrival
    does (7.12).
34. **That part was on a booster I dropped before orbit, or on a station I docked with.** The
    booster was on the path up, so the orbit and everything after it on that vessel do not score.
    The station's part counts from the dock on, so what my vessel reached before the dock scores and
    what the docked vessel reaches after it does not. A sibling probe that separated from the same
    launch without the part scores (7.12).
35. **A rival's standing says no part that does not count, but the craft files show one.** My game does not
    apply that standing; the last good one stays and the folder is marked as changed, as
    for any edited file (7.12, 7.15).
36. **A mod changes the stats of a stock engine.** When it is one of the game's mods, those are the
    engine's values for everyone. Otherwise, or in another version of that mod, its values no longer match the
    race's content table. If the race allows play without scoring, the engine counts as changed:
    flights carrying it score 0, their hover says "changed values", and the launch warning
    names it. If the race does not allow it, my save does not load until I remove the mod
    (7.2, 7.12). A few patches of parts in a folder of my own do not make it a gameplay mod; what they
    change is caught here. A mod that only adds a module of a new kind to the engine is not
    caught by this; the mod list shows it (7.15).
37. **I use the debug menu in the Space Center to add science.** Every milestone my game
    reaches from that date on does not score, on every flight; the board shows them marked
    (7.12).
38. **I join a test game by hand.** Allowed: a test game is joined like any race, from the
    setup dialog's Join, and its summary says "Test game" before I commit. My flights score
    by the same rules as every player's in it: a flight I fly in a game started without the
    automation switch carries no test-tools mark, one I fly with a cheat option or a part
    that does not count scores 0, and if I run the in-game test runner during a flight,
    that mark alone does not cost the flight its points, as for the harness's players. The
    race stays a test game for everyone, me included (7.12).
39. **I want to try a landing by teleport.** Refused: there are no teleports in a multiplayer game. I try it in a
    single-player sandbox game (7.12).
40. **I start a Mission Rewatch in a race.** My rivals are drawn as they were known when I pressed
    it. New flights and messages wait until I am back; nothing I do in the replay reaches the
    race (7.5, 7.7).
41. **Parsek is off in my race save** (a load fault, a failed backup). My space center, my vessels,
    the launch rules and the locked settings stay as they are; the race pauses until Parsek is
    back (7.1).
42. **One of my flight files is locked or damaged.** My rivals keep the version of that flight I
    shared last, with its milestones. My other flights are shared as usual (6.3).
43. **I cheat in funds, then rewind to before it.** The cheat works and says that I do not score any more. Firsts before the cheat's date score; from
    that date on the money is back and nothing scores. Loading a save from before the cheat
    drops both (7.12).
44. **I try to fly or rename a rival's ship.** Refused, as for my own ghosts, and the message
    names the rival (7.7).
45. **I flew to the Mun while my rival's Mun flight was already lying in the folder.** My game had
    not taken it in yet, and it does not before my own flight is out, so under "no retakes" mine is
    no retake: the earlier game date holds the first (7.5, 7.11).
46. **I brought yesterday's save back by hand, looked around and went back to today's.** Nothing was
    withdrawn, and every date keeps the standing it first appeared in (7.5).
47. **I continue a race on a PC that has only my save folder, without its local race folder.** The
    game asks for the shared folder, brings my own shared history back first, and only then shares
    anything new (7.2).
48. **My lander explodes because of a bug, before I went home.** F9 brings back the quicksave of this
    flight. Nobody has seen the flight, so nothing changes for them (7.16).
49. **KSP itself crashes in the middle of a flight.** I open the game again, at the Space Center. The flight was
    merged as of KSP's last own save (by default one every 5 minutes), so its quicksaves no longer load. My ship is
    where that save has it: I fly it on from the Tracking Station, or rewind to its launch (7.16).
50. **I made a quicksave, went home, and want it back.** Going home merged the flight. The save is refused, with
    the ship's name; I rewind instead (7.16).
51. **I switched to a ship far away in the middle of a flight, and now F9 is refused.** Switching to a ship that
    is far away merges the flight I left, as in single player. A new quicksave works from there on (7.16).
52. **I fly on with a ship I merged last week, and press F9.** That works: last week's flight is in the
    quicksave as merged, and only what I flew since is taken back (7.16).
53. **I press F9 during a Re-Fly.** A quicksave of this Re-Fly loads. So does one made before it that has every
    merged flight, as in single player (7.16).

---

## 9. Error recovery

| Failure | Recovery | Data loss |
|---------|----------|-----------|
| Export interrupted (crash, folder offline) | Payload without a standing is inert. After a crash the next tick writes a fresh standing; a standing already in the own mirror is copied out, with its payload, when the folder returns (6.3) | None |
| Shared-folder write hits a sync-client lock | Safe-write retries with backoff, then waits for the next tick | None |
| A standing that has only half arrived (its last line, the self-proof, is missing or wrong) | "Still arriving": not applied, not remembered, no mark; the previous applied standing stays; retry at the next sync (6.3) | None |
| Corrupt or unsafe standing (bad hash, bad id, bad stamp, a number that is not finite) | Refused whole with the file and reason logged; the previous applied standing stays | None locally |
| One of the player's own flights cannot be read for the export (locked, damaged, inert) | Its last shared rows go into the new standing unchanged; the other flights are shared as usual (6.3) | None |
| Cloud placeholder payload (not downloaded) | The copy step brings it into the local race directory, and the game reads only that copy. With the copy worker the download happens outside the game's frame loop. In the main-thread form, which is built first, no import runs during a flight; Parsek first asks the sync program to keep the race folder on this PC and reads what is there; a file still online only after a few checks is opened, within the poll's time budget and with its open time logged, and that open can stall the Space Center or the Tracking Station (15.9; the worker is open: question Q-18, section 13). The status text says what is still arriving | None; slow |
| Rival cache deleted or damaged | Rebuilt from the folder at the next sync | None; the witness log restarts, so earlier changes to a rival's history can no longer be noticed by this machine |
| A rival standing changed after it was seen, or its chain does not connect | Not applied; the last good state stays and keeps scoring; the window says files in that player's folder were changed, with the reason; that player's own game repairs it at its next sync, and once it is repaired it applies and the mark goes | None |
| The local player's subfolder was changed by someone else | Files this game wrote are put back; a standing it did not write is superseded by a fresh one with a note (7.15); one on-screen message. The same files changed again after two put-backs: the game stops sharing and says that two computers write the player's files (8 case 3; owner, 2026-11-15); Sync now or the next load tries again | None |
| A save from before a merged flight is picked in a Load window, or F9 would open one | Not loaded: the game goes on as it was, with one message (7.16) | None |
| An older save comes back in another way (by hand, from a backup) | The rival store is unaffected; once the player does something new there, the next export is a fresh snapshot of that state (7.5); one message says how many shared flights left the game | The dropped flights leave the race, as they left the save |
| The local race directory beside the save is gone | Settings asks for the shared folder again; the own mirror is rebuilt from it before anything is shared, so every date keeps the standing it first appeared in, and then the rival cache | None; the witness log restarts |
| The save was restored from an older backup | Plays on; numbering continues from the folder; the next export is a snapshot of the restored state | Flights made after the backup leave the race |
| Race manifest missing from the folder | When the player's own subfolder is there, their game puts `race.cfg` back from its local copy once two polls missed it; every player's game does, not only the creator's. In a folder with neither, the save keeps playing on its `RaceLink` (sites, ladder, mode) and sharing pauses with a status note: it is a wrong or a fresh folder (7.2) | None |
| A rival's file is too large, or unpacks to more than it declares | Refused with the reason, and it stays refused after a scene load, until the file changes; the last good standing stays (6.3) | None |

Default-safe throughout: when in doubt, do not apply the rival's new state, keep the old one,
and say exactly why.

---

## 10. Logging

Per the standing convention (`[Parsek][LEVEL][Subsystem] message`), with batch counters for
per-item loops. One plain tag per subsystem, never a nested form: `Race` (mark, setup,
gate), `RaceSites` (move, patches, scenery), `RaceLaunchGuard` (refused launches),
`RaceExport`, `RaceSync` (every sync, import and poll line), `RivalStore`, `RivalLane` (the
rival ghost lane), `RaceBoard`, `RaceStats` (the reading of the own flights and the numbers of 7.13), `RaceLooks`. A race file that logs under a tag not on this
list fails a source gate. The race sync messages are posted from one place, the sync
driver, which logs each as `[RaceSync] Message posted:`.

Logged at Info: race created or joined; each export (seq, counts, digest); each applied rival
standing (player, seq, recordings added and removed, milestones); every holder change; site
application and removal with coordinates; every refusal with its reason. Guard skips and
per-rival poll results at Verbose, rate-limited where they repeat.

---

## 11. Test plan

**Ground up, tested in parallel** (owner, 2026-11-15: "i would rather we work from the ground
up while testing in parallel than building everything and only then starting to test"). Each
layer is proven as it is built, never in a test phase at the end. A feature merges with its
unit tests and names its proof (a headless test class, an in-game category, a lane), and the
test tooling that proves a feature lands with it, at the latest one wave after it. The work is
cut into milestones, each a small slice of the product plus the tooling that proves it, with
an exit proof: named headless suites green in CI and named lanes green on the owner's PC. The
milestones, their exit proofs and the rule that governs them ("Testing in parallel") live in
the plan, `docs/dev/plans/multiplayer/README.md` and `task-index.md` section F; section 14
says how the phases map onto them.

**Three test rings.** Every rule is proven in the innermost ring that can reach it.

1. *No game running.* A fake shared folder and fake clocks: every sync, exchange and scoring
   rule is a unit test, and two simulated machines exchange standings and compute one board.
   Runs in CI on every pull request (the unit tests below).
2. *Auto-flights against a generator-built rival folder.* One real game on the owner's PC
   flies a lane while the harness stages a rival folder the generator wrote (Fixtures,
   below). It proves import, rival ghosts, the board and the window in the real game, and the
   faults a real flight cannot make: conflict copies, edited files, a same-second tie, the
   end-date arithmetic.
3. *Two real saves in one install.* Both sides of the race are real games. In turn: one copy
   of the game flies player A's lane, then player B's, each lane staging the shared folder
   the previous one left. Paired: two copies of the install (the harness's install slots)
   fly at once and write one shared folder.

**Unit tests (pure, headless; ring 1).**

- Standing codec round trip; refusal of bad ids, stamps and hashes; a standing cut anywhere is
  "still arriving" by its self-proof line, never applied and never marked as changed.
- The shared copies: no point of a shared trajectory holds funds, science or reputation in either
  recording format, two saves of one unchanged flight give one name, and over the committed
  career saves no shared file holds a roster name outside a planted flag.
- A flight whose file cannot be read keeps its last shared rows and its `since` numbers; a
  discarded one leaves.
- Stamps: a lower stamp under a higher number is a good chain; the wrong-clock evening of 6.5;
  the one share written when the newest stamp lies in the future; two changes, seen before and after
  the end date, in one share: it is dated after it.
- An older save opened, walked through three scenes and left: nothing is written; flown on in: one
  share withdraws.
- A file that was bad while only one of two players looked, then repaired: equal boards, no mark.
- The race freeze: no writer of race data and no import runs during a Mission Rewatch or while
  Parsek is off, and the first tick afterwards does.
- The race gate: a race save with Parsek off still has its mark, and is not active.
- Tools: a cheat before and after a rewind gives the mark with the cheat's own date; the three
  teleport buttons are refused and leave no mark.
- Latest-complete-standing selection, including incomplete newest and seq gaps.
- Slot and look assignment, and the simultaneous-join rule.
- Milestone table derivation from a ledger with rewinds, Re-Fly supersedes and discards.
- Board derivation: holders ordered to the exact second, including two dates on one game
  day and two dates either side of midnight; one share test of the very same second (exact
  twelfths, nothing rounded); an unverified or tool-marked date earlier than a scoring one
  is shown, holds nothing, and under no retakes blocks nobody; the calendar changes the
  displayed dates and no holder; the end date cut; level total points name joint winners; a
  manifest whose `dateUnit` is not `SECOND` is refused.
- Difficulty disclosure: a changed setting is named by the mark; an unchanged save carries
  no mark. The nine progression settings are set back to the race's values on load and when
  the stock window applies.
- The race content table: the shipped table reads back the same under any culture; each
  kind of difference (a node's cost, a parent, the any-or-all flag, a counted part's node,
  an entry cost in Career with the bypass off and not in Science, an upgrade, an experiment
  value, a body multiplier, a gameplay value, a variant's value) is found and named; a
  cosmetic change, an extra branch holding no counted part, and a counted part this install
  lacks are not differences. With "allow play without scoring" off a difference refuses the
  join and the load and the save is untouched; with it on the warning shows, the flights
  recorded while it differs fail the test of 7.8, a changed counted part on a flight scores
  0, and a node bought meanwhile marks the save from its date for good.
- Gameplay mods: which folders are listed; a missing mod of the game and an installed one that is not the game's
  refuse the create, the join, the start over and the load in both states of "allow play without
  scoring", and a visual mod never does; the table a game brings reads back as it was written, a changed one is refused, and
  a part of a mod of the game scores and passes a rival's import.
- Counted parts: every name in the shipped table is in dot form; the path walk marks a date
  for a part on the named recording, on a chain predecessor, on a split ancestor, on a
  merged vessel from the merge on, and for an attach event from its time; a sibling, an
  absorbed partner's earlier history and a launch clamp mark nothing; a standing whose
  `UNCOUNTED` children disagree with its payload is not applied.
- The one scoring test: each reason alone makes a date fail, the reasons combine in the
  hover, and a failing date neither holds nor blocks under "no retakes".
- Test games: a date whose only mark is the test-tools mark scores in a test game and fails
  in a normal game; in a test game every other reason still fails it; the mark stays in
  the standing and the hover either way; a manifest without `testGame` reads as a normal
  game; the setup dialog's create path cannot write the key; a recording started while the
  command seam is armed carries the test-tools mark from its first second.
- Verification: a date inside the named recording, inside a sibling recording of the same
  tree, on a boundary within the tolerance, outside every range.
- The no-retakes rule over standing histories: blind dates, a date improved after seeing, a
  rival's claim that later disappears, a seen rival date that itself won nothing still
  blocking, a late joiner, export-before-import in one tick.
- What is kept: the pruning rule never drops a standing the final score or the no-retakes
  rule still needs, nor payload such a standing names.
- Leftover windows: a vessel flown again, recovered, deleted; a debris end state.
- The launch-area predicate: positions inside, outside and on the margin of each pad and
  runway of the site table; flags.
- Public-state digest: unchanged state exports nothing.
- Tamper evidence: a changed or renumbered rival standing is refused with its reason and the
  last good state kept; a pruned one is "history incomplete" and not a change; a broken
  chain; a receipt that contradicts a file; the own subfolder is restored after a foreign
  edit; an unknown newer standing in the own subfolder is superseded with a note; a restored
  backup continues the numbering.
- Same files, same board: the board computed from one untampered folder on two machines
  running the same build, with different arrival orders, calendar settings and installed
  bodies, is identical.
- A changed file: the machine that saw the real standing keeps it, scores it and marks the
  folder; a machine that never saw it applies the changed one and shows the receipt
  disagreement; after the writer's heal both boards agree.
- Two dates for one milestone: the earlier one tool-marked or blocked, the later one counts;
  a tool first used at or before the date in an earlier recording of the same tree marks
  the date, and a tool first used after it, in a later recording or later in the same one,
  does not.
- Debug completions: a milestone date the standing lists as completed from the debug menu
  is not on the board, the next player holds, and the player carries the mark.
- The keep rule after the end date: a date the last pre-end standing lists and the latest
  standing dropped still has its `since` standing; a pre-end standing whose payload the
  save has since rewritten is completed from the own mirror.
- Cost: building the rival store opens no trajectory or vessel payload file (`.prec`,
  `.craft`); it reads the standings and the rival tree files only.
- A late join: slot and look taken from what is free, no change to the existing players'
  state, the no-retakes rule for a player who has seen everything.
- The isolation test of 6.4 (byte-identical ledger walk and save output with and without a
  rival cache).
- The grep-audit and module-layer gates of 6.4.

**In-game tests** (rings 2 and 3; new categories, each in one scene and hosted by one harness
lane, which hosts several categories: RACE-9 the Space Center ones, RACE-10 the flight ones,
RACE-11 the Tracking Station ones, SITES-3 the editor one, SITES-2 the one for a single-player
save loaded after a race save): the working space center at each of the four sites (pad and
runway spawn, Space Center scene, recovery distance); terrain height at fixed sample points of
all four patches equals the site table; scenery present and inert; sites removed on leaving
the race save; looks applied to own roster and to an EVA ghost; the suit buttons of the stock
suit picker greyed with their reason and the suit choice refused in a race save, with the
helmet, neck ring and suit light still free, and the picker untouched in a single-player save;
stock's "allow other launch sites" option greyed with its reason in a race created without the
shared sites; a rival flag is readable and it is not a vessel; a rival leftover has no
colliders; a rival ghost crossing a sphere of influence and landing leaves the local progress
and ledger unchanged; a rival relay is not a CommNet node; a vessel standing on a scenery pad
is not "at the launch pad" and gives no building science; an EVA ghost recorded in a suit this
install lacks is still drawn.

**Harness lanes** (the race lanes of the lane table in the plan's `test-and-harness.md`: the
race and site lanes, the two scripted players' lanes and the integration variants below). One
PC plays both sides: in turn, against a shared folder the harness stages inside the game
instance, or on two copies of the install at once, against a folder under the harness's own
automation directory outside both copies (`automation/rs/<run>/<group>/`). The harness touches
no folder outside that directory, so a folder elsewhere on disk is left to the play test. The
lanes drive the race through the command seam (`RaceSetup action=create|join`, `RaceCommand
action=status|set-folder|sync|offline|online`, `ListHandles kind=sites|rivals|board|racetimeline`) and one
harness step that stages a shared folder. Every race lane loads at the Space Center; a spec
flies at most one mission and may run several single-category in-game batches, and per-site
values are read through `ListHandles kind=sites`.

Every flight the harness flies carries the test-tools mark, because the command seam is armed
from the game's start (7.12). The race lanes therefore play test games, made by the seam's
create step or staged by the harness's fixture writer (7.12), so their flights score: holder
changes, retakes and no retakes are proven live on real flights. Generator-built rival
folders, which carry no mark, stay for the faults and edges a flight cannot make. In a normal
game the same flights would score 0 and show the mark; the unit tests prove that rule, and the
owner's one normal-game flight (the owner's list, below) proves scoring in a normal game live.

- Player A creates a test game and flies to orbit; player B joins, syncs, and the lane
  asserts A's ghost launch from site 0, the board row (A holds it, with the test-tools mark
  in its hover), and B's untouched ledger.
- A generator-built rival folder in which B reaches the milestone earlier arrives; A syncs;
  the lane asserts the holder change and the message.
- A tries F9 and both Load windows with a save from before a merged flight: refused, and nothing
  changes (7.16; lane RACE-28).
- A save of the game is locked on the disk; stock refuses it with Parsek's readers off, and it opens from the Load
  window, with F9 and from the main menu with them (case 22; lane RACE-42).
- A's save from before a shared flight comes back by hand (the test seam's own load, which meets no
  rule); B syncs; the ghost and the row are gone.
- A rewinds to before a rival's flight: the rival's ghosts are still there (edge case 8).
- A race save, then a single-player save in one session, through the main menu and through
  a load from inside the game: stock Kerbin restored. Two race saves with different home
  sites in one session.
- The whole-save isolation lane of 6.4: the same scripted session with an empty and with a
  full rival cache produces saved games that match under a canonical comparison in which
  only listed time values may differ, each with a written reason; two flown sessions never
  land on exactly the same times, so byte identity is proven headless only (owner answer to
  Q-13, 2026-11-16).
- Optional, on the operator's PC: two game copies writing one shared folder at the same
  moment, paired by the harness's parallel runner (open: question Q-25, section 13).

**The two scripted players** (owner, 2026-11-15: reuse the flight tests and missions already
built to automate one player, and build a similar playthrough for another player at another
site). The harness already holds a scripted career campaign: a chain of lanes, each starting
from the save the previous one left, that creates a Career game, accepts the first contracts,
hops a Flea, reaches orbit and comes back, flies by the Mun, orbits it, brings home Mun
science and lands on the Mun with an EVA and a flag. It becomes two automated players:

- *Player A* flies that campaign's missions as they stand, in a race save at site 0 (the
  stock space center, where it was first flown, so none of its pinned values move).
- *Player B* flies the same missions, craft and research order in a second save of the same
  race, at another site (in a second seat at the stock site until the sites exist), re-timed
  so firsts trade. A schedule table sets each launch's game date, and rival dates for one
  milestone are at least one Kerbin day apart: B takes the first orbit, A takes the Mun
  flyby back, B retakes Mun orbit by a rewind. B stops before the Mun landing, the stage
  whose flights vary most.
- Every lane of both players, the first ones included, is generated from the campaign's
  lanes and the schedule table, adding the race steps; nobody writes or copies one by hand.
- Each player stage is its own lane, which stages that player's latest save and the shared
  folder the previous lane of either player left. The lanes alternate A, B, A, B on one copy
  of the game, or run pipelined on two copies, one stage apart.
- A *board oracle* checks every stage: it derives who should hold each milestone from the
  stock award lines in both players' logs and compares that with the board the game reads
  out (`ListHandles kind=board`).

The players grow in stages, each joining one milestone's exit proof (the milestone labels are
the plan's, section 14):

| Stage | What it proves | Exit proof of |
|---|---|---|
| S0 | A campaign save loads as a race save at site 0 and in another seat; a chain runner replays the campaign from its committed saves | MS-1a (runner), MS-1b (race save) |
| S1 | One first changes hands, without ghosts | MS-1d |
| S2 | Each player sees the other's ghost | MS-1d |
| S3 | Player B flies from another site | MS-2 |
| S4 | A first retaken by rewind; the same moves blocked in a no-retakes race; nothing shared during a Re-Fly against a rival, and the merge replacing the shared flight | MS-8 |
| S5 | Both careers to the Mun, the board oracle checked at every stage | MS-10 |

What is exact and what is windowed:

- *Exact:* the holder of every milestone row; the order of the holder changes, each holder
  change logged once; each player's points (counted in twelfths); the set of rival
  recordings imported; the "seen first" blocks; nothing shared while a Re-Fly is open; no
  rival id outside the race directory; the ledger ground truth with no hard failure.
- *Windowed:* every game date. A launch follows a warp to a scheduled time and lands near
  it, not on it, and a flight's length varies by minutes, so a date is asserted between its
  scheduled time and that time plus the stage's budget. Holders stay exact because rival
  dates for one row are a Kerbin day apart, more than any of that variation.
- *Headless only:* a same-second co-holder, which needs two flights to reach a milestone in
  the same second.
- *Paired copies at once:* only what does not depend on arrival order: both boards equal
  after a final rendezvous and sync, and a well-formed folder.

**The integration suite.** The same pair also proves that the race does not disturb what
single player does and that the two work together. Race variants of existing single-player
lanes are generated from them, keeping their pins and adding race steps (a sync after the
load and after each commit, a scan for rival ids that leaked into the save), each on a
campaign save with a rival folder staged:

- the rewind lanes: a milestone re-earned at an earlier date by a rewind (the board takes
  the earlier one); an older save from before a shared flight, brought back by the test seam (it
  leaves the race, once); a Re-Fly
  discarded and one merged (nothing is shared during it, and after the merge the replaced
  flight is gone from the standing); a warp at the Space Center across a committed future
  (no rival crosses into the local timeline or the ledger);
- the save-switch lane: a race save, then a single-player save, then back (the race world
  applied, cleared, applied);
- one supply-route lane: the route event log is never exported.

Each variant's save is compared with its single-player twin's under the canonical comparison
of 6.4, plus the leak scan: that is the "does not disturb" proof, and the added race steps are
the "works together" proof.

**Edge cases that had no proof.** Two cases of section 8 had neither a lane nor a headless
test, and plan tasks now cover both: a rewind keeps the rival ghosts (case 8; the rewind step
of the rival-ghost lane above), and a save opened with an older build keeps its race mark
(case 22; a lane that flies an older Parsek build against a committed race save on one PC, which since R7-11 has to
be a save without the lock: an older build cannot open one that has it).
Cases 39 to 44, added on 2026-12-22, are proven by the unit tests above and by in-game cells on
the race host lanes; sharing before and after a real rewatch is a step of the two-save lane.

**What only the owner proves.** One list, kept in the plan's `test-and-harness.md`, of what
only the owner's eyes or two PCs prove: the real sync programs (spike S8); clock skew between
two PCs; two operating systems; a race on two real PCs; how the UI feels (the menu, the
labels, the plaque, the camera); the frame cost with real sync programs running; and one real
scoring flight in a normal game, flown by the owner. Not on it, because one PC reaches them:
an install without the expansions (a harness profile without them), the older-build check,
and two installs (the install slot copies). The tasks for all of section 11 are in
`docs/dev/plans/multiplayer/test-and-harness.md`.

**Fixtures:** a synthetic shared folder builder (several players, standings and payload) next
to the existing generators, so import, the board and the window can be tested without a second
install. Committed shared-folder fixtures live in `harness/fixtures/race/`, not under
`harness/fixtures/saves/`, which a recursive fixture glob reads. The offline recording
analyzer never reads the rival cache.

---

## 12. Feasibility in KSP 1.12.5

Checked against the decompiled stock assembly on 2026-11-14 (the tech tree row on
2026-11-15). Signatures and field names are
reliable; bodies are obfuscation-noisy, so each item ends in what must still be proven in the
running game.

| Idea | Finding | Still to prove (spike) |
|------|---------|------------------------|
| Launch from another place | Stock has a launch-site mechanism: `LaunchSite` (public constructor) and `PSystemSetup.AddLaunchSite` (public); the stock alternate sites use it | Not needed for the home site if the working KSC is moved |
| Move the working KSC | `SpaceCenter` reads its position from its transform at `Start` (private latitude, longitude, surface normal); the flatten patch is a `PQSMod_MapDecalTangent` with public position, radius and absolute offset; the KSC is a `PQSCity`. KSCSwitcher and Kopernicus move all three on 1.12. A race moves the space center object and leaves the stock patch at site 0, adding the patches of sites 1 to 3 (7.3). What also caches the old place: the city's longitude rotation, the facility spawn points (`PSystemSetup.SpaceCenterFacility.SpawnPoint`, refreshed only on a level change), every reader of the space center's cached position (survey contracts, morning warp, records, random surface points, music) and `CommNetHome` | PROVEN 2026-12-22 (S4a, S4b), at a scene request, at all three sites: launch points within 1.35 m, recovery in full, moving back exact to the bit. A move inside a loaded scene fails. BUILT (R2-03 to R2-05) and flown at sites 1, 2 and 3 on 2026-12-23; 7.3 lists everything that follows the move |
| The Space Center camera at the home site | `SpaceCenterCamera2` finds its start position by a named transform under Kerbin's surface (`pqsName`, `initialPositionTransformName`), which is part of the KSC object that moves; `altitudeInitial` is public. KSCSwitcher resets this camera after a move | PROVEN 2026-12-22 (S4b): 55, 363 and 488 m off as stock leaves it, at most 1.2 m after lowering it by the height difference. One reading of 55.5 m at site 1 after a runway recovery was the dialog after it, which holds the camera still; the built version places the camera at once |
| Exact KSC copies as scenery | Kerbal Konstructs clones the stock KSC buildings at run time as static objects | PROVEN 2026-12-22 (S5): the hierarchy cloned at the fully built level, from each facility's last `UpgradeLevel.facilityPrefab` rather than the live KSC (which shows the local levels and registers duplicate ids), stripped of facility, click and destruction behaviour before `Awake`, the colliders kept without the tags stock reads. Costs in 15.13. BUILT (R2-06, R2-07) and flown on 2026-12-23: a craft stood on the pad of every copy |
| Same terrain in every game | The patch is data on a PQS mod; the same patch data gives the same heights | PROVEN 2026-12-22 (S5): 150 heights are the same to the last bit in every process and on two installs; a second machine is a cross-check |
| Dry land on the equator | MEASURED 2026-11-14 (`docs/dev/research/kerbin-equator-survey-2026-11-14/`): half the KSC latitude is dry, and there is dry ground within 3.4 degrees of each ideal point, at 135 m, about 520 m and about 675 m. The eastern quarter point itself is open sea. No fine survey grid covers the three spots (the fine step is about 262 m) and no survey row is at the KSC latitude (-0.074) | Site height is decided (natural height). None: S1b's scan of the KSC latitude (2026-12-23) settled the places, each with a dry footprint (7.3; site 3 is now at 716 m) |
| KSC science at every site | Building mini-biomes are tag-based (`MiniBiome`), so they should follow the buildings. Stock names the landed-at place from collider and trigger tags (`Part.SetLandedAt`), and the experiment biome reads that name first (`ScienceUtil.GetExperimentBiome`), so the KSC area is named by tags too; the survey's biome read finds no KSC biome at the KSC's longitudes | PROVEN 2026-12-23 (S2, flown at sites 1, 2 and 3): the pad and the grounds read `LaunchPad` and `KSC` at the moved site, a scenery copy gives none; no biome override is built |
| The shared launch sites | All stock alternate launch sites belong to Making History; a game without it has none (`LaunchSiteExclusionZones` already checks for the expansion) | None; it is a race setting (7.3) |
| The race mark survives an older build | Stock holds each scenario node as data and writes it back; a node whose module type is not installed is kept the same way (decompiled, 2026-12-22: `Game(ConfigNode)`, `ProtoScenarioModule(ConfigNode)`; 6.2) | None by a spike; an in-game test saves and reloads the mark |
| Four stock looks | `ProtoCrewMember.KerbalSuit` has Default, Vintage, Future, Slim; Vintage and Future belong to the DLCs; per kerbal the suit, the combo id and the light color are saved | S3: confirm each look in game and pick the four UI colors. The suit picker's one opener and its suit, helmet and light controls are known by decompile; the task that blocks the picker (plan, looks phase) re-checks them and proves the block in game (7.4) |
| Stock-like replacements | Mods add suit sets with `SUITCOMBOS` config nodes (suit type, gender, textures, sprite); stock supports this since 1.10 | Not needed (S3, 2026-12-23): the base game brings the base suit in orange and blue too, and those stand in for the vintage and the future suit (7.4). A machine without the DLC loads a DLC suit as the base suit and writes it back so |
| Look on ghost kerbals | Parsek builds EVA ghosts from the stock EVA part model | S3: apply a suit texture to the ghost |
| Start New asks first | Stock's Start New button is `MainMenu.newGameBtn`, a public `TextProButton3D`; stock sets its public `onTap` once, to its private `NewGame`, which opens the window that picks the game type (decompiled, 2026-12-22). No entry is added to the menu | PROVEN 2026-12-22 (S6): the window opens in place of stock's, takes arrow keys and Enter, Singleplayer leads to stock's own window unchanged, and the menu sleeps behind it and wakes on every way out; the pages fit at UI scale 1.5 and 2 |
| A Parsek window that looks like stock | Stock's own UI skin, `HighLogic.UISkin`, is a list of styles, each a sprite with borders, text colors and sizes per state; Parsek's windows draw with `HighLogic.Skin`, an older and plainer skin (decompiled, 2026-12-22) | PROVEN 2026-12-22 (S6): the skin is copied in 6 to 10 ms and takes 0.19 MB; the on/off switch comes out too big and looks off when it is on, to be fixed by the window's task |
| Create a save from code | `GamePersistence.CreateNewGame(name, mode, parameters, flag, scene, facility)` is public and is what the stock New Game dialog calls | PROVEN 2026-12-22 (S6): a game is created from the dialog with the edited difficulty, a bad folder is refused and leaves no save, and Continue returns to the game. The stock difficulty panel opens from the dialog and hands back every change; the object it hands back is the one to use, because a preset or Cancel replaces the one it was given |
| Milestones in every mode | `ProgressTracking` is added to every new game, Sandbox included; Parsek's recorder writes a milestone event in every mode | None |
| Readable rival flags | `FlagSite` exposes Read Plaque, Take Down and Pick Up as separate part events, but a real flag is a saved vessel whose placed state re-enables taking it down, and the plaque is readable only from within 2 m on EVA. A replica (flag model, click target, the stock plaque dialog) avoids all of that. The stock `flag` part has a prefab with its model, which stock's `FlagSite.CreateFlag` instantiates, so the replica is an ordinary ghost clone; the dialog's entry `FlagPlaqueDialog.Spawn(string, string, Callback)` is public, static and shows the text it is given (decompiled, 2026-12-22) | S7: look at the clone; open the stock plaque dialog with supplied text (if it cannot, one small Parsek popup, owner 2026-11-15, 7.7); decide the click range |
| Launch areas stay clear | Parsek already retires a flight that ends parked on the KSC pad, the runway start spot or a stock alternate site (50 m circles: the KSC pad and runway start spot are read from the live space center by `LiveHomeSpaceCenter`, the other launch sites are read from `PSystemSetup` by `LaunchSiteExclusionZones`); a rival end state is only a ghost, so not showing it is a filter at the rival store | None: the pads and runways move with the space center (S4b), whose places are settled (S1b) |
| Cheat disclosure | `CheatOptions` holds the stock cheat switches as public static fields; hack gravity is not one of them but the state of the `HackGravity` debug widget, whose switch Parsek refuses. The stock teleport buttons are refused in a race (7.12). The debug menu's ACTIONS (set orbit, set position, add science, unlock technology, max tech, max facilities, the console's currency sets) are not switches, no "fill resources" action is among the 1.12.5 cheat types, and Max Progression and the console complete milestones through `ProgressNode.CheatComplete()` | Settled by S9 (2026-12-23): a mod sees all it could press, and every completion. Left: the comet tools, not measured |
| One tree and one set of part values in every game | `GameParameters.CareerParams.TechTreeUrl` names the tree file (default `GameData/Squad/Resources/TechTree.cfg`), but stock's `RDTechTree.LoadTechTree(path, list, loadFromDatabase)` reads the game database's `TechTree` nodes first (`GetTechNodesFromDB`, which takes every such node) and the file only when there are none, so a tree mod that patches the database wins. A node's keys are `id`, `cost`, `anyToUnlock`, `hideEmpty` and `Parent { parentID }`; a part's are `AvailablePart.TechRequired` and its entry cost (`entryCost`, through the public static `AvailablePart.EntryCostGetter`). Part upgrades are `PARTUPGRADE` nodes (`PartUpgradeHandler.Upgrade`: `techRequired`, `entryCost`), named from a part module's `UPGRADES`. Experiments are `EXPERIMENT_DEFINITION` nodes (`ScienceExperiment.baseValue`, `scienceCap`, `dataScale`); a body's multipliers are `CelestialBody.scienceValues` (`CelestialBodyScienceParams`). `PartLoader.LoadedPartsList` is public and holds every part at the main menu, its name already in dot form and its `partUrl` naming its folder (`SquadExpansion/MakingHistory`, `SquadExpansion/Serenity`) | PROVEN 2026-12-22 (S6): the tree read at the main menu equals the R&D building's (63 nodes), and the check there found a planted tree change and a planted part change and nothing else. ReStock leaves cost, mass and thrust alone but moves the attach points of four stock parts and changes a few modules, and both versions count (owner, 2026-12-22, Q-27, 13.A). ReStock+ adds 124 parts and also changes three stock ones (one tank's cost and fuel, one engine's gimbal range, a decoupler on the escape tower), so the table keeps every known version of a part. 36 stock parts have variants that change values, 61 with ReStock+. BUILT 2026-12-22 (plan task R1-19) and proven on a made-up game; left: the three dumps on the owner's PC that make the first table |
| Joining later | Nothing game-side: a join writes one new subfolder; all four sites exist in every game from the start | None |
| Noticing edited files | Hashes, a chain and a local witness log need only file reads and a hash function, which the recording sidecars already use | None for the simple version; for signed standings, spike S12 (optional) proves the runtime's signing classes work inside KSP |

---

## 13. Open questions

### 13.A Decided by the owner after the reviews

D1 to D5 were asked as decision cards on 2026-11-14 and all answered the same day; section 0
records them as rulings; D1 was replaced on 2026-11-15 (row Dates). The rows after them
are the owner's answers to questions the implementation plan raised
(`docs/dev/plans/multiplayer/design-corrections.md`, part 2, where the numbers come from),
the owner's rulings on versions and on the branch, and the decision cards of 2026-11-15
(the setup choices and the smaller choices that were designer choices before). Of these
rows only Q-03 still waits for the owner: its timing is decided, and it is asked when spike
S8 is about to run (listed again at the end of 13.C).

| Id | Question | Proposal in this document |
|----|----------|---------------------------|
| D1 | How finely are game dates compared, and what does a tie give? | DECIDED 2026-11-14: whole game days; players tied on a day split the points. REPLACED 2026-11-15 by the row Dates below |
| D2 | May a player hold flights back and share them at the last moment before the end date? | DECIDED 2026-11-14: yes; the last standing stamped before the end counts (7.10) |
| D3 | Does a flight flown with cheat or debug tools score? | DECIDED 2026-11-14: no; shown, marked, worth nothing (7.12). A milestone completed from the debug menu outside any flight does not score either: it is dropped from the board and the player is marked (question Q-26, answered by this decision; 7.12) |
| D4 | The shared launch sites exist only with the Making History expansion. What does a race do? | DECIDED 2026-11-14: a race setting chosen by the creator; when it is on, joining needs the expansion (7.3) |
| D5 | Are a rival's buildings solid? | DECIDED 2026-11-14: solid, fully built, and the same in every game (7.3) |
| Q-03 | Which sync programs does the file-speed test (spike S8) cover? | DEFERRED BY THE OWNER 2026-11-14 ("leave this at the end, its an external dependency"): S8 runs last, after the race works end to end on a plain shared folder; the copy worker and the poll tuning wait for it. The question itself is asked when S8 is about to run (13.C, 14) |
| Q-04 | Do the two single-player launch pad fixes (a stored longitude wound past the date line; alternate sites read before they were built) land with the launch-area rule? | DECIDED 2026-11-14: fix both on main as their own work, outside this feature; they are on main, and every prerefactor stays behavior-neutral (14) |
| Q-05 | How long does the owner's PC fly to prove the ghost positioner change? | DECIDED 2026-11-14: a representative set of 18 lanes, one per way the positioner places a ghost, plus the daily tier; the full run of every lane happens once, at release (14) |
| Q-07 | Is the groundwork for the Watch camera on a rival flight built now or later? | DECIDED 2026-11-14: later; the Watch camera on rival flights is not in the first build (7.7, 14) |
| Q-08 | Does the Multiplayer menu entry stay hidden during development? | DECIDED 2026-11-15: no; it is always visible on the `multiplayer` branch, which no player sees before the final merge; there is no developer switch and no later change to turn it on (7.1, 14) |
| Q-09 | Who sets how long a race day is? | DECIDED 2026-11-15: the creator's own calendar setting at creation, shown in the setup dialog, with no field of its own. Since the row Dates it sets only how dates are displayed (6.6, 7.2) |
| Q-10 | What happens to a race save whose space center cannot be built? | DECIDED 2026-11-15: it is not loaded; one message, back to the main menu, the save untouched (7.3, 8 case 24) |
| Q-11 | A player turns on stock's "allow other launch sites" in a race created without them | DECIDED 2026-11-15: the race setting wins; launches from those sites stay refused and the option is greyed with the reason (7.3, 8 case 21) |
| Q-12 | One player writes the race folder from two computers at once | DECIDED 2026-11-15: the game puts its files back twice, then stops and says so on screen (7.15, 8 case 3) |
| Q-14 | Which firsts are announced on screen? | DECIDED 2026-11-15: only those where a rival is involved (beaten, lost to, or tied with in the very same second); a first no rival had reached shows only on the board (7.8) |
| Q-15 | Under "no retakes", does a rival date that is itself "seen first" still block? | DECIDED 2026-11-15: yes; any real, clean rival flight your game had seen blocks you, even one that won nothing itself (7.11) |
| Q-16 | Which messages appear after the end date? | DECIDED 2026-11-15: only final results: one "the race is over" message, and one when a late file changes the final score; later changes to the board of the present show in the window only (7.8, 7.10). While a later stage runs the game's messages come again (2026-12-28) |
| Stages | What comes after a win? | DECIDED 2026-12-28: the winner is final when everybody has synced or the next stage starts, whichever is first; the next stage starts when two players have chosen it; what was finished before an end counts for that stage however late it arrives, and can change its winner; a later one is won by the points gained in it, with the whole game's leader beside it; a dialog with three choices at the end (7.10, R7-16) |
| Q-17 | What does the creator get if the stock difficulty panel cannot be opened from the setup dialog? | DECIDED 2026-11-15: the full stock difficulty panel, with the four stock presets as the fallback if spike S6 shows the panel cannot be opened there; the manifest stores the full settings either way. S6 (2026-12-22): the panel opens there and every change comes back, so the panel ships (7.2, 12) |
| Q-21 | If the stock plaque window cannot show a rival flag's text, may Parsek show its own popup? | DECIDED 2026-11-15: yes, one small popup, the fourth new-window exception, only if spike S7 shows the stock window cannot (0, 7.7) |
| Q-22 | How is a rival's ghost labeled? | DECIDED 2026-11-15: owner name and color, in the ghost label and the map and Tracking Station lists; worded "Ana: Kerbal X" since 2026-12-23 (7.4) |
| Setup | What does the creator choose? | DECIDED 2026-11-15: the mode, once, for everyone; the difficulty with the full stock panel (the four stock presets if the panel cannot be opened there); an optional end date; "no retakes", off by default; the shared launch sites, off by default; the game's name; always four seats, no setting. None of it changes after creation, and the creator is then a player like the others (7.2, 7.3, 7.10, 7.11) |
| Difficulty | May a player change their own difficulty mid-game? | DECIDED 2026-11-15: yes, nothing is blocked (apart from the launch sites option, Q-11); a mark next to the player's name names the settings that changed (7.12). REPLACED for the nine progression settings by the row Progression settings below |
| Tools | How far does a cheat or debug tool mark its flight? | DECIDED 2026-11-15: every milestone the flight reaches after the tool was first used, also after it is switched off (7.12) |
| Rival ghosts | Targeting, CommNet, the Space Center view | DECIDED 2026-11-15: a rival ghost can be targeted like an own ghost; it is never a CommNet relay or control point; it does not show in the Space Center view in the first build, where rival buildings do (6.4, 7.7) |
| Leftovers | Which rival vessels stay as scenery? | DECIDED 2026-11-15: flyable vessels only (landers, stations, rovers, bases); rival debris is not shown or listed as a leftover (7.7) |
| Seats | Who may join, and what happens to a player who stops? | DECIDED 2026-11-15: anyone with the folder; no join password. A player who stops keeps seat and points, and nobody can remove a player (7.2, 8 cases 6, 7a) |
| Window | Where does the Space Race window open? | DECIDED 2026-11-15: in the Flight and Space Center scenes, like every Parsek window; not in the Tracking Station (7.13) |
| Suit | May players change a kerbal's suit in a race? | DECIDED 2026-11-15, against the recommendation: no; the race suit is locked, kerbals always wear the player's look, and the suit buttons of the stock suit picker are greyed with their reason and the suit choice is blocked in a race save; the helmet, neck ring and suit light stay free (owner, 2026-11-15) (7.4) |
| Dates | How finely are game dates compared, and what does a tie give? | DECIDED 2026-11-15, replacing D1: to the exact second of game time ("we should just compare exact second when the milestone is achieved instead of using this tie mechanism; it's simpler and more realistic"). The earliest second holds the first with full points; only the very same second is shared, its points split exactly; players level on total points on the final score are joint winners, with no tiebreak. A tiebreak by the second for same-day ties, ruled earlier the same day, is moot. The owner accepted the costs: seat luck on the first Mun and Minmus flights, the opening firsts to the quickest launch, a seen date beaten by one second (6.6, 7.8, 7.10) |
| Changed files | What does a hand-edited shared file do to its player? | DECIDED 2026-11-15: a neutral mark, "files in <player>'s folder were changed", visible to all; no points move; the last good state stays (7.15) |
| Folder entry | How is the shared folder location entered? | DECIDED 2026-11-15: typed or pasted into a text field in the setup dialog and in Settings, checked on Validate; no browse button, no folder picker (7.2) |
| Re-Fly | Is anything sent to rivals while a Re-Fly is in progress? | DECIDED 2026-11-15: no; sharing waits until it ends (7.5) |
| Versions | Which versions ship what? | DECIDED 2026-11-14: the refactored base build ships as version 1.0.2 ("1.1" in this document names that code structure, not a version); the multiplayer mode ships as version 1.1.0 (14). DECIDED 2026-11-15: 1.1.0 holds multiplayer only; the smaller single-player fixes made after 1.0.2 ship as version 1.0.3 |
| Branch | Where does the work land? | DECIDED 2026-11-15: on one long-lived `multiplayer` branch with sub-branches; main stays clean until one final merge (14) |
| Tech tree | How is the tech tree locked? | DECIDED 2026-11-15: every player scores under one tree; in the first build it is always the stock tree of the race content table Parsek ships (decision card "Always the stock tree"). CHANGED 2026-12-24 (decision card "Yes, parts and tech tree"): a game with a ticked gameplay mod has the creator's tree, captured at creation; without one it is the stock tree still. The card "Refuse to join or load" answered earlier on 2026-11-15 is now the Off state of the row Play without scoring (7.2) |
| Content table | What is the tree and part list compared with? | DECIDED 2026-11-15: one versioned reference table shipped with Parsek: the stock tree, and for every part of the base game, both expansions and ReStock+, its name, node, entry cost and a fingerprint of its gameplay values ("a reference list ... that locks part names and their stock values, same as for the tech tree nodes, so there's no cheating"); generated by a dev tool from a clean install; frozen per game (7.2). Since 2026-12-24 a game with gameplay mods brings a table of its own, made from the shipped one and the creator's KSP |
| Play without scoring | What does a game that differs from the table do? | DECIDED 2026-11-15: a creator setting, "allow play without scoring", ticked by default (decision card; since 2026-12-29 the strict choice is made at first, owner), fixed after creation. On: nothing is blocked; one warning, Continue or Cancel, before the create, join or load; flights recorded while the tree differs, and flights carrying a counted part with changed values, score 0; a node bought while the tree differs stops the save scoring from that date for good; the player shows as not scoring. Off: no race is created from the game, it does not join and the save does not load, with one message naming what differs. Parts of a set that is not ticked score 0 by what flew in both states, and no launch or research button is blocked in either. EXTENDED 2026-12-24: it is a choice on the page of the mods, "Others can play too, but do not score" or "Only players with exactly these mods can play", and other gameplay mods than the game's are one more difference it governs (7.2) |
| Gameplay mods | Which mods may a game be played with? | DECIDED 2026-12-24: the ones the creator ticks on a page of their own ("a new page with the list of all gameplay-altering mods with a checkbox for each"), all installed ones ticked at first (the designer's choice, as for the part sets), fixed afterwards. Their parts and tree score (decision card "Yes, parts and tech tree"), for each player who has exactly these gameplay mods. Everybody else may play without scoring or cannot play, as the creator chooses ("if players want to enforce playing with the same mods, they can do that. If they want to be relaxed and just allow other supported mods with scoring disabled, they can do that also"), which replaces the card "Cannot play until removed" of minutes before as the only answer. Kerbal Engineer and visual mods are never listed; Trajectories is (7.2). CHANGED 2026-12-29 (owner, on a plain list in place of the checkboxes: "yes, that's more reliable"): the game's mods are always all the gameplay mods the creator has installed, and who wants to play without one removes it from GameData first |
| Part sets | Which parts count? | DECIDED 2026-11-15: the base game's parts always; the creator ticks Making History, Breaking Ground and ReStock+ separately at creation, fixed afterwards; a player without a ticked set has fewer parts (decision card "One checkbox per set", replacing the single "allow extra supported parts" toggle). The expansions are no longer always counted. The default: DECIDED 2026-12-22 (decision card "The ones the creator has installed"): the sets the creator has installed are ticked at first (7.2). REPLACED 2026-12-30 (decision card "All parts, same mods"): there is nothing to tick; who has the game's gameplay mods scores with every part they own. Edited parts of the game stay guarded, and a game made before keeps its sets |
| Q-27 | May players in one race mix ReStock and stock? | DECIDED 2026-12-22 (decision card "Both versions count"): yes. Anyone joins, with or without ReStock; ReStock's and ReStock+'s versions of stock parts score like stock's own, and small differences such as side-mounted engines or moved attach points are accepted (7.2, 7.15) |
| Parts by what flew | How is the part rule enforced? | DECIDED 2026-11-15: by what flew; a flight that carries a part outside the counted sets is marked and does not score, like a tool-marked flight (decision card "By what flew"). "No mod part is refused for being installed" holds unless the creator chose that only players with exactly the game's mods can play (2026-12-24, row Gameplay mods); the window lists such a milestone at its date with 0 points and names the parts in its hover (7.12, 7.13) |
| Later clean flight | Does a later clean flight score a milestone a marked flight reached? | DECIDED 2026-11-15: no, as for cheat tools; only a rewind and an earlier clean arrival does; the warning at launch is the protection (decision card "No, the launch warning is enough") (7.12) |
| Progression settings | May the settings that speed up progression change mid-game? | DECIDED 2026-11-15: no; the reward multipliers, the entry purchase bypass, part upgrades, resource abundance and kerbal experience are greyed once the game is created; the other difficulty settings stay free and shown (decision card "Lock them") (7.12) |
| Test games | Do games the test harness creates score despite the test-tools mark? | DECIDED 2026-11-15 (decision card "Let games created by the test harness score despite the test tools mark?", answer "Yes, as labelled test games"): only the test tools make a test game: the command seam's create step, or the harness's fixture writer staging a race save before the game starts (`testGame = True` in the manifest, fixed at creation); never the setup dialog or any path a player can reach, a normal game never becomes one and a test game never stops being one; every player sees the race name followed by "Test game" in the Space Race window header and in the Join and Continue summaries; in it the test-tools mark alone does not stop a flight from scoring, the mark is still recorded and travels, and every other mark and rule applies; a normal game is unchanged. Replaces the designer's choice Q-24 (6.1, 7.2, 7.12, 7.13, 11) |
| Q-01 | Do the spikes run on their own copy of the game? | DECIDED 2026-11-16: yes, on separate copies, not on the owner's game and not on the harness copies |
| Q-02 | Is the spike branch kept on GitHub? | DECIDED 2026-11-16: yes, pushed and kept, never merged |
| Q-13 | How must the two saves of the "rivals change nothing" lane match? | DECIDED 2026-11-16: identical except for a fixed, listed set of clock values (6.4, 11) |
| Resumed | Does the work go on? | DECIDED 2026-12-21: yes |
| Merging | Does each task ask before it is pushed and merged? | DECIDED 2026-12-22: no; branches named `mp/...` may be pushed and merged into `multiplayer` after a review and green tests, from now on (decision card "From now on") |
| Start New | Where does a player choose multiplayer? | DECIDED 2026-12-22: in a new window that Start New opens, Singleplayer or Multiplayer, before the window that picks the game type. It replaces the separate main menu entry of 2026-11-14, which is not built (7.1) |
| Stock look | What do the multiplayer screens look like? | DECIDED 2026-12-22 ("the UI should look like stock KSP"): the new window and the setup dialog, both stock popup windows. The Space Race window looks like the other Parsek windows since 2026-12-29 (7.2, 7.13) |
| Reopening | Where is a saved multiplayer game reopened? | DECIDED 2026-12-22 (decision card "Also under Start New, Multiplayer"): from stock's Resume Saved, and from a Continue page under Start New, Multiplayer (7.2) |
| Loading | Which saves may a player load in a running multiplayer game? | DECIDED 2026-12-24 (in words, on a decision card): only one of the current flight, as long as it is not merged; no creator's option. A load of an older state would take back flights, flags and firsts that the others already have, and loading back and forth would make every board jump (7.16) |
| Debris | May debris pile up in a long game? | DECIDED 2026-12-26 ("we should enforce having the auto-deletion of debris option on, so that the game does not slow down"; decision card "100 for everyone"): stock's Max Persistent Debris is at most 100 in a multiplayer game, no creator's option; a player's lower number stays (7.12) |
| Same-moment joins | Two rivals join at the same moment and get the same space center? | DECIDED 2026-12-22 (decision card "The later one moves before first launch"): the later one, by an order every game agrees on, moves to the next free site before their first launch; after it both keep the site (7.3) |

### 13.B Chosen by the designer, for the owner to overrule

Smaller choices the reviews forced. Each has one sensible answer under the rulings already
given, so they are written in as decided; any of them can be reopened. The later rows were
taken while the implementation plan was joined; a row that names a question is one the plan
also put to the owner, and the design follows it until the owner answers (13.C).

| Choice | Where |
|--------|-------|
| Rival flags are plaque replicas (flag model plus a click target that opens the stock plaque dialog), not real flag vessels | 7.7 |
| An any-time replay viewer of rival flights is later; in the first build a rival flight is seen while the local clock is inside it, without the Watch camera (owner answer Q-07, 13.A) | 7.7, 7.13 |
| Under "no retakes": a block lasts only while the rival's claim stands, and improving your own date never costs you the date you had | 7.11 |
| Moving to a new PC is copying the save folder; the first version has no "start over in my seat" for a lost save (owner, 2026-12-29) | 7.2 |
| The 60-second standing-still rule is not in the first build | 7.7 |
| A rival's ship on a launch site stays in view while the rest of its mission goes on beside it (a pilot who walks about), an hour at most | 7.7 |
| Rival sites get no map marker (how the folder location is entered is the owner's, 13.A) | 0, 7.2 |
| Every file access is on the main thread first; one background worker that only copies files comes only with the owner's yes, as an exception to the no-threads rule, after spike S8, which runs last (question Q-18) | 15.9 |
| A rival's docking approach, or a kerbal beside its lander, is played from the stored body-fixed positions, not relative to the other vessel | 15.5 |
| A date that scores nothing (unverified, or flown with a listed tool) cannot hold a first and, under "no retakes", cannot block one; the next scoring date holds it (that a "seen first" date still blocks is the owner's, Q-15, 13.A) | 7.8, 7.11 |
| A standing in a race format newer than the local build reads counts as it states, marked "not checked here"; newer recordings in a standing the build can read only keep their ghosts from playing | 6.3, 7.8 |
| A changed file is refused only by the games that saw the real one; until its writer's game restores it, a game that never saw it can show a different board | 2, 7.15 |
| The tool mark (how far it reaches is the owner's, 13.A) is carried as a first-use date per tool on each recording and follows the flight across its cuts into recordings; a tool first used after a date does not reach back to it; scoring such a milestone takes an earlier clean flight after a rewind | 7.12 |
| A game that has just joined exports nothing until its first import is complete | 7.5 |
| The own mirror keeps payload until it is in the shared folder, and the last pre-end standing's payload for good | 6.3 |
| The playback catalog port stays in the `Recording` module; the rival lane is given an empty catalog (`RecordingPlaybackCatalog.None`), and there is no rival catalog type | 15.6, 15.11 |
| The line and label style (`PlaybackTrajectoryStyle`) and its engine arguments are base Parsek, built with the looks work and landed right after the engine prerefactors, before the rival lane's style source; rivals show in a neutral color until the player colors exist | 15.11, 14 |
| The trajectory decode change (P6) is built in parallel with the other prerefactors and merged when green, outside the window in which the ghost positioner change is proven by flights (question Q-06) | 14, 15.11 |
| Setup lives in Controllers (`ParsekRaceSetup`) behind an interface the UI declares; the UI does not create a save through the `RaceWorld` facade | 7.2, 15.4 |
| The race world is reconciled at every scene load request against the loaded game's mark, not only on the way to the main menu | 7.1, 15.7 |
| The whole-save isolation lane compares the two saves under a canonical comparison in which only listed time values may differ, each with a written reason; byte identity is proven headless (question Q-13) | 6.4, 11 |
| Where a DLC is missing, the vintage and the future look are stock's own orange and blue base suits, the blue one dyed in the player's color; Parsek ships no suit and adds none to the stock suit picker (answers Q-20, makes Q-19 moot; shown to the owner with the pictures of spike S3) | 7.4 |
| The first board of a session is compared with what the player was last told, so a first lost while the game was closed is announced once, at the next Space Center or Tracking Station; the load itself posts nothing (which changes are announced is the owner's, Q-14 and Q-16, 13.A) | 7.8 |
| What the race content table compares: the tree nodes (id, cost, parents, any-or-all, hidden when empty), each counted part's node and, in Career with the entry purchase bypass off, its entry cost, the part upgrades a part names, the experiment values and the body science multipliers, and each counted part's gameplay values; an extra branch with no counted part and a counted part this install lacks are not differences | 7.2 |
| The gameplay values are a fixed list (mass, cost, crew, resource capacities, engine, wing, parachute and heat shield values, torque, antenna power, generator and converter rates, heat limits, crash tolerance, drag fields, the same values in upgrades, module types); cosmetic fields never count; a variant that changes values has its own fingerprint; one more module of a kind the part has is a change, a module of a new kind is only named | 7.2 |
| Sandbox has no tree check, but the counted parts and their values still apply | 7.2 |
| An unknown content table id refuses the join like an unknown ladder | 7.2 |
| With play without scoring on, a flight recorded while the tree differs carries a mark like a tool's from its start, and a node bought meanwhile writes a dated save mark | 7.2, 7.12 |
| "Carries a part" is the vessel's path: the named recording, its chain and split ancestors, a merged vessel from the merge on (not the absorbed partner's history), attached parts from the attach, cargo from the first snapshot showing it; not a sibling vessel; launch clamps never count; names in dot form | 7.12 |
| The standing carries the uncounted parts per recording with their dates, the board reads only the standing, and each importer checks them against the payload, treating a mismatch as a changed file | 6.1, 7.12 |
| One test says whether a date scores, and the board, "no retakes", the final score and the hover all read it | 7.8 |
| A debug action that adds science, funds or reputation or unlocks technology, used outside a flight, marks the whole save from its date | 7.12 |
| A flight that starts carrying an uncounted part, or gains one later, gets one screen message naming the parts; the window counts the installed parts that do not count; nothing is marked in the editor | 7.12, 7.13 |
| A part whose mod is neither the game's nor a ticked set does not count whatever it does; since 2026-12-30 only in a game made before (owner: every part counts) | 7.12 |
| A part no table has counts when its mod is one everybody is free to have, else not; it is no difference that refuses or warns | 7.2 |
| A part the creator of a game with gameplay mods does not have stands in the game's table without values and counts as it is | 7.2 |
| What a gameplay mod is: a folder of `GameData` that Parsek's list names as one, or one it does not know whose configs or patches touch parts, the tree, resources, experiments, upgrades or planets; a folder it cannot judge is named and never held against a player | 7.2 |
| Strict is the choice made at first (owner, 2026-12-29; relaxed before); it also covers the tree, the parts and the physics settings; other planets are refused in every game (owner, 2026-12-29); the game's mods are all the gameplay mods its creator has installed (owner, 2026-12-29); the shared launch sites have one switch, stock's, in the difficulty panel (owner, 2026-12-29) | 7.2 |
| A game with gameplay mods brings its table as a file of its own, named by its hash; the physics settings and Kerbin stay the shipped table's, every other planet is the creator's, and an added planet has rows on the ladder by stock's formula (R7-17) | 6.1, 7.2, 7.9 |

Settled on 2026-12-22 by the review of the plan. Each follows from an owner ruling already given,
so none was asked; the owner can overrule any of them.

| Choice | Follows from | Where |
|--------|--------------|-------|
| A rival's ship has one map icon from the pad to the landing, on both maps, in the owner's name and color; no path line inside an atmosphere at first. This turns around what question Q-23 had assumed (nothing inside an atmosphere) | rival ghosts show "on the map and in the Tracking Station" (2026-11-15) | 7.7, 15.6 |
| There are no teleports in a race; cheats that add funds or science are allowed and end that player's scoring | "just have the teleport permanently disabled" (2026-12-29, replaces the rulings of 2026-12-08 and 2026-12-26) | 7.12 |
| A Mission Rewatch draws rivals as known when it started; no Watch, Focus or target on them; sharing waits for the return | the rewatch rules (2026-12-01); no Watch on rivals (Q-07) | 7.5, 7.7 |
| A cheat's mark travels with the cheat through a rewind | a tool marks everything after it (2026-11-15); a cheat keeps its moment (2026-12-11) | 7.12 |
| A standing is stamped with the PC clock as it is, but for a clock found to be slow after an end, and its number gives the order; no message about a wrong clock | the last standing stamped before the end counts (D2) | 6.5, 7.10 |
| The setup dialog says "Set this folder to always stay on this PC.", and Parsek asks the sync program for the same | the setup dialog and its texts (0) | 7.2, 15.9 |
| While Parsek is off, the space center and the race's held rules stay; only the race pauses | a race save never loads on stock Kerbin (Q-10) | 7.1 |
| A flight that cannot be read stays as last shared; milestones from days without Parsek score nothing | the replay is the proof (7.8) | 6.3, 7.8 |
| A race keeps the exchange format it was created with, whatever newer Parsek its players run | a race's settings never change after it is created (2026-11-15) | 6.3 |
| Nothing is imported before the player's own finished flight is out | "no retakes" blocks only what a player had seen (Q-15) | 7.5, 7.11 |
| Opening an older save withdraws nothing until the player plays on in it | a load that drops flights drops them from the race (7.5) | 7.5 |
| A save made at the Space Center does not load in a running game, even one that has every merged flight | only the current unmerged flight is loaded (2026-12-24) | 7.16 |
| After KSP itself crashed in a flight, that flight's quicksaves are refused once the restart merged it | a merged flight stays (2026-12-24); the ship is flown on from the last autosave | 7.16 |
| A flight's save that has more merged flights than the running game loads | after a KSP crash it brings back what was lost, and takes nothing away | 7.16 |
| While Parsek is off, a Space Center save with every merged flight loads too | the way out of a load fault is a load (7.1) | 7.16 |
| A share is dated by the newest change in it, never earlier | the last standing stamped before the end counts (D2) | 6.5, 7.5 |
| A refused file counts again once it is repaired | the same files give every player the same board (principle 4) | 7.15 |
| A player who has shared keeps the seat, whatever join time a late file states | nobody can remove a player (2026-11-15) | 7.3 |
| The first who chooses another stage proposes its end, 7 days to half a year ahead, and the second accepts it by choosing; of two proposals the earlier date holds; a stage that runs cannot be changed | the settings of a race never change (2026-11-15) | 7.10 |
| Each player names their own share that counts for a finished stage, once, and that word stands; a share that comes late corrects the result with one message | "if Bogdan ends up as the winner later, we change the results of stage 1" (2026-12-28) | 7.10 |
| At a later end only those who chose or synced in that stage are waited for | one who left long ago would hold up every result | 7.10 |
| "Finished" is landed and merged | a share carries merged flights only (7.5) | 7.10 |
| Of two new ends set at once the earlier one holds | the same files give every player the same board (principle 4); nobody's result is taken back by a later date | 7.10 |
| Two players start a stage for the whole game, and who comes later is in it | "the game goes on if at least 2 players sync and choose to continue" (2026-12-28) | 7.10 |
| A copy of a race save on the same PC shares nothing until the player picks it | one player writes one folder (7.15) | 7.2, 8 case 3a |
| Leaving a flight for the main menu gives the copy up to two seconds | nothing is lost by it, only sent sooner (7.5) | 7.5 |
| Any player's game puts a missing `race.cfg` back; the stop after two computers wrote one folder ends with Sync now | restore twice, then stop and say so (Q-12) | 7.15, 9 |

### 13.C For the play test and the phase plans

1. **The ladder's numbers.** The points follow stock (7.9). Open for the play test: moon flybys, and whether crewed
   and uncrewed firsts differ. The table leaves out the Sun and the surface of Jool, and has one "kerbal on the
   surface" step.
2. **The exact coordinates of the three new sites.** Decided 2026-12-23 by spike S1b's scan: the
   table in 7.3.
3. **Targeting rival ghosts.** Decided: allowed, like the player's own ghosts (owner,
   2026-11-15; 13.A).
4. **How deep verification goes.** The flight exists and covers the date (the first build),
   or also a check of the trajectory against the claim (7.15, step B).
5. **One-goal races.** Not planned (owner, 2026-11-15): a race is a whole game scored across
   every milestone (section 1), never a contest for a single one.
6. **Looks beyond four players.** Not planned: four sites, four looks.
7. **Launch area sizes.** 100 m around a pad, 50 m around a runway strip: measured with the
   sites.
8. **How far the first build goes against cheating.** The simple version of 7.15 (proposed),
   or also signed standings before a first public release.
9. **Recorded and AI opponents** (later). In a solo race the opponents hold firsts and can
   win (that is the challenge). In a race between people, does an added recorded opponent
   compete for firsts and the win, or only set the pace? A recorded opponent takes one of
   the four seats (it needs a site and a look).
10. **Two races on one install.** Nothing prevents it: each race save has its own mark and
    its own local race directory. Going from one race save straight to another with a
    different home site is covered by reconciling the sites at every scene load request
    against the loaded game's mark (7.1, 15.7); a harness lane drives it.

11. **A mark on uncounted parts in the editor.** Nothing marks them there today, because a
    mark would need a new owner exception to the UI rule; the owner can ask for one later
    (7.12).

**Owner questions still open.** Numbered as in
`docs/dev/plans/multiplayer/design-corrections.md`, part 2, which gives each its options.
Until the owner answers, the design and the plans follow the recommendation given here.
The questions the owner has answered are in 13.A.

- *Assumed as recommended; the plans already follow them.*
  - Q-25: two game copies racing on one PC is an optional operator lane (11).
- *Asked after a spike.*
  - Q-18 (S8): may the race copy files on one background worker? Recommended: yes if S8
    shows freezes over one second on a common sync program, otherwise no; the main-thread
    form is built first either way (15.9).
  - Q-19 and Q-20 (S3) are answered by stock's own suits (2026-12-23): the base game has a blue
    and an orange base suit, so there is no set to list in the picker and no art to make (7.4).
- *Asked at the end.*
  - Q-03 (before S8 runs): which sync programs does the file-speed test cover? Recommended:
    OneDrive plus Dropbox or Google Drive, plus an offline network share (13.A, 14).

---

## 14. Implementation phasing

The owner resumed the work on 2026-12-21. Each phase is independently testable. The mode
ships as version 1.1.0 (owner decision of 2026-11-14); the refactored build it stands on shipped
as version 1.0.2 ("1.1" in this document names that code structure, not a version). Version
1.1.0 holds the mode and nothing else (owner, 2026-11-15): single-player fixes made in the
meantime ship from main as 1.0.x. What is merged and what is left is in the plan's
`task-index.md`.

| Phase | Scope | Notes |
|-------|-------|-------|
| R0 | Spikes on the owner's PC: S1b (the exact spots of the three new sites, by a finer scan), S2 to S7 of section 12, S9 and S10 of 15.11, S11 (what one ghost costs per frame at race scale), S12 (hashing and signing inside the game's runtime; optional, for R7) and S13 (the results folded into this document). S8, the sync program speed test, runs last, after the race works end to end on a plain shared folder (owner answer to Q-03, 13.A). S1, the terrain survey, and the code inventory that sizes the prerefactors (`docs/dev/research/multiplayer-base-refactoring-2026-11-14.md`) are done | Answers, not code: site positions, scenery copies, suits, the difficulty panel, the plaque window, what a mod can see of debug tools. Retires the feasibility risks before any feature code |
| R0b | The prerefactors of 15.11, each its own change with no behavior change. The ghost positioner change (P2b) is one uninterrupted run of three pull requests: eight lanes after the second, a representative set of 18 lanes after the third, not every lane (owner answer to Q-05, 13.A). The trajectory decode change (P6) was built in parallel and is merged. The groundwork for the Watch camera on rival flights (P3b) is not in the first build (owner answer to Q-07). The two single-player launch pad fixes landed on main outside this feature (owner answer to Q-04), so every prerefactor stays behavior-neutral | Base Parsek ready for a second ghost lane; no player-visible change. Single player keeps passing every suite and lane; the feature then lands on prepared ground. P2b is the largest. The additions of 15.11 land with the phase that first uses them; A1 and the capture halves of A2 and A3 land in R3 with export, because a fact that was not recorded cannot be rebuilt later. The line and label style seam (A5) is base Parsek and lands right after P2c and P2a, before the ghost positioner change (P2b) begins, ahead of its race users |
| R1 | The race mark and gate, the race freeze (7.5), the Singleplayer / Multiplayer window behind Start New (there from this phase on; no developer switch, owner 2026-11-15), the setup dialog (create, join, continue), `race.cfg` and `player.cfg`, slot and look assignment, the race content table (with the dev tool that generates it), the page of the gameplay mods (owner, 2026-12-24), the part set checkboxes and "allow play without scoring", the mod, tree and part-value check at create, join and load with its refusal or warning, the locked progression settings and the launch warning. The creator's tree is everyone's reference in a game with gameplay mods (owner, 2026-12-24). `RaceCore` is registered (rule, layer, headless line, the forbidden edges whose two ends exist) in the commit that creates its first file, not ahead of it; `RaceWorld` and `RaceExport` register the same way with their own first files (the rival flight type, which can start on day one, and export in R3) | A race save can be created and joined; it plays like single player |
| R2 | The four sites: moving the working space center, the four terrain patches, the scenery copies, launch rules (with the greyed "allow other launch sites" option), removal on leaving the save, refusing to load a race save whose sites cannot be set up, science parity | Each player starts at their own copy of the KSC; single-player saves are untouched. The world of the race, still without rivals |
| R3 | Export (standings, payload, digest) and import (the copy step, rival cache, rival store), with the race calendar, the ladder and the milestone tables the standing's milestones need; rival ghosts in flight, map view and the Tracking Station, in a neutral color until R5; leftovers, readable flags, launch areas kept clear, the isolation gates including the whole-save lane, and the simple tamper evidence of 7.15 (chain, witness log, receipts, self-heal), with the uncounted parts per recording in the standing and their check at import. The Watch camera on rival flights is not part of it | "See your rivals": a player's flights reach the shared folder and show up for rivals as ghosts, leftovers and flags. Every file access is on the main thread |
| R4 | The board (dates compared to the exact second, 6.6), the Space Race window, holder-change messages | "Have a race" |
| R5 | Looks: own roster, the locked race suit and the blocked suit choice of the stock suit picker, ghost kerbals, the player colors on labels, icons and orbit lines (replacing R3's neutral color); the replacement suit sets | |
| R6 | End date and final score (level total points name joint winners), disclosure marks (naming the changed difficulty settings), the no-retakes house rule, missing-parts and newer-version notes, the uncounted-parts mark with its 0-point hover, the "not scoring" player mark and the count of installed parts that do not count. The copy worker (if the owner allows it, open: question Q-18, section 13) and the poll tuning wait for spike S8 and are the last pieces | |
| R7 | Hardening of 7.15, as far as the owner wants it: signed standings, the flight check (claim, teleport, sky, launch), the any-time replay viewer, the sealed-race house rule | Optional and not planned for the first build; the formats reserve room from R3 |
| R8 | Recorded opponents and the solo race (15.10): the `Opponents` folder, one more setup choice, a harness campaign that produces opponents | Optional and not planned for the first build. After R4, independent of R7; needs no change to R1 to R6 beyond the `kind` field and seat reservation they already carry |
| R9 | The Statistics and Records tabs (7.13; owner, 2027-01-02) | After R4 and R7-06; independent of R7 and R8 of this table. Planned and ruled |

The full run of every harness lane flies once, at release time, on the final state of the
work (owner answer to Q-05).

**The space center first.** Of all the spikes, moving the working space center (S4a, S4b) and
standing copies of it elsewhere (S5) came first, because that was the one part of the race with no
second choice agreed. They flew on 2026-12-22 and it works (7.3, 12). The menu, difficulty and skin
spike (S6) flew the same day and works too (7.2, 12).

**Built along a milestone ladder.** The phases R0 to R8 say what is built; the order in which it is
built and proven is the plan's milestone ladder (owner, 2026-11-15: work from the ground up while
testing in parallel, section 11). Milestone one, MS-1, is the skeleton, "two games, one folder, one
flight, one board", built in four steps: MS-1a, the test bench and the prepared ground; MS-1b, a
race save created and joined; MS-1c, the headless skeleton (two simulated machines, one board);
MS-1d, the live skeleton (a merged flight written to the shared folder, played as a ghost in a
second game, and the same board in both). Its tasks are taken first. Right after it comes MS-1e,
the first evening for two people: the Create, Join and Continue pages and the Space Race window
with its table, so that two rivals on two PCs can try the race before the rings are built (review
of 2026-12-22). The rings follow, each with its lanes: MS-2 the four sites, MS-3 edit evidence and
self-heal, MS-4 the rival world beyond flight, MS-5 messages and the finished window, MS-6 the
scoring rules, MS-7 looks, MS-8 the end date and no retakes, MS-9 sync tuning (spike S8, last).
MS-10, the capstone, flies both scripted careers to the Mun in one race (11). A milestone's tasks
draw on several phases. The milestones, their exit proofs and their tasks are in
`docs/dev/plans/multiplayer/README.md` and `task-index.md` section F.

**One branch.** All of this work, the prerefactors and the tooling included, lands on one
long-lived branch, `multiplayer`, cut from main when the owner gives the go. Every
change is a sub-branch with a pull request into `multiplayer`, and main is merged into
`multiplayer` regularly (after every release from main and at least weekly), so main stays
clean until one final pull request merges `multiplayer` into it.

The tasks of each phase, their dependencies, the waves in which they can run side by side
and what needs the owner's PC are in `docs/dev/plans/multiplayer/` (its `README.md` first).

---

## 15. Architecture

Owner ruling 2026-11-14: multiplayer is implemented "on the structure of the 1.1.x build", and
"lets really think about the ideal structure and architecture from the start, so we don't have
a lot to refactor later". This section is that structure. (That build ships as version 1.0.2,
by the owner's decision of 2026-11-14; "1.1" in this document names its code structure, not a
version number. Multiplayer itself ships as version 1.1.0.) It is written against the 1.1 module
map (`scripts/arch/modules.toml`, `docs/dev/arch/README.md`): one folder per module, five
declared layers (floor, model, features, presentation, entry), headless modules, forbidden
edges, static lifetimes, all ratcheted in CI. The names the implementation plans fix are
used as they are; other file and type names are proposals; the shape is binding.

### 15.1 The shape in one picture

```
 own save (model)                                         shared folder
 ERS / ELS, names,          PublicState      Standing      players/<id>/...
 leftovers         --(1)-->  (immutable) --(2)--> files  ======================
                                                              ||  sync service
 rival ghosts, flags,       RivalState       Standing        \/
 leftovers, board  <--(4)--  (immutable) <--(3)-- files   rival cache (local)

 (1) the ONLY read of the player's own model        (3) verify, chain, witness
 (2) pure: snapshot -> standing + digest            (4) the ONLY place rival data
                                                         becomes something visible
```

Data moves one way through four stages, and each stage hands the next an immutable value. No
stage keeps a reference into the previous one. That is what makes each stage testable alone
and what keeps a rival's data from ever flowing back toward the save: there is no arrow from
the lower row to the upper one, and the build fails if someone adds one (15.4).

### 15.2 Modules

Three new modules, plus a few files in existing ones. The folder is the module: every source
file sits in its module's folder, `Source/Parsek/<Module>/<Name>.cs`, and a file in the root
of `Source/Parsek` reds the architecture suite.

| Module | Folder | Layer | Headless | What it holds |
|--------|--------|-------|----------|---------------|
| `RaceCore` | `Source/Parsek/RaceCore/` | model | yes | The vocabulary and every rule: manifests, the standing codec and chain, the witness log, slot and look assignment, the site table and launch-area predicate (over plain latitude and longitude), the ladder, milestone-table and board derivation (from neutral rows, below), the house rules, the public-state digest, the sync pipeline as a pure function over ports (15.3), the Space Race window's row model (dates as numbers; the window's text is formatted in `UI`), and the text of the race's screen messages (plain words and integers; `RaceWorld` posts them and may not name `UI`). No game types, no stores, nothing above the floor |
| `RaceExport` | `Source/Parsek/RaceExport/` | features | no | The one reader of the player's own model. `RaceExportSource` turns ERS, ELS, the vessel identities and names into one immutable `PublicState`: recordings with date ranges and the names of their shared files, the milestone reach rows (as neutral rows: id, date, recording id, tree id), the leftovers and their lifetimes, the disclosure facts. Beside it, the projections make the payload files a standing names: the shared trajectory, ghost snapshot and tree file, with everything private left out (6.3). Nothing else lives here |
| `RaceWorld` | `Source/Parsek/RaceWorld/` | features | no (runtime-coupled) | Everything live that is not a read of the own model: the race session for the loaded save, its facade and the sync driver, the adapters behind the folder, transport and clock ports and the rival-cache half of the payload port, the rival store, the rival side of the ghost lane (loader, policy, leftovers, flags, map presence), the four sites (space center move, terrain patches, scenery), looks |
| (existing) `UI` | `Source/Parsek/UI/` | presentation | no | `SpaceRaceWindowUI`, `RaceSetupDialog`, the Settings section; drawn from `RaceCore` row models |
| (existing) `Controllers` | `Source/Parsek/Controllers/` | entry | no | `ParsekRaceMenu.cs` (the Start New window), `ParsekRaceScenario.cs` (the race mark's scenario module), `ParsekRaceBoot.cs` (the one handler of scene load requests, 15.7), `ParsekRaceSetup.cs` (create, join and continue a race save, behind an interface `UI` declares, 15.4), and the composition of the rival lane in each scene controller (15.6). The folder places them; no `modules.toml` edit is needed |
| (existing) `Patches` | `Source/Parsek/Patches/` | entry | no | Guards that must sit on stock entry points (for example a launch from a rival's site, the stock suit picker and the "allow other launch sites" option, 7.3, 7.4) |
| (tooling) `TestCommands`, `InGameTests`, `UI/Gallery` | | | | Seam verbs for the harness lanes (`RaceSetup action=create\|join`, `RaceCommand action=status\|set-folder\|sync\|offline\|online`, `ListHandles kind=sites\|rivals\|board\|racetimeline`, and one harness step that stages the shared folder), the in-game test categories, the window's gallery mock states |

Why three modules and not one: the 1.1 map assigns a module to exactly one layer, and
multiplayer has a half that is rules over data and a half that is Unity objects. Keeping the
rules in their own headless module means the whole race (export, import, tamper checks, the
board) runs in the unit-test host with a fake folder, and CI's headless ratchet stops game
calls from leaking into it. The third module exists for one reason: the map ratchets edges
BETWEEN modules, not between files of one module, so "exactly one place reads the player's
own model" can only be a build property if that place is a module of its own.

### 15.3 Ports: the pure core and its thin shell

`RaceCore` owns the logic and declares what it needs from the outside as small interfaces.
`RaceWorld` and `RaceExport` implement them. This is the house pattern (pure decision
library, thin I/O shell), applied to the whole feature.

| Port (declared in `RaceCore`) | Real adapter | Test double |
|------|------|------|
| `IRaceFolder`: list, read, safe-write and delete files under the LOCAL race directory (the own mirror and the rival cache) | `RaceWorld`, on `FileIOUtils` | an in-memory folder; also the synthetic shared-folder fixture builder |
| `IRaceTransport`: ask for files to be copied between the shared folder and the local race directory, ask for the listing of a shared directory (copy-out needs the folder's highest seq, import the list of standings) and for the proof of a shared file (to heal it), and report what has arrived. A file that is to have a known proof gets its name only when it has it, and one whose proof is not known only when it has the hash in its name | `RaceWorld`, the copy step of 15.9: a main-thread transport first, the copy worker if allowed. Both keep their own small copy routine, because `FileIOUtils` logs through `ParsekLog` and has no retry | an in-memory copy that completes at once, or on demand to test half-synced states |
| `IRaceClock`: real time in UTC | `RaceWorld`, system clock | a settable clock |
| `IPublicStateSource`: the player's public state as one immutable `PublicState`, and the files its flights are shared as, derived in small steps (the trajectory from the save's sidecar version, the ghost; 6.3), never a file of the save | `RaceExport`, `RaceExportSource` | a hand-built `PublicState` |
| `IRacePayload`: the content hash and the local path of a rival recording's files by id | `RaceWorld`, over the rival cache | byte arrays |

The sync is then one pure call, `RaceSync.Run(ports, inputs)`, over one bundle of the ports
above (`SyncPorts`: the local folder, the transport, the clock and the public-state source) and the tick's plain inputs (`SyncInputs`). It returns a
`SyncResult`: what was exported, the import verdict per rival (`RivalStandingVerdict`), the
board, the messages to show, the marks. The shell, the sync driver `RaceSyncDriver` in
`RaceWorld`, runs it at the ticks of 7.5 and applies the result. Nothing inside the call
touches the game, and nothing inside it waits on the shared folder.

### 15.4 Dependency rules, enforced

What the 1.1 map can and cannot enforce, said exactly, because the first draft overstated it:
a reference from a lower layer up to a higher one is counted and ratcheted; a reference
between two modules of the SAME layer is only reported. `RaceWorld` sits in the features
layer beside Ghost, Rewind, Missions, Logistics and the rest, so without more it could name
any of them freely. Every property this design relies on is therefore written as a
`[forbidden]` edge, which reds on any layer.

Allowed references:

- `RaceCore` references only the floor (`LogIO`, `Config`, `Core`, `Trajectory`).
- `RaceExport` references `RaceCore`, the floor, `Recording`, `Rewind` (`EffectiveState`),
  `GameActions` (milestone rows) and `Missions` (the vessel identity resolver and names).
- `RaceWorld` references `RaceCore`, the floor, `Recording` (the sidecar codecs and the
  recording data types, inside the loader only) and `Ghost` (the visual builders and the
  primitives of the ghost lane).
- `UI` references `RaceCore` (row models) and the `RaceWorld` facade (commands: sync now,
  show or hide a rival). Creating, joining and continuing a race save is entry-layer work
  (P10's create-and-start core, `GamePersistence`), so a `RaceWorld` call into it would be a
  backward edge: `UI` declares the setup interface (`IRaceSetupHost`, beside the dialog), a
  Controllers host implements it, and `ParsekRaceSetup` in Controllers does the work.
- `Controllers` and `Patches` reference the `RaceWorld` facade and `RaceExport`'s source,
  and compose them.

New `[forbidden]` edges in `scripts/arch/modules.toml`. They are written there as here,
with a list on the right side (`From -> A | B`): prerefactor P12 teaches both parsers the
list form, which expands to one edge per element, and the single-edge parser refuses a `|`,
so a list can never pass as one module named `A | B`. The map holds 2 edges today; this
block is 71.

```
Only the entry layer and the UI may name the race:
  Recording   -> RaceWorld | RaceExport | RaceCore
  GameActions -> RaceWorld | RaceExport | RaceCore
  Crew        -> RaceWorld | RaceExport | RaceCore
  Rewind, Missions, Logistics, SwitchIntent, Reaim, Timeline,
  Ghost, MapRender, Display, Rendering -> RaceWorld | RaceExport | RaceCore

The rules module names nothing above the floor (every module of every higher layer):
  RaceCore -> Recording | GameActions | Crew | Ghost | Rewind | Missions |
              Logistics | MapRender | SwitchIntent | Reaim | Rendering |
              Display | UI | Timeline | Controllers | Patches |
              RaceWorld | RaceExport

The live half cannot reach the player's own model:
  RaceWorld -> GameActions | Crew | Rewind | Missions | Logistics |
               SwitchIntent | Reaim | Timeline | RaceExport

The reader cannot show anything:
  RaceExport -> Ghost | MapRender | Display | Rendering | RaceWorld
```

Read plainly: the ledger, the roster, the recorder, rewind, missions and routes cannot name
anything of the race; the ghost and map code does not know rivals exist (it is handed
trajectories and a catalog, 15.6); the half that draws rivals cannot name the ledger, the
roster, rewind, missions or routes at all; and the one module that reads the player's own
model cannot draw.

Consequences the reviews pointed out, each with its answer:

- The standing codec validates ids and the exchange format has a version. Both helpers live
  in `Recording` today (`RecordingPaths.ValidateRecordingId`, `SaveFormat.cs`), which
  `RaceCore` may not name. The pure id check moves to the floor (prerefactor P7); the two
  race formats (`raceLinkFormat` of the race mark, `raceFormat` of the exchange files) are
  registered in `SaveFormat.cs`, and `RaceCore` carries its own constants and classifier,
  which a test pins equal to the registered rows.
- The milestone table is a rule, so it stays in `RaceCore`, but it cannot read ledger rows.
  `RaceExport` hands it neutral rows; the rule orders them per ladder id, earliest first.
- The launch-area predicate takes plain coordinates, not a recording type.
- The later flight checks (7.15, step B) reuse the offline analyzer's rules, which are typed
  on `Recording` and live in a tooling module. (Four of them read only what the playback
  interface offers. None checks continuity, so a "teleport" check is a new rule, not a
  reused one.) Where they run (on the loader's private
  `Recording` inside `RaceWorld`, or after the rules are generalized to trajectories) is
  decided when that step is planned; nothing in the first build depends on it.

Finer gates the module map cannot express, as grep-audit gates in the `GrepAuditTests`
family:

- **No store in the rules.** `RaceCore` names no `*Store` type. (The map alone does not give
  this: `MilestoneStore` and `GroupHierarchyStore` are floor types.)
- **No writer of the own model.** No file of the three race modules names a store's mutating
  entry point or a persistence writer of the save (the same shape as the GUI gallery's
  write-set gate). Two things the race does write, stated so the gate's allowlist is honest:
  the suit of the player's OWN kerbals (`RaceLooks`, stock roster fields, cosmetic) and the
  position of the stock space center objects (`RaceSites`).
- **The rival store's type names** appear only in an allowlisted set of files (6.4).
- **Recording types only in the loader.** `RaceWorld` may reference the `Recording` module,
  and that module also holds the recorders and the recording stores. So: inside `RaceWorld`
  a type of that module is named only in the loader files, and no file of the three race
  modules names `FlightRecorder`, `BackgroundRecorder`, `RecordingStore`, the pending-tree
  slot or the tree commit and discard services. (`RaceExport` reads the own recordings
  through `EffectiveState` only.) The first half is an architecture-suite cell, not a grep:
  a grep cannot tell which module a type belongs to, so the cell reads the text scan's
  module map and a list of the loader files.

Plus the headless test and the harness lane of 6.4, and `RaceCore` joins
`[headless.modules]`.

### 15.5 Rival data is its own type

A rival's recording is never an instance of `Recording` outside the loader. The rival store
holds `RivalFlight` values: sealed, immutable after load, implementing `IPlaybackTrajectory`
(the interface the playback engine reads trajectories through), plus the owner's player id
and the leftover window. A method that takes a `Recording` cannot be handed a rival flight
by mistake, so the compiler enforces what the forbidden edges enforce at module level. The
existing sidecar codecs fill it (prerefactor P6; the fallback is a private inner `Recording`
that never leaves the loader).

What a `RivalFlight` deliberately answers differently from an own recording:

- **No flag events.** The engine plants a real flag for any trajectory that has them; a
  rival flight has none to give. Its flags are kept beside it for the `RivalFlags` presenter
  (6.4, 7.7).
- **No loop.** Loop playback anchors to a live vessel of the local game by its id. A rival
  flight reports loop playback off and no anchor, always, a launch of a rival's loop too: it is a copy of the flight at a
  later date, by the launch times its owner's game shares (7.7, R7-12), never by a vessel of the local game or its loop code.
- **No segment events.** The part-event code casts the trajectory back to `Recording` in two
  places to read its segment events, and the only ones playback acts on are flag pick-ups,
  which remove real flag vessels and write records into the save. The first draft wanted
  those reads moved onto the interface (P8). That is dropped: the cast is what keeps a
  trajectory that is not a `Recording` away from those side effects, so it stays, and a test
  pins that a `RivalFlight` reaches neither. (The five other casts on the playback path, four
  in `GhostMapPresence` and one in the anchor resolver, are in code the rival lane does not
  run.)
- **No relative sections.** A stretch flown close to another vessel (a docking approach, a
  kerbal beside its lander) is stored relative to that vessel. Placing it means finding the
  other vessel's recording through about 2,200 lines that are typed on `Recording` and read
  chain and tree fields the playback interface does not have. Both recorders also keep a
  second, body-fixed copy beside such a stretch, the one single-player debris already plays
  from. The loader keeps only that copy and hands the engine plain body-fixed sections, so a
  rival flight never asks for an anchor and that code is not generalized. A stretch with
  fewer than two stored positions is not drawn. The cost is a possible small wobble between
  two rival ghosts that are docking. Spike S10 looks at it, and counts how many relative
  stretches in real saves carry a complete copy.

Rival ids live in their own space: every key the display code holds for a rival ghost is the
pair (player id, recording id), never a bare recording id and never a committed-list index.
One exception is accepted: a few static caches keyed by a bare recording id stay shared
across lanes (the tail-lift plan caches and their preview recording,
`SectionAnnotationStore`, `RenderSessionState`). That is safe because a rival trajectory
never reaches them (it is flattened and gets no tail lift), and a source gate on the rival
lane's files pins that it calls none of them.

### 15.6 The rival ghost lane

**Rival ghosts play on their own instance of the playback engine.** That much of the first
draft stands. What the technical review corrected is the claim that this is nearly free, and
the code inventory that followed (`docs/dev/research/multiplayer-base-refactoring-2026-11-14.md`)
measured by how much. The whole playback path reads the player's own stores about 120
times, but the part a second engine actually runs holds about 28 of those reads, in 8
lookup functions. The larger problem is a different one: the code that places ghosts keeps
its working state on the flight scene object, keyed by position in the player's own list,
so two lanes on one scene object would overwrite each other.

What was measured in the code:

| Piece | Today | What the rival lane needs |
|-------|-------|---------------------------|
| `GhostPlaybackEngine` | An instance; takes a list of `IPlaybackTrajectory`; in-game tests already build extra instances, but on the own positioner, so those engines share one lane and are no model for the rival lane. One store-reading function (the tree of a debris recording). It writes the global diagnostics state, and its spawn throttle is a field of the instance | The catalog for that one lookup, its own diagnostics sink, and a spawn budget shared with the own engine (P2a, P2c). The frame context carries no frame number, so the scene controller that hosts both engines resets the shared budget once per frame, before the first engine runs |
| `IPlaybackTrajectory` | 37 members and one setter: a position in the player's own list, written by the optimizer | The setter leaves the interface, so a rival flight can be immutable; the getter stays, because two engine readers need it, and a rival flight returns -1 (P2c) |
| `IGhostPositioner` and `ParsekFlightGhostPositioner` | The implementation is built on a `ParsekFlight` host. Four store lookups, and about 60 references to 14 host members: the orbit cache (keyed by list position), the ghost position entries the late update re-applies, log-once sets, the watch state, the loop units | The catalog (P2a) and a per-lane state object in place of the host fields (P2b). The interface stays in the entry layer, where the scene controllers compose the lane |
| Relative-section anchors (`RelativeAnchorResolver`, about 2,200 lines) | Typed on `Recording` and `RecordingTree`; reads chain and tree fields the interface does not have | Not used by the rival lane: a rival flight's relative stretches are flattened at load (15.5) |
| `GhostMapPresence` | A static class of about 16,600 lines with 36 static collections, 11 of them keyed by committed index. The part that creates a map vessel is about 400 lines, already typed on the interface | Not made per-lane. Rivals get a small map presence of their own on the extracted primitive (P3) |
| `WatchModeController` | Identity is a committed index: 16 committed-list read lines in the controller, and about 40 outside reads of the watched index in 15 files; needs a ghost that is live at the current game date | Nothing in the first build: the Watch camera does not follow a rival flight. When it does, a lane-qualified target (P3b), and rivals are watchable only while live (7.7) |
| `ParsekKSC*.cs` | The Space Center scene does not use the engine: it has its own slots and a single-ghost path typed on `Recording` | Nothing in the first build: that scene shows rival scenery only (7.7) |
| `Source/Parsek/Controllers/ParsekTrackingStation.cs` | No engine either: `GhostMapPresence` plus markers keyed by committed index | Rival map vessels through `RivalMapPresence`; the icon rule is main's own, below |
| `ParsekFlightPlaybackHost`, `ParsekPlaybackPolicy` | Drive and police the own engine; read the own stores | Not reused: the rival engine gets its own small host and policy |

The design that follows:

- **A catalog port.** One small interface, `IPlaybackCatalog`
  (`Source/Parsek/Recording/IPlaybackCatalog.cs`): find a recording by id, find the tree that
  holds an id, the pending tree. Its answers are `Recording` and `RecordingTree`, so it lives
  in the `Recording` module, below every consumer, not on the floor (a floor port naming
  model types would be a backward reference). The tree lookups of today are variants, not
  copies (pending first, committed first, a tree-id match, a flat-list fallback, the list
  only); the port names each variant and each caller keeps its own. The own lane's catalog
  (`RecordingPlaybackCatalog.Own`) is a thin wrapper over the stores, with no behavior
  change. The rival lane gets an empty catalog of the `Recording` module,
  `RecordingPlaybackCatalog.None`, which answers "none" to every lookup: the engine asks it
  only for a debris parent, which a rival flight never has. The rival store is not a
  catalog, and there is no rival catalog type, so no rival file names a `Recording` type
  outside the loader. After this the engine and the positioner do not name a store at all,
  which is also a cleaner engine for single player (P2a).
- **Lane state.** The orbit cache, the ghost position entries, the log-once sets, the watch
  query and the loop-unit lookup move from fields of the flight scene object into one
  per-lane object that the positioner and the late-update helpers are handed. The own lane's
  object holds exactly what the fields hold today. The loop units themselves stay on the own
  playback host; a rival lane has none. This is the largest prerefactor (P2b), and the one
  the first drafts did not see.
- **Composition at the entry layer.** The scene controllers already build the own engine
  and its positioner. In a race save they build a second engine and a second positioner with
  the empty catalog and the rival lane's state, and the rival data and policy they get from
  the `RaceRuntime` facade. Both engines read one per-frame spawn budget
  (`GhostSpawnFrameBudget`), which the scene controller builds, hands to both and resets
  once per frame before the first engine runs. `RaceWorld` supplies data and policy; it does
  not construct the engine, so it never has to name an entry-layer type.
- **A second instance has its own slot index space**, so the committed-list index contract
  (`Source/Parsek/Recording/RecordingStore.CommittedListNotifications.cs`) is untouched and
  no rival ghost can sit at a committed index. The rival list is replaced only at scene load
  (7.6), so the rival engine needs no mid-list insert or remove notifications at all.
- **`RivalPlaybackPolicy`** receives the rival engine's lifecycle events. It has no spawn
  path, no resource deltas, no chain logic, no crew and no CommNet: it only decides
  visibility (the show toggle, launch areas); once the Watch camera follows rival flights, it
  also feeds the watch camera. The spawn machinery is simply not wired to this engine. That
  is the structural form of "rivals are only seen".
- **Leftovers are entries of the rival engine held at their last moment**: the flight's ghost
  kept at its last pose inside its leftover window. This needs no engine mode: the engine
  already holds the last pose when a trajectory's end lies past its last point, and plays an
  orbit tail after the last point, so the loader widens the flight's end to the end of its
  window and appends that tail. A leftover with no end date ends at a finite named horizon,
  never infinity. Not a separate static presenter, as the first draft had it: an object
  standing on a body still has to follow the floating origin, an object in orbit moves, and
  a separate presenter would sit outside the ghost budget and the distance rules.
- **A small rival map presence** (`RivalMapPresence`) for orbit lines, map icons, targeting
  and the Tracking Station: it uses the same primitive own ghosts use (a ghost map vessel,
  registered in the guard set every vessel walk already checks) through a small extracted
  service, with its own stores keyed by (player id, recording id). Lane-qualifying the
  existing `GhostMapPresence` would touch most of its 16,600 lines for a lane that never
  spawns, never chains and never loops (prerefactor P3 is the extraction of that primitive).
  Three patch sites assume a guarded map vessel belongs to the player's own timeline (the
  "will materialize" message, the map watch menu, the Tracking Station selection); they get
  a neutral "whose ghost is this" query in the same change, and so does every other place that
  acts on a ghost's pid (the rename dialog, Fly / Delete / Recover, the alarm jump, the rewatch
  focus block, the cheat menu's rows). What follows from sharing the primitive:
  - *One icon, from the pad to the landing.* Base Parsek places every ghost map icon itself each
    frame (`GhostIconPlacementPass`): the stock icon on a coast, the recorded position
    everywhere else. It finds that position in the player's own recordings, so a rival would get
    none and a rival landed on Duna would have no icon at all. The map vessel service therefore
    takes a pose provider for vessels of another owner, the rival map presence is that provider,
    and the pass draws a rival by the same rules as an own ghost. In the Tracking Station
    nothing else opens a rival's trajectory, so that scene queues the opens for its icons.
  - The guard set records which lane registered each map vessel, and teardown is per owner:
    an own scene cleanup or rewind removes the own map vessels only (today one call clears
    the whole set, which would unregister live rival vessels).
  - The strip at save stays one call, which removes every registered ghost map vessel,
    whatever its lane.
  - The primitive builds orbiting map vessels only; landed leftovers in map view and the
    Tracking Station need a landed variant of it, added with the rival map presence.
  - The own map presence keeps its creation log line and its `GhostCreated` render trace;
    the rival map presence writes its own creation line and trace.
  - `GhostMapPresence` keeps its own spawn throttle, outside the engines' spawn budget; the
    rival map presence has a throttle of its own.
- **Flags** go through `RivalFlags` (plaque replicas, 7.7).
- **Neutral seams for what the ghost code must not know.** The ghost and map code may not
  name the race, yet rival ghosts need a color on their label, icon and orbit line, an owner
  name, a visibility filter and a share of the ghost budget. Each is a neutral value on the
  floor that the lane is constructed with: a style per trajectory (`PlaybackTrajectoryStyle`,
  color and label prefix; null means no style), a visibility flag, and one ghost budget
  object both engines draw from, own ghosts first (`PlaybackGhostBudget`, addition A5; it
  counts live ghosts and is not the per-frame spawn budget above). The visibility flag
  exists (the per-trajectory skip flag the own host already passes). The other two are new
  concepts, not extractions: map icons are drawn in a fixed grey today, Parsek never sets a
  ghost's orbit line color, and there is no ghost-count cap at all. The map marker renderer
  sits in Controllers, so a marker's color is handed to it by the scene controller.
- Each scene controller reaches all of this through one facade, `RaceRuntime`, with two
  scene calls: scene ready (build the rival store from the local rival cache) and scene exit
  (drop it). The per-frame work is the rival lane's own tick, which the scene controller
  calls after the own engine's; the sync is not a facade call but the sync driver's tick
  (`RaceSyncDriver.Tick`, 15.3), run at the ticks of 7.5. In a single-player save the facade
  is absent and each call is one null check.

The sizes and the order of the prerefactors are in 15.11.

### 15.7 State and lifetimes

| State | Where | Lifetime | Rule |
|-------|-------|----------|------|
| `RaceLink` | Its own scenario node in the save (6.2) | the save | Holds only identity and choices that never change (race id, player id, site, table ids, date unit; the site can change once, before the first launch, 7.3: `local.cfg` says so and `RaceSession.MarkNow` puts it into the mark), and its own format number `raceLinkFormat` (the `race-link` row of `SaveFormat.cs`). So every load kind (cold, quickload, rewind, Re-Fly, revert) can take it from the loaded save with no special case; `LoadReconcilePolicy` gets one row saying so. The gate reads it from the game's scenario node list, which exists before any scene is built |
| `RaceSession` | memory | one scene of the loaded save | Built by the race scenario module's load in each scene, from `RaceLink` and `local.cfg`, and dropped in its `OnDestroy`; its one static, `RaceSession.Current`, is tagged `scene` in `scripts/arch/lifetimes.toml` |
| `SHARED { through }`, the highest number of this player's standings that were in the shared folder | the race scenario node, through the `IRaceScenarioChild` hook | the save | It only grows: every load takes the loaded save's number, and the exchange raises it to what this visit of the save has shared. A save that comes to another PC without its race directory waits by it for the sync program (7.2). |
| The child of the race scenario node: `RACE_FACTS` (whether test tooling ran, `testTooling`; the debug-menu completions, `DEBUG_COMPLETION` rows; the save marks that no ledger row carries, 7.12; which ship made each first fly-by and when it crossed the border, `FLYBY` rows, 7.8) | the race scenario node, through the `IRaceScenarioChild` hook | the save | It has its own `LoadReconcilePolicy` row: a cold load, which a quickload (F9) is too, takes the loaded save's copy; every other load (a scene change, a revert, a plain rewind, a Re-Fly start, a discarded Re-Fly) takes the union of memory and the loaded save, because what the player did goes on through them and a mark must not get lost while its cause stays. A child the build does not know is kept verbatim, and so is what a newer build wrote inside this one. When a child does not load, the whole node is held and goes back as it was. No suit state is kept: the suit is locked to the look and every load dresses the roster (7.4) |
| Rival store | memory | the loaded save, rebuilt each scene | Replaced whole, never edited in place |
| `RaceLocal`: folder location, display name and look, show toggles, last export digest, time of the last sync, whether the first import after joining is done, who held each first when the player was last told and which final result they were told (7.8, 7.10); local copies of `race.cfg` and of the own `player.cfg` | `Race/local.cfg`, `Race/race.cfg` and `Race/own/player.cfg` beside the save | the machine | Not in the save, so no load rolls a setting back; missing file means "ask for the folder again" and the name and look are read back from the newest standing of the own mirror, else from `Race/own/player.cfg` (the join record, never edited); the Settings folder change rebuilds the shared `race.cfg` and `player.cfg` from the local copies |
| Rival cache, witness log, own mirror | `Race/` beside the save | until deleted | Never named by the save, never synced. Checked in the inventory: no save-folder sweep walks unknown children of `Parsek/`, Parsek's own file collector walks only its recordings, rewind points and saves folders, and a race save has a footprint from birth so no pre-Parsek backup is taken. Three sweeps do take the whole folder and get the change of addition A7: `collect-logs.py`, the test-batch crash reconcile, and the in-game test runner's batch snapshot and restore |
| The race freeze: whether race data may be written now | memory, one pure answer over a probe the Controllers host sets | the process | False from pressing Rewatch until the return is finished, and while Parsek is off. Every writer under `Parsek/Race/`, every write to the shared folder, the sync tick, export, import, the fact capture and the dressing pass ask it first; a source gate finds one that does not. The sites and the held settings are not part of it (7.1, 7.5) |
| Applied sites (moved space center, terrain patches, scenery) | Kerbin's own objects | the process, across saves | The one piece of state that outlives a save: `RaceSites` owns apply and restore as a pair. The one handler of scene load requests, `ParsekRaceBoot.OnSceneRequest`, calls `RaceSites.Reconcile` on every request, the main menu included, against the race mark of the game being loaded (which game that is on each way in: 7.3, proven in game by spike S4a): so a load from inside a game (stock's load menu, the harness's `LoadGame`), a race-to-race load and a return to the main menu all apply or restore, and a race save's sites are applied before its first scene; an in-game test pins stock Kerbin after leaving a race save by each route (7.3 lists what must be reset) |
| Exchange files | shared folder | until pruned by their writer (6.3) | `raceFormat` is registered in `SaveFormat.cs` together with `raceLinkFormat` (rows `race-exchange` and `race-link`), both at 1. The golden gate's frozen folders are saves, so the first golden folder is a race save holding the mark and the local files (`race.cfg`, `player.cfg`, `local.cfg`), written when the two rows are registered, since `race.cfg` exists from the first phase; a later golden folder adds a standing, its payload and an own mirror at the same format numbers (a new folder needs no bump). Unknown blocks in a newer standing are ignored, the additive rule of the save-format policy |

### 15.8 Inert outside a race

Every entry point of the feature sits behind one of the race gate's two answers, both read from the
race mark (7.1): `RaceGate.HasRaceMark` for the sites, the checks before a load, the launch rules,
the held settings and the suit lock; `RaceGate.IsRaceActive` for everything else. In a
single-player save both are false: no race object is constructed, no site is applied, no poll runs
and no file is touched. The second composes with Parsek's own inert switch (`ParsekGameModeGate`,
in `Patches`, which `RaceCore` and `RaceWorld` may not name): the Controllers host passes the inert
flag in, and an inert Parsek means no race activity, while the mark and what follows it stay. There
is no third predicate. The looks of 7.4 are stock suits, so no single-player save sees a new one.
The proof is
mechanical: the existing unit suite, the harness lanes and the architecture ratchets must be
unchanged by the multiplayer code while no race save is loaded, and one test pins that a
single-player save's output is byte-identical with the feature compiled in.

### 15.9 File access and the main thread

Parsek starts no threads, and a grep gate with an empty allowlist keeps it so (in-game text
formatting relies on the main thread's culture). Shared folders are slow and can stall: a
cloud "placeholder" file downloads when first opened, and an offline network share can hang
an open for many seconds.

The first draft kept the no-thread rule and bounded each folder operation with a byte and
time budget. The technical review is right that this cannot work: a budget can stop the game
from starting the NEXT read, but it cannot interrupt one open call that the operating system
is blocking. So the design changes:

- **The game never touches the shared folder from a Unity callback**, with the one
  exception below. Every read the game does (at load, at a sync tick, when a ghost needs its
  file) is from the local race directory beside the save.
- **One copy worker moves bytes between the shared folder and the local race directory**,
  in both directions, and computes the hash of what it copied. It parses nothing, formats
  nothing, logs through a queue the main thread drains, and never touches a game object. It
  keeps its own small copy routine (`FileIOUtils` logs through `ParsekLog` and has no
  retry). It is one allowlisted site in the background-thread gate, and the main thread
  talks to it only through `IRaceTransport` (ask for a copy, a listing or a proof, read what
  has arrived).
- **The setup dialog is the one place that touches the shared folder from a button.**
  Validate, Create, Join and the Settings folder change read and write it directly, through a
  small port of their own (`IRaceSharedFolder`) that answers at once: the setup writes a race
  from memory, in one step that it can undo, before there is a save to copy from.

This is an exception to a standing repository rule, so it needs the owner's yes (open:
question Q-18, section 13). Spike S8 (15.11) measures the stall on the common sync programs
first, so the decision is taken on numbers, and S8 runs last, after the race works end to
end on a plain shared folder. Until then the race is built in the fallback form, the first
draft's budgeted main-thread steps:

- files that need no download are copied in every frame until they are all there, and no further
  operation starts in a frame once 8 ms of it are spent, so a long first sync takes minutes of a
  running game; retries go across frames;
- files that may block, the ones a sync program keeps online, have a time budget per poll: once
  it is spent, no further one is opened in that poll, and what is left waits for the next;
- no import and no copying during a flight (an export in flight writes the own mirror only
  and copies out after the flight, or in at most two seconds on the way to the main menu), so every
  read of the shared folder happens outside flight. A change of scene lets go of every file of the
  shared folder;
- only files whose names are exactly the ones the race expects are read; anything else in a
  player's folder, a sync program's conflict copies included, is ignored;
- files already on the PC are read first. When a listing shows files a sync program keeps
  online only, Parsek sets Windows' own "always keep on this device" mark on the race folder
  and on those files, once per session, so a program that obeys it downloads them by itself,
  without a stall (spike S8 checks which ones do);
- a file still online only after a few polls, counted over scenes, is opened, because opening makes the program
  download it, at an import outside flight, with the time the open took logged. The time budget
  of the poll alone limits how many: one per poll would take a late joiner days.

The known risk of this form is the freeze of such an open, which can last
seconds, at the Space Center or in the Tracking Station. The copy worker and the tuning of
the poll numbers wait on S8; until then the design's default poll numbers hold.
`IRaceTransport` is the seam that makes either form a local change.

### 15.10 Built to extend

Choices made now so later ideas need no restructuring:

- **N players in the data, four in the world.** Standings, the rival store and the board take
  any number of players. Four is a property of the site table and the looks only.
- **Tables are data with ids** (`siteTableId`, `ladderId`, `contentTableId`): a new ladder,
  site table or race content table is a new id, never an edited one, and old races keep theirs.
- **A rival does not have to be a person** (owner note 2026-11-14: AI or recorded flights
  playing as another player, later). Nothing in the import, the rival store, the ghost lane
  or the board asks who wrote a player folder, so this needs no restructuring, but four
  things are fixed now so it stays true:
  - *The player entry says what it is* (`kind`: human, recorded, AI). The window can label
    it, and rules can treat it differently: a recorded opponent never "sees" anything, so
    the no-retakes rule and the receipts skip it, and it does not count as a player for
    "everyone has joined".
  - *A recorded opponent is a finished player folder*: one manifest, one final standing and its
    payload, copied into `players/` by the race creator (or shipped as a pack). Its flights were
    launched from one site, so it carries its site slot and takes that seat; slot assignment already
    allows a seat taken out of order (7.3). A pack records the mode, the difficulty, the mod list,
    the site table and the race content table it was flown with, and a race refuses a pack whose
    site table or content table differs. Its flights are judged by the race's counted part sets like
    any other. Its dates are all known from day 1, which fits the ruling that rival dates are always
    shown: it is a pace car.
  - *An AI is a writer of a player folder.* Whatever produces the flights (a script flying a
    second game, a planner that picks from a library of recorded flights as the race goes
    on), it joins by writing standings into its own subfolder, exactly as a player's game
    does. So the shared folder format IS the interface for it: it is documented in this
    document, versioned by `raceFormat`, and changed only additively. The pure `RaceCore`
    codec can be used outside the game for that reason (it has no game types).
  - *Fair play still applies.* A recorded or AI player is marked as such on the board, and
    whether it can hold firsts and win, or only sets the pace, is a race setting.
  - *The solo race* (owner note 2026-11-14) is the first use: one person against one to
    three recorded opponents, to get a feel for a race without friends. It needs no shared
    folder at all: the opponents ship with the mod (or as downloads) as finished player
    folders under `GameData/Parsek/Opponents/<name>/`, and a solo race takes them through the
    same transport port a shared folder is copied through (15.3). The setup dialog gains a third
    choice next to Create and Join, "Race a recorded opponent", with the opponent's name,
    look, site and difficulty.
  - *Where recorded opponents come from:* the automated flight harness. Its mission library
    already flies real missions hands-free (pad hops, orbits, Mun and Minmus landings and
    returns, flybys and orbits of the other planets) and each one leaves ordinary Parsek
    recordings. An opponent is produced by a harness campaign that plays a race save from
    one site and flies a chosen list of missions at chosen game dates; the player folder that
    save exports is the opponent. Difficulty is the schedule: an easy opponent lands on the
    Mun on day 120, a hard one on day 25. Because each is really flown, every flight is
    watchable and passes the same checks a human's would. Such a campaign plays a test game
    (7.12), so its flights carry the test-tools mark; how that mark is read once an opponent
    races in another game is decided then. Generating them is later work.
  - *Any playthrough can become an opponent* (owner note 2026-11-14: "if I or another
    player play a career save, that all gets recorded anyway, maybe we could use that as the
    AI player later, of various difficulty depending on how good the initial player was").
    A player's public state is already exported as one complete snapshot, so "save this
    playthrough as an opponent" is the same exporter writing a finished player folder to a
    chosen place. It works from a race save and from an ordinary single-player save. How
    hard the opponent is follows from how well it was played, and a set of them is a
    difficulty ladder. Two limits follow from what a recording is: an opponent keeps the
    site it launched from, and an ordinary single-player save launches from the stock KSC,
    so a race can hold one opponent made from a single-player save and the person racing it
    takes another site; and an opponent carries the mode, difficulty and mod list it was
    played with, which the race it is added to must match or disclose.
  What is deliberately NOT designed now: how a live AI would decide what to fly, re-timing
  a recorded program to keep pace with the humans, or moving a recorded program to another
  site (an opponent recorded from site 1 always sits at site 1).
- **Verification is a pipeline of checks** over (claim, rival flight) returning marks. The
  first build registers one check (the flight exists and covers the date); the flight checks
  of 7.15 are more entries in the same list. A signature field is reserved in the standing.
- **House rules are pure functions** from the set of standings to holders, so a new rule is
  one function and one manifest flag.

### 15.11 Prerefactors, additions and extra spikes

Measured in `docs/dev/research/multiplayer-base-refactoring-2026-11-14.md`,
which holds the evidence (file and line) for every row. Sizes: S is under about 15 call
sites; M is 15 to 60 sites, or a change to saved bytes or to a per-frame path. Nothing on
the list is larger.

**Prerefactors.** Changes to single-player code. Each lands on its own, before the feature,
with no behavior change, proven by the existing suites and lanes.

| Id | Change | Size | Why |
|----|--------|------|-----|
| P1 | One source for "where is the working space center": a `HomeSpaceCenter` value in `Source/Parsek/Core/HomeSpaceCenter.cs` (pad, runway start spot, and a version for caches to key on) that returns the stock numbers, read by the KSC circles in place of the four constants in `SpawnCollisionDetector` (the constants stay as aliases of the stock numbers); one pure launch-area shape test (`LaunchAreaGeometry.Contains` in `Source/Parsek/Core/LaunchArea.cs`: circle or strip, longitude wrapped, taking over the wrapped distance base Parsek already computes) that single player's 50 m rule calls; the launch-site circles `LaunchSiteExclusionZones` caches for the process (the stock launch sites other than the KSC's own pad and runway) are dropped when the home version changes and at the main menu. The runway end, the strip half-width, the method a race sets the value through, and the version key of `LaunchSiteOnlyGhost`'s cache (today keyed on the store's version only) come with the sites phase and the measured numbers of S4, because a member with no production caller may not land (15.14). As built no race sets the value: `LiveHomeSpaceCenter` (#3463, for KSC Switcher) reads the live space center and gives a new version when it moves, `LaunchSiteOnlyGhost` keys on that version, and the runway end and half-width are in `SiteTable.cs` | M | The home site moves in a race save; launch areas (7.3, 7.7) |
| P2a | The catalog port: `IPlaybackCatalog` in the `Recording` module (`Source/Parsek/Recording/IPlaybackCatalog.cs`, with the own-lane `RecordingPlaybackCatalog` beside it): find a recording by id, find the tree holding an id, the pending tree, each lookup a named variant. The variants of the tree lookup and the by-id lookups in the engine, the positioner, the anchor resolvers, the flight anchor context builder and the map state vectors call it, each keeping its search order. The empty catalog `RecordingPlaybackCatalog.None` lands with the rival lane, its first caller | M | The rival lane (15.6) |
| P2b | Lane state: the orbit cache, the ghost position entries, the log-once sets, the watch query and the loop-unit lookup move from `ParsekFlight` fields into one per-lane object (`Source/Parsek/Controllers/ParsekFlightPlaybackLane.cs`) handed to the positioner (about 60 references to 14 members) and to the late-update helpers of `ParsekFlightPlaybackHost`. Three pull requests, merged one after the other with nothing between | M | Two lanes in one flight scene (15.6). The largest one |
| P2c | `LoopSyncParentIdx` loses its setter on `IPlaybackTrajectory` (the getter stays; `Recording` keeps its setter for the optimizer); the engine gets its own diagnostics sink (`Source/Parsek/Ghost/GhostPlaybackDiagnosticsSink.cs`) and a per-frame spawn budget, `GhostSpawnFrameBudget` (`Source/Parsek/Ghost/GhostSpawnFrameBudget.cs`), that two engines can share; an engine resets only a budget it owns | S | An immutable `RivalFlight` (15.5); two engines in one scene |
| P3 | Extract the ghost-map-vessel primitive (build, register in the guard set, load, remove; about 400 lines) from `GhostMapPresence` into a small service, `GhostMapVessels` (`Source/Parsek/Ghost/GhostMapVessels.cs`), that records which lane owns each registered vessel, so teardown is per owner; a neutral "whose ghost is this" query for the three patch sites that assume an own-timeline ghost. The strip at save stays one call for every lane, and the creation log line and render trace stay in `GhostMapPresence` | M | Rival map presence (15.6) |
| P3b | A lane-qualified watch target (lane, index, id) in `WatchModeController` (16 committed-list read lines in the controller; about 40 outside reads in 15 files stay as they are) | M | Watching a rival flight (7.7). Deferred: the Watch camera on a rival flight is not in the first build, and P3b comes with it |
| P4 | (dropped) Options on the flag replay spawn | | Rival flags are plaque replicas, not flag vessels (7.7) |
| P5 | (now addition A4) | | |
| P6 | Let the trajectory codec decode into a plain value (`Source/Parsek/Recording/RecordingTrajectoryPayload.cs`), with `Recording` as one consumer, and give the trajectory load from a given path a production entry (today the trajectory load exists only under test-hook names; the snapshot codec already has a production entry, and the whole-recording loader needs none, because a `RivalFlight` never loads a `Recording`). The writer is not touched | M | `RivalFlight` (15.5) |
| P7 | Move the pure recording-id check to the floor (`Source/Parsek/Core/SafeFileId.cs`) with a fixed character set, today's Windows set, so nothing changes on Windows (`RecordingPaths.ValidateRecordingId` keeps calling it); a save-root accessor on `RecordingPaths`, whose one user is the file collector | S | The standing codec validates ids without naming `Recording` (15.4). The race does not use the accessor: `RaceWorld` names `Recording` types only in its loader, so it computes the local race directory itself, from `KSPUtil.ApplicationRootPath` and `HighLogic.SaveFolder` |
| P8 | (dropped) Segment events through `IPlaybackTrajectory` | | The cast it would remove is a safety (15.5) |
| P9 | (now addition A5) | | |
| P10 | Lift the create-and-start-a-save core out of `TestCommands` into `Source/Parsek/LogIO/NewSaveStarter.cs` (the floor), in separate steps (delete, create, start), so a caller can work on the created game before it starts; the test verb and the race setup (`ParsekRaceSetup`, Controllers) both call it. The seam's load-and-start route, the only production-quality one, later moves beside it for Continue | S | The setup dialog's Create (7.2), which adds the race mark and writes the save between create and start, because the Space Center re-reads `persistent.sfs`; the harness verb for it |
| P11 | Harness specs stop pinning the window count (100 `windows=11` literals in 25 specs): spec files are read raw by at least five loaders, so a spec writes `windows=\d+` and the harness library's test cells hold the derivation, the count equal to the window table; the two near-identical `ParsekUI` constructors share one body | S | Adding one window |
| P12 | `[forbidden]` accepts a list on the right side (`From -> A \| B`) in both parsers, expanded to one edge per element; the single-edge parser refuses a `\|`, so an unexpanded list cannot pass as one module name | S | 15.4 |

Order: P12 and P11 (tooling only); then P7, P1 and P10 (independent of each other); then P2c and
P2a; then P2b, as one uninterrupted window of small changes (a tooling change to
`scripts/refactor/il_compare.py` so it can fold a renamed field, then the code changes, each proven
by it; CI does not run those tooling tests, so they run locally), in three pull requests: eight
lanes fly after the second, and after the third a representative set of 18 lanes, one per way the
positioner places a ghost, on leased copies; the full run of every lane happens once, at release.
P3 shares no file with P2b: it starts at once, takes its second step after P2a's map change, and
runs beside P2c, P2a and P2b. P3b waits with the Watch camera on rival flights. P6 shares no file
with the others and writes no byte differently, so it was built in parallel, and is merged. P2a,
P7, P10 and P11 are worth doing for single player alone. The two single-player launch pad defects
that P1 would have touched (a stored longitude wound past the date line, launch sites read before
they were built) are fixed in base Parsek outside this feature, so P1 changes no behavior.

**Additions.** Facts and seams base Parsek does not have today. Each is additive (no save
format bump), inert outside a race, and lands with the phase that first uses it.

| Id | Addition | Size | For |
|----|----------|------|-----|
| A1 | One pure query beside `CommittedMilestoneReach`: the reach rows per milestone id over the effective ledger, earliest first (the first is the one the once-ever walk credits), each with its date and flight id | S | The milestone table (7.8) |
| A2 | One pure "stands from date A until date B" query composing the existing spawnable-leaf, vessel-identity, ghost-chain and recovery checks, plus a recorded fact when a committed flight's vessel is deleted or destroyed outside a recording (today nothing records that), stored as one additive ledger action type (`VesselEnded`; the next free number when it lands, 45 today), so it follows the effective ledger, tombstones and deduplication like a recovery row | M | Leftovers (7.7) |
| A3 | The first-use date (UT) of each tool on the recording (a changed gravity, a cheat teleport on the timeline, cheat currency, the stock cheat switches), so a tool first used after a date does not reach back to it | S to M | Disclosure (7.12) |
| A4 | Build options on the ghost kerbal build: a part-name substitute before the part lookup, a material override after the materials are cloned | S to M | Looks on ghost kerbals (7.4) |
| A5 | Neutral ghost seams on the floor: a per-trajectory style, `PlaybackTrajectoryStyle` (`Source/Parsek/Core/PlaybackTrajectoryStyle.cs`; color and label prefix, a sealed class, null means no style), read at about 6 sites, built in base Parsek right after P2c with its sites and the engine arguments; and one ghost budget object, `PlaybackGhostBudget` (`Source/Parsek/Core/PlaybackGhostBudget.cs`, a count of live ghosts, not P2c's per-frame spawn budget), with the rival lane | S each | Color and the shared soft cap (15.6) |
| A6 | Window chrome shared by Parsek's table windows (id, rectangle, input lock, resize, UI scale, hover strip, Close) | S | The Space Race window (7.13) |
| A7 | `collect-logs.py` lists `Parsek/Race/` and does not copy it; the test-batch crash reconcile and the in-game test runner's batch snapshot and restore leave it alone (Parsek's own file collector never walks it); one shared "find the scenario node of a game before its scenarios load" helper (`Source/Parsek/LogIO/ScenarioNodeLookup.cs`) in place of nine production copies (six over a scenario list, three over a GAME node; a tooling copy stays) | S | The race mark's gate (7.1); other players' files stay out of log bundles |
| A8 | A pose provider for map vessels of another owner, on `GhostMapVessels`, asked by `GhostIconPlacementPass` before the player's own recordings; with no such vessel one dictionary miss | S to M | A rival's icon from the pad to the landing (7.7, 15.6) |

Spikes beyond S1b and S2 to S7 of section 12 (S1, the terrain survey of 7.3, is done):

- **S8**: measure what a first open of a not-yet-downloaded file, and an open on an offline network
  share, cost on the common sync clients (Dropbox, Google Drive, OneDrive), to settle 15.9; and
  whether each client obeys Windows' "always keep on this device" mark, passes it on to new files,
  and whether the game's runtime can set it. It runs last, after the race works end to end on a
  plain shared folder; which sync programs it covers is asked when it is about to run (open:
  question Q-03, section 13). The copy worker and the tuning of the poll numbers wait on it.
- **S9** (done 2026-12-23, answers in 7.12): which stock debug-menu actions (set orbit, set
  position, add science, unlock technology) can be observed by a mod, to settle the list of 7.12; and which milestone
  completions made from the debug menu (Max Progression, the console) a mod can see, since
  such a completion does not score.
- **S10**: play a recorded docking, and a kerbal walking beside a lander, from the
  body-fixed copy of their relative stretches alone, and look at them; and count, over the
  saves on the owner's PC, how many relative stretches carry a complete copy. Settles the
  flattening of 15.5.
- **S11**: the frame cost of ghosts at race scale, per ghost in flight and map view, and the
  main-thread time of the first lazy open of a trajectory file, to set the cap of the ghost
  budget and the numbers of 15.13.
- **S12** (optional): whether SHA-256 and a signing algorithm work inside KSP's Mono, and how
  fast, for signed standings later (section 12, "Noticing edited files").
- **S13**: the close-out, which folds the spike results into this document (S8's result is
  written with S8's own report, since S8 runs last).

### 15.12 Code layout

Every file sits in its module's folder, `Source/Parsek/<Module>/<Name>.cs`. A file in an
existing module needs no registration; a new module registers with its first file (15.14).

| Concept | Code |
|---------|------|
| Race mark and gate | `Source/Parsek/RaceCore/RaceLink.cs`, `Source/Parsek/RaceCore/RaceGate.cs`, `Source/Parsek/RaceCore/RaceFreeze.cs` (whether race data may be written now), `Source/Parsek/RaceCore/RaceScenarioChild.cs` (`IRaceScenarioChild`, the hook for the scenario node's children); `Source/Parsek/Controllers/ParsekRaceScenario.cs`, `Source/Parsek/Controllers/ParsekRaceBoot.cs` (the one scene request handler) |
| Manifests, standing and its codec, chain, witness log | `Source/Parsek/RaceCore/RaceManifest.cs`, `Source/Parsek/RaceCore/Standing.cs`, `Source/Parsek/RaceCore/StandingCodec.cs`, `Source/Parsek/RaceCore/StandingRows.cs` (the per-recording rows), `Source/Parsek/RaceCore/RaceSaveListing.cs` (the rows of the Continue page), `Source/Parsek/RaceCore/WitnessLog.cs`, `Source/Parsek/RaceCore/OwnMirror.cs` (the chain is checked in the sync's witness stage and over the own mirror) |
| Slots and looks assignment | `Source/Parsek/RaceCore/RaceSlots.cs` |
| Site table and launch areas | `Source/Parsek/RaceCore/SiteTable.cs`; each site row carries its launch areas (`SiteRow.LaunchAreas`), tested through `LaunchAreaGeometry.Contains` in `Source/Parsek/Core/LaunchArea.cs` (P1) |
| Public state, digest, sync pipeline, ports | `Source/Parsek/RaceCore/PublicState.cs`, the digest in `Source/Parsek/RaceCore/StandingCodec.Write.cs`, `Source/Parsek/RaceCore/RaceSync.cs` (one partial file per stage), `Source/Parsek/RaceCore/OwnMirrorIndex.cs`, `Source/Parsek/RaceCore/SyncPorts.cs`, `Source/Parsek/RaceCore/RacePorts.cs` (`IRaceFolder`), `Source/Parsek/RaceCore/IRaceTransport.cs`, `Source/Parsek/RaceCore/IRacePayload.cs`, `Source/Parsek/RaceCore/IPublicStateSource.cs` |
| Milestone table, ladder, board, house rules, checks | `Source/Parsek/RaceCore/MilestoneTable.cs`, `Source/Parsek/RaceCore/RaceLadder.cs`, `Source/Parsek/RaceCore/LadderStandard1.cs`, `Source/Parsek/RaceCore/RaceBoard.cs`, `Source/Parsek/RaceCore/HouseRules.cs`, `Source/Parsek/RaceCore/ClaimChecks.cs` |
| Window row model, message text | `Source/Parsek/RaceCore/RaceBoardPresentation.cs`, `Source/Parsek/RaceCore/RaceMessages.cs` |
| The one reader of the own model | `Source/Parsek/RaceExport/RaceExportSource.cs`; the copies made for sharing, `Source/Parsek/RaceExport/PublicTrajectoryProjection.cs`, `Source/Parsek/RaceExport/PublicGhostProjection.cs`, `Source/Parsek/RaceExport/RaceTreeProjection.cs` |
| Session, facade, sync driver | `Source/Parsek/RaceWorld/RaceSession.cs`, `Source/Parsek/RaceWorld/RaceRuntime.cs`, `Source/Parsek/RaceWorld/RaceSyncDriver.cs` |
| Adapters | `Source/Parsek/RaceWorld/RaceFolder.cs`, `Source/Parsek/RaceWorld/RaceMainThreadTransport.cs` (the copy step on the main thread, built first), `Source/Parsek/RaceWorld/RaceCopyWorker.cs` (the copy worker, if the owner allows it, 15.9), and the rival-cache half of the payload port, in `RaceWorld` (its file name is a proposal: `Source/Parsek/RaceWorld/RacePayloadFiles.cs`) |
| Rival store, flights, lane | `Source/Parsek/RaceWorld/RivalStore.cs`, `Source/Parsek/RaceWorld/RivalFlight.cs`, `Source/Parsek/RaceWorld/RivalFlightLoader.cs` (the loader), `Source/Parsek/RaceWorld/RivalPlaybackPolicy.cs`, `Source/Parsek/RaceWorld/RivalMapPresence.cs`, `Source/Parsek/RaceWorld/RivalFlags.cs`; the rival lane's empty catalog is `RecordingPlaybackCatalog.None` in `Source/Parsek/Recording/RecordingPlaybackCatalog.cs`; the composition in the scene controllers is `Source/Parsek/Controllers/ParsekFlightRivalLane.cs` and `Source/Parsek/Controllers/ParsekTrackingStationRivalLane.cs` |
| Sites | `Source/Parsek/RaceWorld/RaceSites.cs` (space center move, patches), `Source/Parsek/RaceWorld/RaceScenery.cs` |
| Looks | `Source/Parsek/RaceWorld/RaceLooks.cs` (dressing the roster); the block of the suit choice in the stock suit picker in `Patches`, reading one predicate for its greyed state and its click-block (7.4). `Source/Parsek/RaceWorld/RaceLookDresser.cs` (a rival's ghost kerbals). Every suit is stock's, so no suit files ship |
| Setup | `Source/Parsek/Controllers/ParsekRaceSetup.cs` (create, join, continue), behind `IRaceSetupHost`, declared in `Source/Parsek/UI/RaceSetupDialog.cs`; it calls the create-and-start core `Source/Parsek/LogIO/NewSaveStarter.cs` (P10) |
| Start New window, setup dialog, Space Race window | `Source/Parsek/Controllers/ParsekRaceMenu.cs`, `Source/Parsek/UI/RaceSetupDialog.cs`, `Source/Parsek/UI/SpaceRaceWindowUI.cs` (new drawing on the shared window chrome of A6); the saves the Continue page lists are read by `Source/Parsek/RaceWorld/RaceSaveScanner.cs` |
| Flight checks (later) | `ClaimChecks` entries; where the analyzer's rules run is decided with step B (15.4) |

### 15.13 Cost: what the feature may spend

Ghost visuals must be "correct visually, minimal, and efficient" (the standing design
principle), and a race adds up to three more players' worth of ghosts. The budget, measured
in spikes S5 (scenery, done) and S11 (ghosts per frame, the first lazy open) and pinned where it
can be:

| Cost | Rule |
|------|------|
| Scene load | The rival store is built from the standings and the rival tree files, which are small cfg files (end position, terminal orbit, endpoint body, terminal state, the debris flag are there, not in the standing); a rival's flags come from the standing's `FLAGS` block. A flight's trajectory file is opened when its ghost is first needed (7.6). Building the store for three rivals with hundreds of flights each must not be noticeable; a unit test pins that no `.prec` or `.craft` file is opened by the build |
| Per frame | Rival ghosts and leftovers draw from the same ghost budget as own ghosts, own first, leftovers last (15.6). A hidden rival costs nothing |
| A sync tick on the main thread | The shared copy of a trajectory or a ghost snapshot is made and hashed once per version of the recording: the own mirror's index finds it again by the hash the save already recorded for its sidecar. The long proofs of each flight's files travel in the tree files, once, so a standing carries one short row per recording (6.1). The board is a table of at most four players by about a hundred milestones. The no-retakes rule and the chain check read the kept standings (6.3), not the whole history |
| During a flight | No polling, no import. One export after a commit: the public state is built in memory and the file copy is the copy step's work (15.9); while the copy step runs on the main thread, an export in flight writes the own mirror only and the copy-out waits until after the flight |
| Opening a rival's flight | Reading and rebuilding one big craft (92 parts, 171 stretches) takes 40 to 60 ms, about 30 of them stock's own reading of the craft file. So the work is spread over several frames and no frame stalls for it |
| Scenery | Three building sets, always fully built and all built at the load. Measured (S5, 2026-12-22): 20 ms for the three and no terrain restart (R2-03), under 4 MB, and no measurable frame time |
| Disk | The rival cache holds what each rival's applied standing names plus the kept standings; the shared folder holds, per player, the kept standings, and the tree and flight files of the 3 newest and of the last one before the end date (6.3) |

### 15.14 Existing gates the feature has to satisfy

The 1.1 build guards its structure with tests that a new feature trips unless it registers
itself. Named here so the phase plans carry them, not discover them:

- `scripts/arch/modules.toml`: the folder is the module, so a new file in an existing module
  (`Source/Parsek/Controllers/ParsekRaceMenu.cs`, `ParsekRaceScenario.cs`, `ParsekRaceBoot.cs`,
  `ParsekRaceSetup.cs`) is placed by its folder with no edit. Each race module registers in
  the commit that creates its first file, never ahead of it, because a rule whose folder is
  not on disk, a module with no file and a `[forbidden]` edge that names an undeclared module
  each red the architecture suite. A registration is: the `[[module]]` rule (`name`,
  `folder`); the module's layer in `[layers.modules]`; its line in `scripts/arch/atlas.toml`;
  `RaceCore` in `[headless.modules]` with its reason line, `RaceWorld` in
  `[size] runtimeCoupled`; the `[forbidden]` edges of 15.4 whose two ends exist by then,
  written in P12's list form; and the re-pins the registration moves (headless, layer and
  knot pins). So the 71 edges arrive in three parts: 29 with `RaceCore`, 21 with
  `RaceWorld`, 20 with `RaceExport`, and the edge `RaceCore -> RaceWorld` with whichever of
  the first two lands second.
- A new file in `Core` (`HomeSpaceCenter`, `LaunchArea`, `SafeFileId`, the A5 types) also
  moves the architecture suite's count of `Core` files (`test_phase_two_catch_all_count`)
  and its kernel list (`test_kernel_files_resolve_to_core`), in the same commit.
- The "statics written by another production type" ratchet: a static of the feature is set
  through a method of its own type, never as a static field another type writes.
- The uncalled-method ratchet: a production method that only tests call counts as uncalled,
  and that count may not rise. So `RaceCore` does not land ahead of its shell as a pure
  library: each piece arrives with a thin production caller in the same change.
- `scripts/arch/lifetimes.toml` and `SaveScopedSessionResetTests`: every mutable static of
  the feature, with the applied-sites state and the home space center value tagged for the
  process, the session and the rival lane's per-scene state tagged for the scene, and the
  rest for the loaded save. The cold-load roots are `ParsekScenario`'s and `ParsekSettings`'
  load methods, so a second scenario module's statics read as never cleared:
  `ParsekRaceScenario` keeps instance state only, or its `OnLoad` joins the roots.
- `LoadReconcilePolicy`: `KnownLoadInitiators` gates every `GamePersistence.LoadGame(` call by
  file. The dialog's Continue adds none: it hands the save's name to stock's own code behind
  Resume Saved (`MainMenu.OnLoadDialogFinished`), so a race save has one way in from the main
  menu. The race mark gets its row in the load-kind table (it is taken from the loaded save by every
  kind), and so does each child of the race scenario node (15.7). Creating and starting a
  new save is not a load and that gate does not see it; it goes through the one
  create-and-start core of P10.
- `Source/Parsek/Recording/SaveFormat.cs` and `SaveFormatGoldenGateTests`: two rows,
  `race-link` (`raceLinkFormat`) and `race-exchange` (`raceFormat`), registered together. The
  gate's frozen folders are saves, so the golden folder that covers them is a race save
  holding the mark and the local files, and a later folder adds a standing and its payload at
  the same numbers (15.7). They take the next free folder numbers when they land, `v4` and `v5`
  today.
- The background-thread gate: one allowlisted site, if the owner allows the copy worker
  (15.9; open: question Q-18, section 13).
- The ERS / ELS routing gate: `RaceExportSource` reads through `EffectiveState`, so it needs
  no exemption.
- The GUI gates: the new window in `design-gui-inventory.md`, the window and tab vocabularies
  `GuiCensusSeamVerbTests` pins, the harness window count (P11), its gallery mock states, and the
  UI-scale source gate; about 17 places in all. It gets no `UiSurface` key: that table only says
  Basic or Advanced, and "race saves only" stays the `RaceGate` predicate. Two things are firsts
  for the mod: a window that opens from a stock main menu button (7.1), and a dialog with typed
  fields (7.2). Built as stock `PopupDialog`s they follow the stock UI scale and need no UI-scale
  host of their own; only an IMGUI fallback would need one. Spike S6 (2026-12-22) flew both at scale
  1.5 and 2: they scale and fit. The Settings window opens 280 wide, too narrow for a folder
  path, so its Multiplayer section shows the path shortened, with more of it in the hover and a
  button that opens the setup dialog's field to change it.
- The stock-control annotation rules: the two race blocks on stock controls (the suit choice
  of the suit picker, 7.4, and the "allow other launch sites" option, 7.3) are clickable
  kinds, so each ships its
  greyed state, its reason text and its click-block together, reading one predicate, as the
  existing stock-screen blocks do (`StockUiDecorationQuery`), and the GUI mirror's pairing
  check covers them.
- The save-folder sweeps, `collect-logs.py` (it copies every `Parsek/<dir>` beside a save;
  `Race/` holds other players' files and should be listed, not copied whole), the
  test-batch crash reconcile (it deletes and restores a save's whole `Parsek/` folder), the
  in-game test runner's batch snapshot and restore (all three are addition A7; Parsek's own
  file collector never walks `Race/`) and the pre-Parsek backup (a race save is created by
  Parsek, so it has a footprint from birth and no backup is taken).
- The harness gates the first race commits meet: the OnSave / OnLoad characterization
  goldens, the harness library's per-verb tables and their source-sync cells (the new seam
  verbs of 15.2), the regenerated lane catalog for each new in-game category, the growth
  rule of the coverage registry, the pinned batch tallies of the specs that host a race
  category, the list of never-flown specs (`INTERIM_PIN_IDS`) and the multi-category lane
  groups.

---

## References

- `docs/dev/done/design-coop-async-multiplayer.md` - the deprecated co-op design; its sections
  4.1, 6.3, 7.1 and 13 are the ancestry of the exchange here.
- `docs/roadmap.md` Phase 15.
- `docs/parsek-game-actions-and-resources-recorder-design.md` - milestone rows and the
  once-ever walk the milestone table reads.
- `docs/dev/design-load-restores-the-save.md` - the load contracts a race save keeps.
- `docs/dev/research/multiplayer-base-refactoring-2026-11-14.md` - the measured inventory of
  the 1.1 code behind the prerefactors and additions of 15.11.
- `docs/dev/design-save-format-policy.md` - what a build keeps of data it does not know, and
  why the race mark is a scenario node of its own (6.2).
