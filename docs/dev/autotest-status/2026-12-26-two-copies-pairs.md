# RACE-30 to RACE-32: two copies of KSP in place of a second person

Authored 2026-12-26 (multiplayer, `docs/dev/plans/multiplayer/r7-owner-review.md` section 5: the list of what a second
person would show, the commands and the minutes). Three pairs for the parallel runner, NEVER FLOWN. New in the harness for them:
`[fixture.race] sharedFolder = "pair-synced"`, a folder for each half, and the step `folderSync`, a small sync client
between the two (`lib/foldersync.py`; `harness/README.md`, "A folder each, and a sync client between them"). Every pattern is held
against sample lines, and turned red by a defect, in `lib/test_race_pair_lanes.py`; the lines of RACE-32 are what the
game's own exchange, import and board wrote over two such folders without KSP.
Owed: the first flight of each pair, `flight_efficiency.py` after it, and the structure windows armed after two readings.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-30a-first-evening | operator by the calibration discipline (needs two stock-tree copies; tag `race`; half A of the pair RACE-30) | NEVER FLOWN, 5 to 7 min. Ana makes a normal game on the Create pages while a second KSP waits, flies at 600 s with an engine that burns, and later sees Bob's flight climb from her pad at its own date; both are on the board | D14 career/scene-ksc/scene-editor/scene-flight; D19 create/setup-ui/rival-ghosts/paired-copies |
| RACE-30b-first-evening | operator by the calibration discipline (half B of RACE-30) | NEVER FLOWN. Bob joins on the Join pages the game that runs in the other KSP, sees Ana's flight climb from his pad, then flies at 1200 s | D14 career/scene-ksc/scene-editor/scene-flight; D19 join/setup-ui/rival-ghosts/paired-copies |
| RACE-31a-same-first-retaken | operator by the calibration discipline (needs two stock-tree copies; tag `race`; half A of the pair RACE-31) | NEVER FLOWN, 28 to 34 min. Ana is first in space and in orbit on day 3 (RCA-1's flight), stays at her Space Center while Bob retakes both in the other KSP, and is told by the look of the minute; each half has a synced folder of its own | D14 career/scene-ksc/scene-editor/scene-flight; D19 holder-change/paired-copies/synced-folders |
| RACE-31b-same-first-retaken | operator by the calibration discipline (half B of RACE-31) | NEVER FLOWN. Bob takes in Ana's orbit, rewinds from day 3 to his launch of day 2, flies to orbit and holds both firsts | D9 rewind-to-launch; D14 career/scene-ksc/scene-editor/scene-flight; D19 retake/paired-copies/synced-folders |
| RACE-32a-two-synced-folders | operator by the calibration discipline (needs two stock-tree copies; tag `race`; half A of the pair RACE-32) | NEVER FLOWN, 7 to 9 min. Four turns over two folders that the client keeps alike: late, out of order, half written. Ana's two flights go out, Bob's two come in whole, nobody is marked, and the last look shares nothing | D14 career/scene-ksc/scene-editor/scene-flight; D19 create/paired-copies/synced-folders |
| RACE-32b-two-synced-folders | operator by the calibration discipline (half B of RACE-32) | NEVER FLOWN. Ana's first flight reaches Bob as a standing without files (the older one stays), then half written (0 of its files), then whole; he goes to the main menu during her second and finds it on his return | D14 career/scene-ksc/scene-editor/scene-flight; D19 join/paired-copies/synced-folders |
