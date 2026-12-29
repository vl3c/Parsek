# A multiplayer game that goes on after its end date (multiplayer R7-16)

`RACE-57` opens a game that is over. Bob reached an orbit before the end and then chose another stage, until a day that is past by now; Ana's flights lie in her save and were synced only after the end. The dialog
at the end of a stage names Bob, and the lane presses its buttons: `Play another stage`, `Choose`. Being the second to choose, she starts the stage, and her flights count for it. Then the clock of the game
moves 30 days on, past the new end: she leads stage 2, and Bob has not synced since. `Stop here` takes
her to the main menu, and after a load both results still stand and nobody is asked again.

Two new actions of the seam verb `RaceCommand`: `clock ahead=<seconds>` and `press button=<text>` (`docs/dev/design-autotest-command-seam.md`). The folder `campaign-rival-goes-on` is built by
`RaceFixtureFolders`. `Race57LaneLogTests` plays the lane on the disk before a flight, with 20 kinds of defects that each turn it red. What several players do at the same moment is in `RaceStagesTwoPcTests`,
which runs whole games between simulated PCs.

First flights on adca306216: `RACE-57` (`2026-12-29_0358`) and `RACE-14` (`2026-12-29_0400`) found no `Play another stage` / `Play on without points`. KSP's welcome window of a new career was open, and the
dialog comes over no other window. The message stood in its place, as designed. Both lanes now press that window's button first, as a player does, and
`[Race] The end of a stage: the question waits: reason=` says what the dialog waits for. In `RACE-57` the first result so comes as a message, the second in the dialog.

The lanes whose game ends at the Space Center accept the dialog in the place of the message `The game has ended`: `RACE-14` (which now presses `Play on without points` before its pictures), `RACE-41` and
the four final boards of `RACE-35`. `RACE-9` and `RACE-10` count 24 sample boards of the window.

Second flights on 488f2faf43: `RACE-14` green (`2026-12-29_0427`). `RACE-57` (`2026-12-29_0423`) did every step and found every line, and was red `race-folder-leak` by a fault of the check:
a standing names whose share counts at an end (design 6.1), and `racefolder.py` let another player's id stand only under `SEEN`. It now lets it stand in the three places that the design gives it
(`NAMES_OTHERS`), and nowhere else. The corrected check was run over the folder and save which that flight kept: PASS, 0 findings (8 before). Its next flight was green
(`2026-12-29_0709`, on a2f12dd4ab).

Green on adca306216: `RACE-41` (`2026-12-29_0403`), `RACE-9` (`2026-12-29_0408`), `RACE-10` (`2026-12-29_0409`).

`GUI-4` was red on the same commit (`2026-12-29_0615`, `mock not applied ... spacerace.board.mid-race ... missing=day 52`): not a fault of the game. The nine extra scoring rows had pushed Minmus below the
sample window, which draws only rows in view. The samples are now 800 px high in place of 640, and `WhatThePicturesOfTheTableAreToldApartBy_IsInView` fails when a longer table hides what a picture is told
apart by. The lane also takes the three pictures of the stages (`second-stage`, `fifth-stage`, `second-stage-over`), which it did not. Green on eff188ab68 (`2026-12-29_0453`), all 24 pictures.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-57-two-stages | operator by the calibration discipline (stock-tree, one copy; tag `race`) | AUTHORED 2026-12-29 (multiplayer R7-16). `2026-12-29_0358` on adca306216 INVALID (`racecommand-press-timeout`). `2026-12-29_0423` on 488f2faf43: every step done, red by the folder check alone; the corrected check passes on the folder and save which that run kept (0 findings in 29 + 44 files). The run stays recorded as PARSEK-FAIL. `2026-12-29_0709` on a2f12dd4ab: PASS. The end of a stage: who won, the dialog and its three choices, a new end date from its page, the points gained in the second stage, the stop with its last share and save, and both results after a load | D14 career, scene-ksc; D19 scoring-marks, stages |
