# FFL-166 and FFL-167: stations farther off than a push of 5 m/s, followed as the ship reaches them

A station that is farther off than 5 m/s can push it is followed while the ship changes its last coast by at most 100 m/s, at a later dock too (todo
PUSHED-STATION-LONG-STAYS and TURNED-APPROACH-NOT-LED-AT-A-LATER-DOCK, `docs/dev/route-and-loop-rules.md`, "The limit"). The steps of both lanes are flown
with no game by `RouteTimelineLaneTests` and `ReplayLaneSpecTests`, which also hold their log patterns to the lines the code writes. LSD-3, LSD-5 and LSD-6
move their station by 60 km now instead of 20, which a ship with a longer coast reaches.

Both flew green on their first flight (e762f518): the stations read as 10.0, 15.0 and 28.0 km off (a push of 5 m/s allows 7.0, 10.7 and 19.7), the docks
are within 4 cm of the real stations, and the largest step on the way is 0.38 m.

Flown again after the review's fixes, at a1348902, all green on the first attempt: FFL-166 (`2026-12-30_1714`), FFL-164 (`_1720`), FFL-165 (`_1743`), LSD-3
(`_1750`), LSD-5 (`_1756`) and LSD-6 (`_1805`) with their station 60 km away, FFL-102 (`_1807`, the Mun station is slid over to) and FFL-171 (`_1817`, on time at
its second station on launch 1, before 14 s late). #4139 was merged in after that; its lane FFL-172 is flown dry with this change by `ReplayLaneSpecTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-166-route-follows-stations-farther-than-a-push | operator by the calibration discipline (stock-minimal) | **GREEN `2026-12-30_1605` on its first flight (353 s).** A supply route over three stations round Kerbin that were raised by 10, 15 and 28 km before the route is made: each reads as followed, the route is not held, docks twice at both real stations and delivers | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, sandbox, scene-flight, warp-rails |
| FFL-167-loop-follows-stations-farther-than-a-push | operator by the calibration discipline (stock-minimal) | **GREEN `2026-12-30_1611` on its first flight (331 s).** The same flight looped, its second and third stations raised by 15 and 28 km: the launch is timed by them as they orbit now and docks at both real stations | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, sandbox, scene-flight, warp-rails |
