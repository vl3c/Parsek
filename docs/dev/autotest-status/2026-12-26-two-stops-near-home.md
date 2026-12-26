# FFL-130 to FFL-132: two stops near home before another planet, as loops and as a supply route

Authored 2026-12-26 (todo LOOP-STOP-NEAR-HOME-BEFORE-ANOTHER-PLANET), none flown yet. Three made-up flights on `pad-runway-pair`
that dock or land at two places near home and then fly to a station of another planet: Mun station, the Mun's ground, Duna (a
loop); Mun station, Kerbin station, Duna (a loop); Duna station, Ike station, Kerbin (a supply route with two ships that take
turns). Each waits at the second place for its window. Steps and lines are flown with no game in `ReplayLaneSpecTests` and
`RouteTimelineLaneTests`; the other way round of each shape, Minmus, Gilly, the moons of Jool, tilted, stretched, moved and lost
stations are held by `StationsOfOtherPlanetsTests`, `MoonCarriedLegTests` and `ForgedMatrixTests` alone. Not watched by a lane:
the way into Ike's space, where the ship steps by up to 0.8% of that space (8 km), because Ike's orbit is stretched.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-130-mun-station-ground-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-mun-station-ground-duna-station`) | **NEVER FLOWN.** Two launches of a looped flight leave the live station round the Mun, land on the Mun, wait there for the window and cross the edges of the Mun and Kerbin cleanly; the first one crosses Duna's and docks with the live station there | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 duna, kerbin, mun, sandbox, scene-flight |
| FFL-131-mun-station-kerbin-station-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-mun-station-kerbin-station-duna-station`) | **NEVER FLOWN.** Two launches of a looped flight leave the live station round the Mun, dock with the live one round Kerbin, wait docked for the window (8,643 s and 373,342 s) and cross every edge cleanly; the first one is seen leaving beside the Kerbin station and docks with the live one round Duna | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 duna, kerbin, mun, sandbox, scene-flight |
| FFL-132-duna-station-ike-station-kerbin-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-duna-station-ike-station-kerbin-station`) | **NEVER FLOWN.** A supply route whose two ships leave Duna's station together, dock at the live station round Ike and go on at one window each: the drawn ship leaves beside that station after 569,115 s and docks with the live one round Kerbin; every run brings its 10 LiquidFuel to each once | D10 delivery, resource-cargo, dispatch-cadence; D11 reaim-lambert, station-phase-lock; D14 duna, ike, kerbin, sandbox, scene-flight |
