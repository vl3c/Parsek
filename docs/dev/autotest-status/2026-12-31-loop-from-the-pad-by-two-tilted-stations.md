# FFL-196: a loop from the pad by two tilted Kerbin stations to one round the Mun

A made-up flight for todo LOOP-BACK-AT-ITS-START-AND-ON, the way out: from the pad to a Kerbin station tilted by 5 degrees, up to a second one and on to
one round the Mun. Before, it was timed by the first station alone and came up to an empty place. Now the ship goes round beside the first for whole laps
until the second is in place, and waits at the second for the Mun. Flown dry by `ReplayLaneSpecTests`. Not flown in the game yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-196-kerbin-ground-two-tilted-stations-mun-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-two-tilted-stations-mun-station`) | Authored, first flight owed. Launch 0: the ship docks with the real first station, goes round beside it for whole laps, in flight and on the map without a jump at either end, docks with the real second one, waits there for the Mun, enters its space cleanly and docks with the real station there. Launch 1: the same from the second station on, after a wait of 42 hours | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, scene-flight, sandbox |
