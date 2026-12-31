# FFL-194: a looped ship comes back to a station that was pushed between its two docks

The ship docks with the real station, goes to a second one and comes back; the player has moved the first station meanwhile, so the second dock is
with its replay. The far watch goes on with the ship at that undock (todo FAR-WATCH-ENDS-AT-A-SECOND-UNDOCK). The steps are flown with no game by
`ReplayLaneSpecTests`, which also holds the log patterns to the lines the code writes. The rule itself is held by
`PushedStationTests.AStationPushedBetweenTwoDocks_IsTheRealOneAtTheFirstAlone`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-194-loop-ship-back-at-a-station-pushed-between-its-docks | operator by the calibration discipline (stock-minimal) | Green `2026-12-31_1656` (commit 1eda719aa6). First flight `2026-12-31_1623` red, a fault of the game: the second dock was not drawn and the watch ended there; its dry flight is red without the fix. A looped flight from the pad to a Kerbin station, a second one and back to the first, pushed by 3.9 m/s while the ship is on its way back: after a save and a load the ship docks at its own time with the replay of the station, and the far watch goes on with the ship at the undock | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, sandbox, scene-flight, warp-rails |
