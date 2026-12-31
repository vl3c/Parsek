# FFL-193: a loop back at the station it started from, and on to a second one

A made-up flight for todo LOOP-BACK-AT-ITS-START-AND-ON: docked at a Kerbin station at the start, to one round the Mun, back to the first and up to a
second one round Kerbin. As a loop it was timed without the second station and came up to it 1,900 km away. Flown dry by `ReplayLaneSpecTests`; its first flight is
owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-193-kerbin-station-mun-station-back-and-on-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-docked-kerbin-station-mun-station-same-station-and-another`) | First flight owed. Two launches: the ship docks with the real first station again, leaves it and waits beside its orbit, in flight and on the map without a jump at either end, and docks with the real second one | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, scene-flight, sandbox |
