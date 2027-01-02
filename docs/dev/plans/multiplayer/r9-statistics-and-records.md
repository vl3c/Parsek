# R9: the Statistics and Records tabs

Status: plan of 2027-01-02, reviewed the same night (15 findings, all worked in below). R9-02 (the table, the shared
numbers, the comparison and every entry that reads saved flights) is built 2027-01-02, with no window yet; what building it taught is worked in, the limits in 4a.
R9-04 (trips, rounds of a world over its ground, formation, launches at once) is built 2027-01-02 as well; what a trip is stands at the end of 4a. The owner asked for the tabs in the night of 2027-01-02
(words and times at the end). R9 because R8 is the name of the solo race in the design (section 14). He wants the counting "modular and fast".

## 1. What the player gets

- **Milestones** says WHEN each player first did a thing. Three new ones without points: first supply flight, into orbit in one piece,
  into orbit by jetpack; and the first splashdown on each world with a sea.
- **Statistics** says HOW MANY times, or how much in all.
- **Records** says the BEST SINGLE one of each player and who holds it.
- Points and places stay on the Ranking tab. All tabs but Ranking show the current state, also after the end of a game.
- **Only what was flown by hand counts.** What a loop or a route repeats never does, in no total either.
- A flight that does not score (test tool, a part that does not count, after a mark on the whole save) holds no record, makes no
  milestone and is in no total. What was flown BEFORE the tool, the part or the mark still counts, as for milestones. Equal values: the earlier
  date holds it; the same value at the same second: both hold it.
- A record never brings points.

## 2. How the counting is built

Four layers. Each knows only the one before it.

    flown ship --(1 watch)--> dated notes on the recording --+
    committed recording (samples, events, ends) -------------+--(2 read once)--> facts of the recording
    facts of all recordings, joined to ships and trips --(3 rules)--> own results --> shared file
    results of all players --(4 compare)--> the two tabs

**(1) The watch** (`Recording/FlightNotes*.cs` the list and the save, `FlightNoteWatch.cs` what is noted and when, `FlightRecorder.Notes.cs` the live reads).
It notes what no sample holds. A note is a line `n = kind ut value world` of the recording's node `FLIGHT_NOTES`.
  - **Moments:** weight and value at the launch; weight, value and parts once an orbit has held for 2 s, and where a recording begins in one (so after every dock, undocking
    and switch there); the speed of a touch after 10 s off the ground, and the weight 10 s after it. A stop weighs a ship that is left before that time is over.
    Launch clamps, asteroids and comets are left out. Not noted, as nothing asks for them: kerbals aboard (the saved flight has them at any date), the moment
    of reaching space, antennas at a moment (most are extended later, so the most at once in space is noted instead).
  - **Bests:** g-force held for 1 s, thrust of all running engines, working antennas in space, thermometer hottest and coldest, barometer, gravity detector, distance from
    the middle of the home world with a signal to it, ore under a running drill, science that one antenna sent without a break.
  - A best is noted when it beats the last one by 10% and by a step worth a line, at most 32 notes of a kind for a recording. When the list is full every second
    note goes and the step doubles, so no range is ever cut off. The exact best is written at a stop, a switch, a dock, a stage and a save. So a flight cut at
    any date has the best of the part before the cut, to within one step. 2% was the plan; 10% keeps a flight near the size in section 6, and a stage, where a Re-Fly cuts, has the exact best.
  - It is off until someone turns it on: it asks the switch there is, `FactCapture.Armed`, which the entry layer sets in a multiplayer game and the next load clears (nothing
    in Recording may name the race). For the flown ship, 5 times a second of the player's time (each physics tick: the g-force with one comparison, and whether it is
    down; the drill once a second). Kerbals outside are not watched. Any other save is unchanged to the byte.
  - It lives like `Recording.DeltaVSnapshots`: a list by date with its own codec, split, joined, trimmed and copied at the same seven
    places. An additive key, so no step of the save format. A damaged line is dropped and logged, a kind of a newer Parsek is kept. Private: no rival sees a note.

