# FFL-178 and FFL-179: a station of a tilted moon and one of its planet, then another planet

Authored 2026-12-30 (todo LOOP-TILTED-MOON-AND-PLANET-STATIONS), flown green the same day at 2e11a27003, both on the first attempt, every edge clean. Two made-up flights on `pad-runway-pair`: from a station
round Minmus to one round Kerbin and on to one round Duna (a loop), and from a station round Eve to one round Gilly and on to one
round Kerbin (a supply route whose two ships take turns). The part round the planet is turned onto the planet's station, the part
round the moon onto the moon's, and the coast between them is aimed anew with one burn. Steps and lines are flown with no game in
`ReplayLaneSpecTests` and `RouteTimelineLaneTests`; the other way round of each, Pol and Bop, tilted, stretched, moved, lost and pushed
stations, one more place afterwards and an update in mid-run are held by `StationsOfOtherPlanetsTests` and `ForgedMatrixTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-178-minmus-station-kerbin-station-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-minmus-station-kerbin-station-duna-station`) | **Flown green `2026-12-30_2334` (590 s).** Two launches of a looped flight leave the live station round Minmus, dock with the live one round Kerbin, wait docked for the window (6,416 s and 6,188 s) and cross every edge cleanly; the first one is seen leaving beside the Kerbin station and docks with the live one round Duna | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 duna, kerbin, minmus, sandbox, scene-flight |
| FFL-179-eve-station-gilly-station-kerbin-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-eve-station-gilly-station-kerbin-station`) | **Flown green `2026-12-30_2345` (434 s).** The first of a supply route's two ships crosses the edge of Gilly cleanly both ways, docks with the live station there, leaves beside it 45,877 s later and docks with the live one round Kerbin; the second ship does so a window later; each brings 10 LiquidFuel to each station once | D10 delivery, dispatch-cadence, resource-cargo; D11 reaim-lambert, station-phase-lock; D14 eve, gilly, kerbin, sandbox, scene-flight |
