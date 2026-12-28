# Six lanes for what friends do in an evening of multiplayer (RACE-36 to RACE-41)

What two to four players do in an evening was listed beside the lanes that prove it
(`docs/dev/plans/multiplayer/r7-owner-review.md` section 6). These six fill the gaps a player meets first. Five
flew green on their first flight, 2026-12-27; RACE-39 found a friend's ship that vanished beside its pilot. Each was played on the disk by the game's own exchange, import, board and readback code before
(`Race36LaneLogTests` to `Race41LaneLogTests`): every pattern reads what that writes, and every kind of defect named
there turns a pattern red.

New for them:

- in-game category `RaceRivalBeside`, one cell: it watches a rival's ship within 2 km for five seconds, or over the end
  of its flight, and fails on a frame without it and on a jump or a swing of a metre;
- `ListHandles kind=rivals` says how far each drawn ghost is from the player's ship (`fromShip`);
- `CheatTeleport op=orbit-direct` takes `axisUT`, the date at which the ship crosses the orbit's reference direction,
  so a ship can be put beside another on one orbit;
- `UiAction op=setup` finds a control by its place (`#3`), for the suits, whose names are stock's in the player's language;
- `[fixture.race] endDate = "now+<seconds>"`, an end that passes while the lane plays;
- the race folders `friend-nearby`, `science-start` and `weeks-away`, the overlays `plain-sandbox` and `plain-science`.

To fly: `cd harness && python run.py --lease --id <lane>`, on a leased stock-tree copy, about 28 minutes in all. Owed
after the first flights: `flight_efficiency.py`, and the recordings windows of RACE-37, RACE-40 and RACE-41 as read.

`RACE-41` was red once on d9c884bf6d (run 2026-12-27_1159): it looked at the board 4 s before the game had ended, as that boot was
slower. It waits 270 s on the pad now, not 240, and is green on b5849aa7f6 (run 2026-12-27_1316).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-36-beside-a-friends-station | operator by the calibration discipline (stock-tree, one copy; tag `race`) | LIVE-PROVEN 2026-12-27, 210 s. A friend's station 300 m before my ship on one orbit, 250 km up: drawn in every frame without a jump, before and over the end of its recording; no vessel, nothing solid | D14 sandbox, scene-ksc, scene-editor, scene-flight; D19 rival-ghosts, beside-a-rival, ingame |
| RACE-37-beside-a-friends-lander | operator by the calibration discipline (stock-tree, one copy; tag `race`) | LIVE-PROVEN 2026-12-27, 170 s. A friend's lander comes down 30 m from mine on the Mun, plants a flag, stays when its recording ends and still stands there after a warp of 99 days; my ship is not hit | D14 mun, sandbox, scene-ksc, scene-ts, scene-flight; D19 rival-ghosts, beside-a-rival, ingame |
| RACE-38-back-after-weeks | operator by the calibration discipline (stock-tree, one copy; tag `race`) | LIVE-PROVEN 2026-12-27, 117 s. Thirty flights of three friends come in at one look with all their files, play while I warp over 45 days, and leave 15 ships on the map and in the Tracking Station; under 5 ms a frame | D14 career, scene-ksc, scene-editor, scene-flight, scene-ts; D19 rival-ghosts, long-absence |
| RACE-39-shared-pad-new-suit | operator by the calibration discipline (stock-tree, one copy; tag `race`) | LIVE-PROVEN 2026-12-27, 211 s, on its second flight; the first found a product defect, fixed since (the ship stays while its pilot is outside). Two players on the desert pad at one time, the friend's pilot outside; she took a new name and suit in the Settings window in between, and I see both; the pad is empty when her flight is over | D14 sandbox, scene-ksc, scene-editor, scene-flight; D19 create, join, two-saves, launch-rules, rival-ghosts, beside-a-rival, look-change |
| RACE-40-science-game | operator by the calibration discipline (stock-tree, one copy; tag `race`) | LIVE-PROVEN 2026-12-27, 78 s. A science game: the joiner has the other's flights and her row on the board, none of her science and none of her tech; hers is as it was after a load | D14 science-mode, scene-ksc, scene-editor, scene-flight; D19 join, two-saves, science-game |
| RACE-41-game-ends-in-flight | operator by the calibration discipline (stock-tree, one copy; tag `race`) | LIVE-PROVEN 2026-12-27, and with the two messages of the end date 2026-12-28_2148, 386 s. I open the game four minutes before its end date and am told so; the end date passes while I am on the pad, and one message there says it. My later orbit is marked and counts no more, the friend keeps the first and wins, and I am told that once, at the Space Center | D14 career, scene-ksc, scene-editor, scene-flight; D19 scoring-marks, end-in-flight |
