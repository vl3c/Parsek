# Shared race folders

One folder per race, as a sync program would bring it: `race.cfg` and `players/<id>/`, and
`content.cfg` when its creator ticked gameplay mods. A spec
stages one with `[fixture.race] sharedFolder = "fixtures/race/<name>"`, and its driver step
`raceFolder` can put another one, or a part of it, over it later (`harness/README.md`, "The race
shared folder").

| Folder | What it is | Made by |
|---|---|---|
| `campaign-noretakes` | The campaign's race with "No retakes": Ana reached space and the orbit on day 3, Bob has joined and shared nothing | `RaceFixtureFolders.CampaignNoRetakes` |
| `campaign-rival` | `campaign-start` with three flights of Bob: a station in orbit, a lander on the Mun with a flag, and a hop on day 9 that is in the air while the integration lanes `RCI-1` to `RCI-8` fly | `RaceFixtureFolders.CampaignRival` |
| `campaign-start` | The race campaign before anybody flew: Ana and Bob have joined; `RCA-1-first-orbit` starts here | `RaceFixtureFolders.CampaignStart` |
| `enddate-between` | `holder-gen2`, with the end of the race between Bela's two standings | `RaceFixtureFolders.EndDateBetween` |
| `flown-orbit` | The race campaign after its first turn: Ana has flown to orbit and landed, two missions of seven flights, and holds the first flight to space and the first orbit; Bob has joined and shared nothing | KSP, in the lane `RCA-1-first-orbit` (run `2026-12-24_0054`), by `harness/tools/harvest_bdock_station.py --race-folder` |
| `gameplay-mods` | Ana has made a game with two gameplay mods, Community Tech Tree and Probes Before Crew, and nobody has joined; its `content.cfg` is made up, so no KSP is the one it was made for | `RaceFixtureFolders.GameplayMods` |
| `holder-gen1` | Ada holds the first Kerbin orbit; Bela has reached space | `RaceFixtureFolders.Holder(false)` |
| `holder-gen2` | The same race later: Bela has shared an earlier orbit | `RaceFixtureFolders.Holder(true)` |
| `noretakes-seen-first` | `holder-gen2` with "No retakes": Bela's game had Ada's orbit when Bela shared the earlier one | `RaceFixtureFolders.NoRetakesSeenFirst` |
| `pair-handshake` | One token file for the paired lanes; no race | by hand |
| `rival-station` | Ada alone: a station in orbit, a flight past the Mun, a lander on it with a flag | `RaceFixtureFolders.RivalStation` |
| `scoring-marks` | A normal game with "No retakes" that is over: every date that does not count and why (test tools, uncounted parts, another tech tree, a debug button, a retake, an unlisted flight, no date, after the end); Cora's first share is gone | `RaceFixtureFolders.ScoringMarks` |
| `three-rivals` | Ada, Bela and Cora with eight flights; Bela and Cora reach space in the same second | `RaceFixtureFolders.ThreeRivals` |
| `three-rivals-faults` | The same race with conflict copies (Ada), a newest standing that is half there (Bela), an older one changed by hand and a newer Parsek (Cora) | `RaceFixtureFolders.ThreeRivalsWithFaults` |

- The players have the sites and looks a race gives them: Ada, the creator, the stock space
  center (0) and the white suit, Bela 1, Cora 2. Each flight takes off from its player's own
  pad. A lane's own player joins as the next one and gets the next site.
- Bob of `campaign-start`, `campaign-rival` and `campaign-noretakes` is the exception: the
  campaign's second player has site 2 and the look 1.
- Every race but `scoring-marks` is a test game. Its content facts are the ones of the test library, not those of an
  install.
- `flown-orbit` is not built: it is what a game wrote in a flight, and stays as it was harvested. The
  tests hold only its recordings to the hashes of `TrajectoryCodecIdentity/manifest.tsv`.
- Never edit a file here by hand. The builders are in
  `Source/Parsek.Tests/Generators/RaceFixtureFolders.cs`, and
  `RaceFolderBuilderTests.ACommittedFolder_IsWhatTheWritersMakeToday` reds when a file is not what
  the production writers make. Run it with `PARSEK_WRITE_RACE_FIXTURES=1` to write the folders,
  then the `RegenerateManifest` fact of `TrajectoryCodecFixtureIdentityTests` with
  `PARSEK_WRITE_CODEC_MANIFEST=1`, and commit both.
- `frozen/`, when there is one, holds folders of an older `raceFormat`. They are never written
  again.
