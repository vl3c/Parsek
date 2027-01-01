# Shared race folders

One folder per race, as a sync program would bring it: `race.cfg` and `players/<id>/`. A spec
stages one with `[fixture.race] sharedFolder = "fixtures/race/<name>"`, and its driver step
`raceFolder` can put another one, or a part of it, over it later (`harness/README.md`, "The race
shared folder").

| Folder | What it is | Made by |
|---|---|---|
| `campaign-noretakes` | The campaign's race with "No retakes": Ana reached space and the orbit on day 3, Bob has joined and shared nothing | `RaceFixtureFolders.CampaignNoRetakes` |
| `campaign-rival` | `campaign-start` with three flights of Bob: a station in orbit, a lander on the Mun with a flag, and a hop on day 9 that is in the air while the integration lanes `RCI-1` to `RCI-8` fly | `RaceFixtureFolders.CampaignRival` |
| `campaign-rival-goes-on` | `campaign-start` with one flight of Bob, a station in orbit. After the end that `RACE-57` gives the game he chose another stage, until 2026-12-30 | `RaceFixtureFolders.CampaignRivalGoesOn` |
| `campaign-start` | The race campaign before anybody flew: Ana and Bob have joined; `RCA-1-first-orbit` starts here | `RaceFixtureFolders.CampaignStart` |
| `enddate-between` | `holder-gen2`, with the end of the race between Bela's two standings | `RaceFixtureFolders.EndDateBetween` |
| `flown-orbit` | The race campaign after its first turn: Ana has flown to orbit and landed, two missions of seven flights, and holds the first flight to space and the first orbit; Bob has joined and shared nothing | KSP, in the lane `RCA-1-first-orbit` (run `2026-12-24_0054`), by `harness/tools/harvest_bdock_station.py --race-folder` |
| `friend-duna-loop` | Ada alone, with a looped made-up flight round the Sun to Duna: two ships in turn, two launches of each, from 77904859 s on, two under way at once (`RACE-48`) | `FlownLoopFolders` |
| `friend-loops` | Ada alone, with two looped missions: a hop that leaves every 600 s from 2000 s on until she turned the loop off at 3500 s, and a ship to an orbit that leaves once a turn of Kerbin from 44098.9 s on (`RACE-43`) | `RaceFixtureFolders.FriendLoops` |
| `friend-mun-loop` | Ada alone, with a looped flight past the Mun told launch by launch: fifteen, one each 51007.2 s from 73007.2 s on (`RACE-44`) | `RaceFixtureFolders.FriendMunLoop` |
| `friend-mun-station-loop` | Ada alone, with a looped made-up flight from the pad to her station 50 km over the Mun: twelve launches from 126909.9 s on, nine of them turned into the plane the station has by then. The station has the persistentId of a stock Jumping Flea (`RACE-49`) | `FlownLoopFolders` |
| `friend-nearby` | A sandbox game in which Bob's ships are where Ana's are: a station on a round orbit 250 km over Kerbin, and a lander with a flag 30 m from the ship of `mun-landing-recorded` (`RACE-36`, `RACE-37`) | `RaceFixtureFolders.FriendNearby` |
| `friend-station-loop` | Ada alone, with a looped made-up flight from the pad to her station and home again: twelve launches, one each 9660 s from 109660 s on. The station has the persistentId of a stock Jumping Flea (`RACE-46`) | `FlownLoopFolders` |
| `friend-supply-route` | Ada alone, with a supply route from the pad to her station, shared at three moments: switched on, its second ship held, its third gone. A ship each 7245 s from 157960 s on but the second. The station has the persistentId of a stock Jumping Flea (`RACE-47`) | `FlownLoopFolders` |
| `friend-supply-route-paused` | The same race later: the route was paused at 180395 s, while its fourth ship was under way | `FlownLoopFolders` |
| `holder-gen1` | Ada holds the first Kerbin orbit; Bela has reached space | `RaceFixtureFolders.Holder(1)` |
| `holder-gen2` | The same race later: Bela has shared an earlier orbit | `RaceFixtureFolders.Holder(2)` |
| `holder-gen3` | And later still: Bela has landed on the Mun, where nobody was before | `RaceFixtureFolders.Holder(3)` |
| `noretakes-seen-first` | `holder-gen2` with "No retakes": Bela's game had Ada's orbit when Bela shared the earlier one | `RaceFixtureFolders.NoRetakesSeenFirst` |
| `pair-handshake` | One token file for the paired lanes; no race | by hand |
| `rival-base-route` | Ada alone, with a supply route from her station 150 km up to her base and back, a ship each 14490 s from 115240 s on. The base stands 314 m north of the launch pad of the second space center and has the persistentId of a stock Jumping Flea (`RACE-51`) | `FlownLoopFolders` |
| `rival-circling-route` | Ada alone, with a supply route from her pad to her station 200 km up and on to one 240 km up: the first ship, at 105382.3 s, circles from two seconds after its undock (`RACE-63`) | `FlownLoopFolders` |
| `rival-hurrying-loop` | Ada alone, with the flight of `station-stay-recorded` looped: at the second launch, 4350922.9 s, the ship hurries by 7.76 s to be at its station in time (`RACE-58`) | `FlownLoopFolders` |
| `rival-led-in-route` | Ada alone, with a supply route from the flight of `duna-depot-undocked`: at the second launch, 102726398.7 s, the ship is led in along the orbit of its station round Duna (`RACE-59`) | `FlownLoopFolders` |
| `rival-long-stay` | Ada alone, with a supply route between three stations on orbits tilted by 20 degrees, the first ship at 322256 s; it stays docked at the second for 34 minutes. That station has the persistentId of a stock Jumping Flea (`RACE-50`) | `FlownLoopFolders` |
| `rival-pauses` | A sandbox game in which two flights of Bob each have a pause that nobody recorded: a ship on the orbit of the station of `friend-nearby`, recorded to 2000 s and again 1.34 s later, and a camp 524 m south of the stock launch pad, to 1400 s and again 1.76 s later; the first pieces do not say how they ended (`RACE-60`) | `RaceFixtureFolders.RivalPauses` |
| `rival-pushed-station-loop` | Ada alone, with a looped flight from her pad to a station 150 km up, on to one 300 km up and to one round the Mun, after the first station was raised by 3,000 m: the ship of the first launch told, at 143515.9 s, circles beside its planned orbit from 50 s after its undock (`RACE-64`) | `FlownLoopFolders` |
| `rival-station` | Ada alone: a station in orbit, a flight past the Mun, a lander on it with a flag; the station's mission is looped, a launch each turn of Kerbin from 22549 s on | `RaceFixtureFolders.RivalStation` |
| `rival-tour-route` | Ada alone, with a supply route from her pad past Eve to her station round Duna: one launch, at 216489974 s, its orbits worked out for it (`RACE-53`) | `FlownLoopFolders` |
| `science-start` | A science game before anybody shared: Ana alone (`RACE-40`) | `RaceFixtureFolders.ScienceStart` |
| `scoring-marks` | A normal game with "No retakes" that is over: every date that does not count and why (test tools, uncounted parts, another tech tree, a debug button, a retake, an unlisted flight, no date, after the end); Cora's first share is gone | `RaceFixtureFolders.ScoringMarks` |
| `thirty-loops` | Ada, Bela and Cora with ten looped missions each: twelve hops, twelve ships to an orbit and six flights of Ada past the Mun (`RACE-45`) | `RaceFixtureFolders.ThirtyLoops` |
| `three-fleets` | A game with the communication network: one ship of Ada in orbit, two of Bela and three of Cora, a probe, a relay and a lander, each on a circle of its own (`RACE-65`) | `RaceFixtureFolders.ThreeFleets` |
| `three-rivals` | Ada, Bela and Cora with eight flights; Bela and Cora reach space in the same second | `RaceFixtureFolders.ThreeRivals` |
| `three-rivals-faults` | The same race with conflict copies (Ada), a newest standing that is half there (Bela), an older one changed by hand and a newer Parsek (Cora) | `RaceFixtureFolders.ThreeRivalsWithFaults` |
| `weeks-away` | `campaign-start` with Cora and Dan, after Ana was away for weeks: Bob, Cora and Dan have flown ten missions each on days 2 to 41, hops and orbits in turn, the last one of Dan to the Mun (`RACE-38`) | `RaceFixtureFolders.WeeksAway` |

- The players have the sites and looks a race gives them: Ada, the creator, the stock space
  center (0) and the white suit, Bela 1, Cora 2. Each flight takes off from its player's own
  pad. A lane's own player joins as the next one and gets the next site.
- Bob of `campaign-start`, `campaign-rival`, `campaign-rival-goes-on`, `campaign-noretakes` and `weeks-away` is the exception: the
  campaign's second player has site 2 and the look 1.
- Every race but `scoring-marks` is a test game. Its content facts are the ones of the test library, not those of an
  install.
- `flown-orbit` is not built: it is what a game wrote in a flight, and stays as it was harvested. The
  tests hold only its recordings to the hashes of `TrajectoryCodecIdentity/manifest.tsv`.
- `friend-duna-loop`, `friend-station-loop` and the two of `friend-supply-route` are made-up flights of `LoopRules/ForgedFlights.cs`, looped or
  sent as a route, and shared by the game's own export (`Source/Parsek.Tests/Race/FlownLoopFolders.cs`). The last digits of a planned launch depend on the machine's
  maths library, so they are not held to the byte: `FlownLoopFoldersTests` holds the loops they tell to the ones told today, and
  writes them with `PARSEK_WRITE_RACE_FIXTURES=1`.
- Never edit a file here by hand. The builders are in
  `Source/Parsek.Tests/Generators/RaceFixtureFolders.cs`, and
  `RaceFolderBuilderTests.ACommittedFolder_IsWhatTheWritersMakeToday` reds when a file is not what
  the production writers make. Run it with `PARSEK_WRITE_RACE_FIXTURES=1` to write the folders,
  then the `RegenerateManifest` fact of `TrajectoryCodecFixtureIdentityTests` with
  `PARSEK_WRITE_CODEC_MANIFEST=1`, and commit both.
- `frozen/`, when there is one, holds folders of an older `raceFormat`. They are never written
  again.
