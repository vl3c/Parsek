# A multiplayer game that goes on after its end date (multiplayer R7-16)

`RACE-57` opens a game that is over. Bob reached an orbit before the end and then chose another stage, until a day that is past by now; Ana's flights lie in her save and were synced only after the end. The dialog
at the end of a stage names Bob, and the lane presses its buttons: `Play another stage`, `Choose`. Being the second to choose, she starts the stage, and her flights count for it. Then the clock of the game
moves 30 days on, past the new end: she leads stage 2, and Bob has not synced since. `Stop here` takes
her to the main menu, and after a load both results still stand and nobody is asked again.

Two new actions of the seam verb `RaceCommand`: `clock ahead=<seconds>` and `press button=<text>` (`docs/dev/design-autotest-command-seam.md`). The folder `campaign-rival-goes-on` is built by
`RaceFixtureFolders`. `Race57LaneLogTests` plays the lane on the disk before a flight, with 20 kinds of defects that each turn it red. What several players do at the same moment is in `RaceStagesTwoPcTests`,
which runs whole games between simulated PCs.

The lanes whose game ends at the Space Center accept the dialog in the place of the message `The game has ended`: `RACE-14` (which now presses `Play on without points` before its pictures), `RACE-41` and
the four final boards of `RACE-35`. `RACE-9` and `RACE-10` count 24 sample boards of the window.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-57-two-stages | operator by the calibration discipline (stock-tree, one copy; tag `race`) | AUTHORED 2026-12-29, never flown (multiplayer R7-16). The end of a stage: who won, the dialog and its three choices, a new end date from its page, the points gained in the second stage, the stop with its last share and save, and both results after a load | D14 career, scene-ksc; D19 scoring-marks, stages |
