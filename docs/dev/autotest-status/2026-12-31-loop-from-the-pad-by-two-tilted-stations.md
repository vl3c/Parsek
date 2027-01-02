# FFL-196: a loop from the pad by two tilted Kerbin stations to one round the Mun

A made-up flight for todo LOOP-BACK-AT-ITS-START-AND-ON, the way out: from the pad to a Kerbin station tilted by 5 degrees, up to a second one and on to
one round the Mun. Before, it was timed by the first station alone and came up to an empty place. Now the ship goes round beside the first for whole laps
until the second is in place, and waits at the second for the Mun. Flown dry by `ReplayLaneSpecTests`.
First flight `2026-12-31_2133` (877 s, build b997bd255c): PARSEK-FAIL on four log patterns, everything else as the lane asks: every dock with the real
station, both waits, the way into the Mun's space, no anomaly. The four asked for the map's lines of the wait at the second station under the recording that
ends there. The ship waits at the seam of two recordings, and the map has one marker per flight, which goes over to the later one in that frame
(`Chain map vessel re-pointed`). They name the later one now; all 25 patterns match the log of that run. Not flown again then.
2027-01-01: one more pattern, for todo LOOPED-SHIP-DRAWN-TWICE-IN-A-WAIT: in the flight scene the recording that ends at the wait stops being drawn there.
Flown green 2027-01-01_2237 (885 s, build fb9df732), all patterns matched.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-196-kerbin-ground-two-tilted-stations-mun-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-two-tilted-stations-mun-station`) | Flown `2026-12-31_2133`, its four wrong patterns corrected on that log. Launch 0: the ship docks with the real first station, goes round beside it for whole laps, in flight and on the map without a jump at either end, docks with the real second one, waits there for the Mun, enters its space cleanly and docks with the real station there. Launch 1: the same from the second station on, after a wait of 42 hours | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, scene-flight, sandbox |
