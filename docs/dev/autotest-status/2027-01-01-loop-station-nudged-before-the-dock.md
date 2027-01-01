# FFL-203 and FFL-204: a station near home is nudged while a looped or supply ship bound for Duna is under way

Two made-up flights for todo LOOP-MISSES-A-STATION-PUSHED-WHILE-ON-ITS-WAY. A loop met the nudged station beside its place and jumped at the dock; a
supply ship was put on the new launches at once, and its dock passed without the delivery. Both are flown dry, by `ReplayLaneSpecTests` and
`RouteTimelineLaneTests`, and both are red there on main before the fix. Both were green on their first flight, on commit 3c0e9d2668;
FFL-204 flew under its first, longer name `FFL-204-supply-ship-under-way-when-the-station-it-left-is-pushed`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-203-loop-station-nudged-before-the-dock | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-station-duna-station`) | PASS `2027-01-01_1126`. The Kerbin station is pushed by 2.9 m/s ten minutes before the looped ship docks, the game saved and loaded: the ship reaches the real station within 100 m, leaves with it and takes no step at the edge of Kerbin on the map | D9 fast-forward; D11 reaim-lambert; D14 kerbin, scene-flight, sandbox |
| FFL-204-supply-ship-when-the-station-it-left-is-pushed | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-mun-station-kerbin-station-duna-station`) | PASS `2027-01-01_1136`. The Mun station is pushed by 2.9 m/s after its supply ship left, the game saved and loaded: the ship ends its run as it left, docks with the real Kerbin station at its own time and delivers 10 LiquidFuel once | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, mun, sandbox, scene-flight, warp-rails |