**(2) The reading** (fact types in `RaceCore/Stats`, readers in `RaceExport/FlightFacts*.cs`). One pass over ONE recording makes its `FlightFacts`, a small plain
record: dates of launch and worlds, stretches on and off the ground (place, world, on water, kerbals aboard), dockings, fastest and farthest, highest and
lowest ground stood on, ground track in coarse steps, stretches flown low, burn of each engine as date ranges, what was handed over at a dock, how it
ended. A stretch that runs on past the recording's end is left **open** ("down since", "off the ground since").
  - By recording and not by ship, because after a dock both ships go on as one: read by ship, the time after the dock would count twice. Totals add each
    recording once.
  - **The join** is a second, cheap step: it puts the pieces of one ship together (`VesselIdentity`), closes the open stretches across a cut (the optimizer cuts a
    landing where it touches the ground, so the 10 seconds that make it a landing lie in the next piece), and reads no sample.
  - Several small readers share the ONE walk over the samples: `Begin`, `Sample`, `Event`, `Orbit`, `End`. A new measure is a new
    reader, and the walk does not change.
  - **The walk hands out clean samples**, so no reader has to know the traps: a stretch saved relative to another ship goes through
    `FlatPointFrameDispatch` or is a gap; speed over ground comes from the places, speed in orbit from the orbit (the saved `velocity` does not say which of
    the two it is); predicted stretches are skipped; on rails the farthest and the closest come from the orbit within the span.
  - Kept in memory for the process. Key: the recording's id, `PrecHash`, and a hash of exactly the other fields the readers use (notes, dock windows,
    crew and situation at the start, launch site, end, and the saved craft where parts are read). Read only when the recording's files are written. So a
    commit reads the new pieces alone, a rewind reads nothing, a Re-Fly reads what it changed. Results are kept too, under the same facts and links.
  - Not saved. Lost facts cost time alone. If the measurement (6) says the first reading of a large game takes too long, a cache file goes beside `own/index.cfg`.
  - It works in steps inside the frame time the export already has (`RaceSyncDriver`: 2 ms), 500 samples a step, then one mission a step for the links, then one
    entry a step (`OwnStatsPass`). It gets the frames in which nothing is prepared, derived or frozen. No thread.
  - **Nothing waits for it.** Until the facts are there a share goes out with the last numbers, and the new ones follow in one more share, within a second of the count's end (an entry that was not
    asked keeps its last number, `OwnStats.NotAsked`). In a flight they are counted and go out after it. Milestones, flights
    and the rivals' news are never held back by a statistic. A flight that cannot be read has no facts and one log line.

