# FFL-124 and FFL-125: a dock at a tilted station round Duna, then Duna's ground

Authored 2026-12-26 (todo LOOP-TILTED-STATION-THEN-GROUND), not flown yet. Two made-up flights on `pad-runway-pair`, both from
the pad to a station 200 km over Duna on an orbit tilted by 15 degrees. In the first the ship goes on to land on Duna and is
looped: the lane looks at two launches, at the edge of Duna, at the dock with the live station, at the undock 85,791 and
136,498 s later, and at the landing from beside the ship. In the second it goes on to a base on the ground and is run as a
supply route from the Space Center: both tanks are read after each dock of two runs. Steps and lines are flown with no game in
`ReplayLaneSpecTests` and `RouteTimelineLaneTests`. Stretched and steeper stations, Eve, Moho and Dres, a stay in samples, a
station that was moved or lost and 200 launches running are held by `TiltedStationThenGroundTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-125-duna-tilted-station-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-duna-tilted-station-landing`) | **AUTHORED 2026-12-26, first flight owed** (todo LOOP-TILTED-STATION-THEN-GROUND). Two launches of a looped flight enter the space of Duna cleanly, dock with the live station on its tilted orbit, stay docked until the landing place has come round, leave the live station and land on the recorded spot | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 duna, kerbin, sandbox, scene-flight |
| FFL-124-duna-tilted-station-base-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-duna-tilted-station-base`) | **AUTHORED 2026-12-26, first flight owed** (todo LOOP-TILTED-STATION-THEN-GROUND). Two runs of a supply route deliver 10 LiquidFuel to the station on its tilted orbit and, a day of Duna or two later, 10 to the base on the ground, each once and at the modelled second | D10 delivery, dispatch-cadence, resource-cargo; D14 duna, kerbin, sandbox, scene-ksc, warp-rails |
