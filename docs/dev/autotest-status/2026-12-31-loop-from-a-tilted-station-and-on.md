# FFL-195: a loop from a tilted station by the Mun, back and on to a second one

A made-up flight for todo LOOP-BACK-AT-ITS-START-AND-ON: docked at a Kerbin station tilted by 5 degrees at the start, to one round the Mun, back to the
first and up to a second one. Before, it was timed without the second station and came up to an empty place. Now the ship goes round beside the first for
whole laps, one on launch 0 and 48 on launch 1, until the second is in place. Flown dry by `ReplayLaneSpecTests`.
Green on the first flight, `2026-12-31_1809` (commit 327fa22e01, 624 s).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-195-tilted-kerbin-station-mun-station-back-and-on-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-docked-tilted-kerbin-station-mun-station-same-station-and-another`) | Green `2026-12-31_1809`. Two launches: the ship docks with the real tilted station again, goes round beside it for whole laps, in flight and on the map without a jump at either end, and docks with the real second one | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, scene-flight, sandbox |
