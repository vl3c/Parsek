# FFL-124 and FFL-125: a dock at a tilted station round Duna, then Duna's ground

Authored 2026-12-26 (todo LOOP-TILTED-STATION-THEN-GROUND), both green on their first flight, at 7f273e4a2f. Two made-up flights on `pad-runway-pair`, both from
the pad to a station 200 km over Duna on an orbit tilted by 15 degrees. In the first the ship goes on to land on Duna and is
looped: the lane looks at two launches, at the edge of Duna, at the dock with the live station, at the undock 85,791 and
136,498 s later, and at the landing from beside the ship. In the second it goes on to a base on the ground and is run as a
supply route from the Space Center: both tanks are read after each dock of two runs. Steps and lines are flown with no game in
`ReplayLaneSpecTests` and `RouteTimelineLaneTests`. Stretched and steeper stations, Eve, Moho and Dres, a stay in samples, a
station that was moved or lost and 200 launches running are held by `TiltedStationThenGroundTests` alone.

What the flights read. FFL-125: no step at the edge of Duna (gaps of 34 and 46 km, within the lane's limit), both docks at
0.00 m, docked waits of 85,191 and 135,898 s, the landing at most 54 m from where it is watched. After the undock the ship
slides off the station fast, 497 m in 2.1 s, which the todo entry lists as left as it is. FFL-124: one delivery at each dock of
both runs, at 31051557.1, 31139080.1, 51245244.8 and 51383475.0; none skipped or lost. After its flight the marks and save
names of FFL-125 were renamed from its first number (`ffl123`) to `ffl125`; its steps and times are the same.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-125-duna-tilted-station-landing-loop | operator by the calibration discipline (stock-minimal; tag `flown`; `pad-runway-pair` + preset `forged-kerbin-duna-tilted-station-landing`) | **LIVE-PROVEN 2026-12-26: `2026-12-26_1415` PASS** (attempt 1, 533 s) (todo LOOP-TILTED-STATION-THEN-GROUND). Two launches of a looped flight enter the space of Duna cleanly, dock with the live station on its tilted orbit, stay docked until the landing place has come round, leave the live station and land on the recorded spot | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 duna, kerbin, sandbox, scene-flight |
| FFL-124-duna-tilted-station-base-route | operator by the calibration discipline (stock-minimal; tag `flown`; `pad-runway-pair` + preset `forged-kerbin-duna-tilted-station-base`) | **LIVE-PROVEN 2026-12-26: `2026-12-26_1416` PASS** (attempt 1, 676 s) (todo LOOP-TILTED-STATION-THEN-GROUND). Two runs of a supply route deliver 10 LiquidFuel to the station on its tilted orbit and, a day of Duna or two later, 10 to the base on the ground, each once and at the modelled second | D10 delivery, dispatch-cadence, resource-cargo; D14 duna, kerbin, sandbox, scene-ksc, warp-rails |
