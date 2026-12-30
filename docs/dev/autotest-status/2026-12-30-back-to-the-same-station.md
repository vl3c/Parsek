# FFL-170: a looped flight that docks with one station twice, with the Mun in between

A made-up flight for todo MOON-TURN: from the ground to a station round Kerbin, down to the Mun and back to the same station. The lane loops it for
two launches and reads both docks from beside the real station, both edges of the Mun with the crossing census, and the laps it goes into and leaves
with the map open. Before the change the second dock was 1,600 km beside the station. Flown dry by `ReplayLaneSpecTests`, and green in the game.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-170-kerbin-station-mun-ground-same-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-station-mun-ground-same-station`) | **LIVE-PROVEN on its first flight `2026-12-29_2358`.** Docks with the real station on the way out and on the way home, no step at the edges of the Mun, two launches | D9 fast-forward; D11 station-phase-lock |
