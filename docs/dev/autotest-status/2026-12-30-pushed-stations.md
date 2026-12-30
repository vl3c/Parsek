# FFL-164 and FFL-165: stations pushed by up to 5 m/s stop no supply route and no loop

The player's docks and RCS push a station a little. Up to 5 m/s in total a route goes on and a loop docks with the real station (todo
PUSHED-STATION-LONG-STAYS, `docs/dev/route-and-loop-rules.md`, "The limit"). The steps of both lanes are flown with no game by
`RouteTimelineLaneTests` and `ReplayLaneSpecTests`, which also hold their log patterns to the lines the code writes. On main before the change
the dry flight of FFL-164 never launches: the route is held. LSD-2 is re-pinned: the station's own speed limit is 15 m/s and more now, not 2.
Every kind of flight and push is held by `PushedStationTests`. FFL-164 (`2026-12-30_1347`) and FFL-165 (`2026-12-30_1418`)
are green. The first flight of FFL-165 (`2026-12-30_1353`) flew right and was red on one pattern alone: it asked for a line the log holds back for a
minute (`firstLaunch=`), and now reads the one written with every build (`phaseAnchor=113251.86`). Older lanes flown with the change, all green: LSD-2
(`2026-12-30_1401`), LSD-14 (`2026-12-30_1405`), LSD-18 (`2026-12-30_1410`), FFL-159 (`2026-12-30_1418`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-164-route-to-pushed-stations | operator by the calibration discipline (stock-minimal) | **GREEN `2026-12-30_1347` (371 s).** A supply route over three stations round Kerbin, each pushed by about 4.5 m/s before the route is made: it is not held, launches by the stations' laps of today, docks twice at both real stations and delivers | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, sandbox, scene-flight, warp-rails |
| FFL-165-loop-finishes-its-run-when-stations-are-pushed | operator by the calibration discipline (stock-minimal) | **GREEN `2026-12-30_1418`.** The same flight looped, two of its stations pushed 80 s after a launch: that ship leaves the real second station when it would have without the push, the next launch is timed by the changed laps and docks at the real, pushed third station | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, sandbox, scene-flight, warp-rails |