**(3) The rules** (`RaceCore/Stats/StatTable*.cs`). One table. An entry is ONE row that holds everything about it:

    new StatEntry("peak", Records, PerWorld(HasGround), "Highest peak", Metres, Best.Highest, rule: 1,
        hover: "The highest ground a ship or kerbal stood on.", f => f.Highest(l => l.GroundHeight))

  - The rule is a pure function of `OwnFacts` (the joined facts, the trips, the milestone rows, the flags of the rivals) and answers a
    value with its flight and date, or nothing. No rule reads a sample, the store or another rule. One rule a step, so all of them never fall in one frame.
  - Removing an entry is deleting its row and its test. Nothing else names it: the codec, the tabs, the hover, the "records held" and the logs
    run over the table.
  - An entry of a world is one row for all worlds of the game's own planet list, so planet mods come free. The list does not say which worlds have a sea: KSP's own
    are known (`CelestialBody.ocean`: Kerbin, Eve, Laythe), and of a mod's world with ground and air the line appears with the first number in it.
  - An entry with names has one row for each name the player's facts hold, such as the resources he delivered (`supply/LiquidFuel`). Every player's names together
    make the lines, each under the name the game gives it. A mod's resource comes free too.
  - A milestone without points is an entry as well (tab `Milestones`): its value is the date, the least is the best, and it is in no "records held".
  - **Trips.** An entry that needs several flights (Jool-5, the Mun and back) asks `Trips`, which follows one ship back through its docks and stages. RaceExport
    gives it the links as plain data: the branch points of `MissionCountingFlight` (flights that a Re-Fly replaced are out) and `MissionCrossTreeDock` (a
    dock with a ship of another mission). Written once, used by all of them (`ShipTrips`; what a trip is: 4a).
  - An entry that names worlds of stock (the Mun, Jool's moons) is there only when the game's own planet list has all of them (`StatEntry.NeedsWorlds`): with
    another planet pack no number of it is counted, shared or compared.
  - **Which part of a flight counts** is one date, `ScoresUntil(recording)`: the earliest of the first tool of its mission, the first part that does not count and
    the mark on the save, each as the board judges them (`RaceBoard`, `FlightTools`). One shared function. The facts keep dated steps of a best, so the
    5,000 m before a tool stay when the 6,000 m after it fall away.
  - **Pairs** (formation, launches at once) need two flights at the same second. Facts hold low stretches and burns as date ranges with a coarse
    box; only pairs that meet in both are looked at closely, in a step of their own in RaceExport, kept under both keys (`FlightPairs`, `FlightMeetings`).
    Launches at once needs no samples: the dates in the facts are enough.

**(4) Shared file and comparison.** A block `STATS` in the standing, a row for each entry that has a value:

    S { id = peak/Mun  r = 1  v = 6620  ut = 33123456.2  recordingId = ...  }

  - Results only, never samples. About 120 bytes a row, at most some 200 rows: up to 24 KB, 3 to 6 KB in an ordinary game.
  - `r` is the number of the entry's rule, raised when its rule changes. **The rows with the highest `r` among the players compete, on every PC alike**; a
    row with a lower one is shown with "another version of Parsek" in the hover and holds nothing. Unit and direction (most or least) never change under one
    id, so an older Parsek can compare a newer row too. So two PCs never name two holders.
  - An unknown block and unknown ids are passed over, as the codec already does with every block, so the race format number stays, and a
    standing without `STATS` reads as "no numbers yet".
  - A record's row names its flight. The reader takes it only when that flight is in the same standing, has the date in it and scores by the same test as a
    milestone (`RaceBoard.CheckClaims`, nothing beside it: a player whose game differs from the race's is told beside his name, and his records count as his
    milestones do). Totals are taken as stated, like the names.
  - Values are rounded to what the tab shows before they are written, so every PC compares the same digits.
  - Numbers make no news of their own: `STATS` stays out of the notes of what changed when (`NoteChanges`), so it can never move a flight's date of sharing past
    the end date. "Rivals' flags visited" also changes when a RIVAL plants a flag: it stays out of the digest and goes with the next own share.
    Until the rivals' files are read after a start it is not asked.
  - A mission whose files cannot be read now keeps its shared rows (`CarriedRows`); its record rows and the last totals are repeated as well, so one damaged
    file takes nothing away.
  - `StatBoard.Compute` runs once for each new set of standings, beside `RaceBoard`. Opening a tab computes nothing.

## 3. What is new for the rivals to see (design 4.3)

Of the one flight that holds a record: weight, value, parts, thrust, engines, antennas and kerbals aboard as a number; part temperature, pressure, gravity
and g-force; the science of one transmission; how rich the ore was under the drill, which with the flight's date tells the place; and the cargo handed over
by a supply flight flown by hand. Until now a cargo was never shared; the owner asked for these records.

Never: names of kerbals, the depot, its contents, plans, money, the science total, what a loop or route carries, that a flight was flown again. Which anomalies
were found is in the file already (as milestones); the tabs show the number alone.

## 4. The entries

W = one for each world that fits. Source: F the saved flight, N a note of the watch, T several flights of one trip, S already shared.

### Milestones without points
| Entry | Rule | Source |
|---|---|---|
| First splashdown (W: sea) | a ship down on water for 10 s after a flight | F |
| First supply flight | cargo handed over at a dock or by a claw, known when the ship undocks again (a tanker that stays docked has delivered nothing yet), by a ship that was launched and flown by hand; not launch clamps, not back to the ship it came from | F |
| Into orbit in one piece | from launch to a stable orbit round the launch world without a part dropped or lost; launch clamps may go | F |
| Into orbit by jetpack (W: ground) | a kerbal leaves the ground and reaches a stable orbit there with no ship | F |

### Statistics
| Entry | Rule | Source |
|---|---|---|
| Launches | as the Timeline counts them | S |
| Landings | down for 10 s after at least 10 s off the ground; a splashdown counts; kerbals and debris do not | F |
| Dockings | two ships become one in space or on the ground, each once | F |
| Kerbals outside | each time a kerbal left a ship | F |
| Ships recovered, ships crashed | how a ship's last flight ended; debris and kerbals do not count, and neither does a crashed stage that was let go with nobody aboard and not flown afterwards (4a) | F |
| Time in flight | of each ship the time off the ground up to its last flight, added up; a coast in space that nobody flew counts, up to a dock in it (4a) | F |
| Distance driven | way over ground of a ship that has wheels, wheels down; a kerbal on foot, a sliding lander, the roll before a takeoff and after a landing do not count | F |
| Debris left in orbit | each dropped stage or broken-off piece whose recording ends in a stable orbit, also when it was deleted later. Pieces that break off debris itself are not recorded and so not counted | F |
| Worlds visited, worlds landed on | of the game's worlds without the own one; visited = a ship or kerbal was in its sphere of influence, the Sun's too; landed = a ship was down for 10 s | F |
| Flags planted | as shared | S |
| Anomalies discovered | of those the game has; never which | S |
| Rivals' flags visited | a ship or kerbal stood within 100 m of a rival's flag while it stood; each once, not on Kerbin. The flags as the rivals' files have them | F, S |
| Fleet: ships in space, on the ground | what stands there now, two own totals | F |
| Supply flights flown, routes set up | the first as the milestone; the second the routes there are now (`RouteStore`) | F, S |

### Records of a world
| Entry | Rule | Source |
|---|---|---|
| Fastest landing (W: ground, not the own) | the first launch of the trip (4a) to a touchdown that holds 10 s | T |
| Around by air (W: air) | round the world below a third of its air, past within 10 degrees of the opposite point, end within 50 km of the start | F |
| Around by land or water (W: ground) | the same, never over 30 s off the ground at once, back to within 50 km and never more than 10 degrees; several flights of one ship are one trip | T |
| Highest peak, lowest point (W: ground) | ground a ship or kerbal stood on for 10 s | F |
| Deepest dive (W: sea) | | F |
| Deepest in the air (W: no ground) | and the recording goes on for 10 s after it | F |

### Records, by what is measured
| Group | Entries | Source |
|---|---|---|
| Speed | Mun and back; Mun and Minmus in one trip; Jool-5; fastest ship; fastest to orbit; fastest docking (launch to dock); fastest on wheels | T, F |
| Distance | farthest from and closest to the Sun; longest drive; longest glide; longest rover jump; longest jetpack hop on the Mun; farthest signal; longest mission | F, N |
| Ships | heaviest and most expensive in orbit; most parts in orbit (all three: launched or put together there, the ship as it orbits); heaviest to orbit in one piece; heaviest landed in one piece; lightest to land and return; cheapest Mun trip; most solid boosters at once; most thrust; most antennas; most stages brought home; biggest formation; most own launches at once | N, T, F |
| Trips, in full (4a) | Mun and back: a ship landed on the Mun and a landing at home, no kerbal needed; Mun and Minmus, Jool-5: a kerbal aboard at each landing and at home | T |
| Ships at the same time | formation: ships of different launches, all within 200 m of one of them for 10 s, in the lowest third of the air; launches at once: ships between leaving the ground of the own world and space at the same moment, at least two, only ones that reached space | T |
| Explored | most worlds landed on in one trip; most anomalies; most anomalies in one trip; richest ore spot | T, S, N |
| Supply, most in one flight | one for each resource; most stops on one flight; leanest tanker | F, N |
| Landings | hardest survived; closest to the own pad after space; highest parachute jump; most kerbals landed | F, N |
| Instruments | hottest and coldest reading; highest pressure; strongest gravity; hardest g-force; most science in one transmission | N, F |
| Hall of shame | biggest crash (parts lost at once); most ships crashed; most debris left in orbit | F |

Hall of shame is not in "Records held". Exact limits of each (how long a g-force lasts, what a glide is) stand in the entry's hover text and its
test; where the sketch notes already have one, that one is used.

**Left out on purpose:** saved by Re-Fly (would show a crash nobody can see), biggest asteroid (each game has its own), weakest gravity, science of a lab
(all would tie).

**Ore:** stock draws the seed of its ore map at random for each save (`ResourceScenario.Seed`, saved as `GameSeed`), so the same spot is rich in one game and
poor in another. A new game gives every player the seed made from the game's id, as `game.Seed` already is (`RaceOreMap`). Games created before have no "richest ore
spot": the rule asks the SAVE whether its seed is the one of the game's id, and not the shared file. That needs nothing new in the file, and a save that
got its seed in another way (an older Parsek, an edited save) is found out too. With the seed stock saves the one of Breaking Ground's surface features, so those
are at the same places for everybody as well.

### 4a. What a saved flight does not tell, and the limits that follow

Found on the committed fixtures while building R9-02. Each limit has a test.

- **Down or not.** The recorder's word changes late (`EnvironmentHysteresis`: 0.5 s between ground and air, 3 s on a world without air), and on a world without air it
  says "down" of every ship below 100 m that is in no orbit. So the time of touch and start comes from the height over the ground, which is saved while the word is
  "down". **A hop shorter than 0.5 s in air, or 3 s on a world without air, is not seen**: two landings or two drives around it are one.
- **Splashdown.** No sample says "water", and no height over the water is saved. A ship is on water when it is down at sea level, on a world with a sea, with the ground
  below it; a change between water and ground counts once it has held for 3 s.
- **A dropped stage is a ship.** One with a probe core is no debris to Parsek, so a stage that falls back and breaks would make its player "most ships crashed".
  The nearest thing the data has: such a recording names the ship it hung on (`ParentAnchorRecordingId`); one that was undocked, or that the player switched to, does not.
  It counts as a ship once it was flown in a recording of its own or had a kerbal aboard. Gap: a Re-Fly of the stage keeps the name, so a crash in that one is not counted.
- **Glide:** from the lowest third of the air to a landing within 5 s of the last sample, with no engine burning and no parachute open, at least 1 km, and at least twice as far as the ship
  came down. Without the last limit every falling capsule glides.
- **Round by air:** past 170 degrees from its start, back to within 50 km; more than 60 s between two samples in the air breaks it.
- **A stable orbit** clears the air (or the ground) by 2 km, because an orbit read from two samples half a second apart is not exact.
- **Deepest dive** is the depth of the ship's middle; under 10 m it is a hull that floats.
- **A coast that nobody flew** is in no recording. Of a ship that was left in space and is in space in its next flight, it is time in flight: nothing lands by itself. After a ship's last
  flight nothing is added.
- **Longest drive** is all the way on wheels between two flights, stops within it: where a recording ends says only when the player left the rover.
- **Cargo:** less than one unit is what a tank loses by rounding; electric charge is no cargo. Stored parts are one row, "parts".
- **What the watch noted** (source N) is there for flights flown after R9-03 in a multiplayer game alone. An older flight has no number in those entries.
- **Undocking** is saved as no dropped part. "In one piece" asks the other ships of the launch: one that began before the orbit came off it. Gap: a piece with no probe core
  that was undocked is debris and is not seen.
- **In one piece** also means no dock on the way. Landed in one piece needs a launch, a time in space and every part of the launch 10 s after the landing.
- **Heaviest, most expensive, most parts in orbit** are weighed when the ship comes into the orbit or a flight begins there. What a kerbal builds on to it in orbit counts from the next
  flight on. Fuel from a drill on a caught asteroid too.
- **Leanest tanker:** only the first docking, as fuel taken on the way was not in the weight at the launch; not after a drill ran; not on the ground of the launch world,
  where a truck would win. Stored parts are left out: their weight is not saved.
- **Hardest landing** takes the sink speed of the last physics tick before the touch, and no part may be lost for 10 s. It does not fall back on the samples, which are up to some
  seconds old and say more than the truth for a ship that brakes.
- **Hardest g-force:** of a ship that is destroyed, the last 10 s do not count. Every other reading counts to the end.
- **Most thrust** asks for a flight that reached space, before or after it.
- **Most antennas:** those built into pods and probe cores are left out (stock's type `INTERNAL`), and so is one that is not extended or is broken.
- **Farthest signal:** from the middle of Kerbin, while the ship is connected home. In a game without CommNet there is none.
- **Strongest gravity** is read as stock's detector reads, up to three radii above a world.
- **Most science in one transmission** adds what one antenna sent while it stayed busy, divided by the science setting of the game. Stock pays a transmission out in pieces and
  names no antenna: it is the busy one that sends that subject. What a lab sends names no experiment and is not heard.

**What a trip is** (`ShipTrips`, R9-04). One launch on the own world makes one trip, and all that came up with it is on it.

| | |
|---|---|
| It begins | with the launch. A ship that starts from another world, or again from the own ground without a launch, begins none |
| A dock | joins both ships. What comes of it is on the trip of each |
| An undock, a dropped stage | both pieces go on with it; of the pieces that Parsek calls debris nothing is asked |
| A lander that leaves its mother ship and comes back | its landings count for the mother ship from the dock on. One that never came back to a ship that landed later counts only by its own launch |
| A ship of another launch | what it did between meeting a ship of this launch and coming back to one counts, when that one landed somewhere later. What it did before they met does not, and a station that never lands collects nothing of its visitors |
| A kerbal who changes ships | takes the trip along. One who walks over from a ship that was not on it brings neither that ship's launch nor its landings |
| It ends | for each ship of it by itself, with a landing of 10 s on the own world out of space. What flies on from there is no part of it, and a hop that never reached space ends nothing |
| Its clock | begins with the first launch of all ships that were ever joined up to then, so a tanker that waited in orbit for a year is a year. Where one of these launches is not known, or a flight of such a ship cannot be read, there is no time at all; the numbers of worlds and anomalies stay |

- **Cheapest Mun trip** adds up the value at launch of every ship that led to the landing at home (`TripLanding.Launches`), nothing off for a recovery. **Lightest to land and return**
  takes only a trip with one launch. Where a launch was not noted there is no number.
- **Gaps, each to the player's disadvantage:** who is aboard is not saved by name, so a crew that is fetched home by a ship launched later ends the trip of that ship, not of the one they came
  with. A stop at an old station lets the clock begin with the station's launch.
- **Mun and back** needs no kerbal: the sketch asks for none, and a probe that comes back is a round trip. Jool-5, and Mun and Minmus after it, are the players' own challenge, which is one with a crew.
- **Around by land:** on wheels, sliding or afloat, of one ship. Over 30 s off the ground is a flight, and begins it anew; so does a ship that stands more than 1 km from where its last
  flight left it (another ship carried it) and a gap in the recording that is off the ground. Of the Mun 50 km are 14 degrees, of Gilly more than the whole world: so never over 10 degrees.
- **Formation:** 200 m is about the farthest at which a player sees what the other ship is; all within that of ONE ship, so that a wing of five may be 400 m wide. Looked at once a second between
  samples of at most 9 s apart. Two ships in orbit are left out (a dock is no formation), and so is the upper air, where two stages of one climb would do. Two pieces of one launch are never two.
- **Launches at once:** the same moment is that of the timeline, so a rewind and a second launch make two. A launch that broke up before space does not count, or five sounding rockets on the pad would.

## 5. The tabs

As the sketches with all eight suggestions of the review the owner took (2027-01-02 01:24): five tabs of 88 px; one sentence under the tabs; the holder's cell is filled
with the player's color; Records opens folded and remembers what was opened; a record that names a world is under that world, the others
under what is measured; "min" for minutes; an empty cell stays empty, an empty record row too, and its hover says "Nobody yet" (owner, 01:27); "you" and
"not scoring" beside a name; four columns always; a site's height on Ranking; "Fleet". Statistics shows a gray 0. Ranking's buttons after the end are
"Final score", "Current score" and "What next...".
Built (R9-05, design 7.13 "as built"): one drawing routine for Milestones, Statistics and Records (`UI/SpaceRaceWindowUI.Table.cs`) over rows that a pure class
makes (`UI/SpaceRaceTable.cs`), with the words in `UI/SpaceRaceText.Stats.cs`. Decided on the way: the columns stand in the order of the Ranking on every
tab, so nobody's column moves; a world where anybody did anything has a line of its own on both tabs that have worlds; in a narrow column funds and science lose
their word and then a date its time; the first column of Milestones keeps how many installed parts do not count, and how many milestones are open moved to
the hover of its sentence. Pictures: 13 sample boards more in the state gallery (`spacerace.statistics.*`, `spacerace.records.*`), and `spacerace.board.numbers`.

## 6. Fast: what is allowed

Measured by the PC thread on a copy of the owner's big career (the save never leaves the PC), and as a unit test on the largest committed fixture.

| | Budget |
|---|---|
| While flying | under 0.05 ms a physics tick, no garbage; nothing outside a multiplayer game |
| First reading after a load | at most 2 ms in a frame, spread; 2 s of work for 1,000 flights, about 20 s by the clock, and nothing waits for it |
| A commit | the new flight alone, under 50 ms of work, spread |
| A rewind, a scene change | no flight read again; all rules together under 20 ms, spread. A Re-Fly reads what it changed |
| Opening a tab | nothing computed; a built table is kept until a standing changes |
| A flight's notes in the save | under 1 KB |
| The shared file | under 25 KB more at the very most |

Measured 2027-01-02 on the committed fixtures (mono, a cloud machine, so the PC is the one that decides):

| | |
|---|---|
| Reading | 2 us a sample, 0.3 to 0.5 ms a flight: 1,000 flights about half a second of work |
| What the reading leaves to tidy | 56 bytes a flight at each snapshot, 7 KB to open a flight (what is kept of it included), 37 bytes a sample; before it was 4.3 KB, 16 KB and 110 bytes, and in the owner's career (814 flights, 320,000 samples, read in 0.4 s of work) the tidying was the only step over 3 ms, about 40 |
| Links | 137 steps and 14 ms for 67 missions with 359 flights; the longest step, telling the ships apart (`VesselIdentity.Resolve`), 4 ms, so about 10 ms at 1,000 flights. That is over the 2 ms, once after each change |
| The join and all rules | 50 ms for a third of the fixtures (4,400 steps, the links with them); in the save with 110 flights under 1 ms |
| Is anything new | 2.5 us a flight at each snapshot |
| Notes of a flight (R9-03) | about 37 bytes a note. To the Mun and back, all of it climbing, under 1.4 KB, and 2.5 KB with a thermometer, a barometer and a gravity detector aboard: over the 1 KB planned |
| The watch (R9-03) | no garbage at a tick, as a unit test over two million ticks; the live reads are measured at each stop since R9-06 (`Watch cost:` in the log), and RACE-54 holds the mean under 0.05 ms (green 2027-01-02); 1.1 us a tick over a whole hop in RACE-66a |
| Trips | 0.1 ms for 45 flights with 4 launches, a launch a step |
| Pairs | under 0.1 ms where no two launches met low in the air, as in every fixture; each pair that did is a step of its own, read once |
| Round a world | 0.1 ms for a way of 350 degrees that never closes; 50 to 150 ms before by estimate. Hours of circles just outside the goal (3,000 degrees of them) still take 150 ms |

On a save that is not in the repository: `PARSEK_STATS_SAVE=<folder of the save>` and the test `FlightFactsCorpusTests.TheTimesOfASaveOfYourOwn`. It prints times and
numbers, no names (`dotnet test --logger "console;verbosity=detailed"`; of the mono runner only `-xml FILE` has the output). Its first round has the time of compiling in it. What took 10 ms or more
says how long the processor worked and how often memory was tidied.

## 7. Steps, each a pull request

1. **R9-01** the plan and the rulings in the design (this file, 4.3, 6.1, 7.13, 10, 11).
2. **R9-02** the table, the block `STATS`, the comparison, with the entries that need no new reading (S); the walk, the join and the simple entries (F). Measure.
3. **R9-03** the watch and its notes, with their entries (N), and the ore seed of new games. Built.
4. **R9-04** trips, rounds of a world, formation (T and the pairs). Built.
5. **R9-05** the two tabs, the changed header and Ranking, KSC heights, the gallery's states. Built; the pictures of the game are looked through (GUI-4, 2027-01-02).
6. **R9-06** lanes. Built; RACE-54 and RACE-66 green. In RACE-54: the watch in the game against what stock reads (`RaceStats`), its notes, its cost, and the flight
   counted. **RACE-66a/b**: two players with flown careers (Ana's has landings, a splashdown after a fly-by of the Mun and dropped stages, Bob's a dock with fuel handed over),
   each in a KSP of its own, and one short hop flown live for the notes. The harness works 15 entries out again from the shared samples and ends, by rules of its own
   (`harness/lib/racestats.py`, over `racefolder.py`), and compares them for both players: `PARSEK-FAIL(race-stats)` on a wrong number, a missing row or another holder than the board names.

   **What the harness does not work out.** What needs a flight's private notes, or cargo, parts and instruments, which no shared file has: the lane asks five such rows to be there and in a sane range.
   Trips, pairs, drives and glides: a second copy of those rules would repeat the first, and their table tests hold them. And where a ship came down on a world with no air (4a).

**Tests.** Each entry has one table test: a flight that counts, one just under the limit, one that does not score. One test holds that every entry has a rule,
a unit, a hover within the tooltip budget and a unique id, that ids and rule numbers only ever grow (a pinned list), and that no module but the table names an
entry. Property tests on every committed fixture: a flight cut in two gives the same results as the whole one; a dock counts nothing twice; results are the same in
any order of the flights. Two standings with unlike rule numbers give the same holder on both PCs.

## 8. Rulings of the owner (2027-01-02, Romania)

00:17 to 00:54, 00:58, 01:02 to 01:14, 01:24 to 01:27: see the design, section 0. In short: two tabs; milestones when, statistics how many, records the
best one; "we cound what was manually achieved, not automated"; most of a resource in one delivery, not in all; no newest records; points only on
Ranking; "we need to count total even if players or game deletes debris"; "make sure we architect the bean counting correctly so its modular and fast";
"yes, we can remove later" to the further entries; "yes" to all eight suggestions; the empty row stays empty, "put "Nobody yet" in the hover text".
