# A supply route that turns its path at the dock: one new lane, two old patterns

Authored 2026-12-27 for commit 7626f9679 (todo ROUTE-DOCKED-TIME-IN-RUN), not flown yet. No lane had a
launch that turns: LSD-14 and LSD-18 fly between stations that go round almost together, so a turned
path never meets the next one there, also with the stations moved by half a degree either way.

FFL-141 plays the made-up flight of FFL-105 as a route. Launch 0 turns its path at the second station: it
is docked there 1,901 s instead of 7,287 and is at the third station 9,894 s sooner. "Before" is the same
dry flight with the turn switched off, which reds 16 of the lane's 23 required patterns; with it on,
`RouteTimelineLaneTests` matches every pattern, also with a load that takes two minutes longer. The spec
passes `run.py --dry-run`.

Read on the first flight: that the launch moves by no more than about a second with the player's station
loaded, and that the ship is drawn on the second station again after the load while docked.

LSD-14 and LSD-18, flown green again (`2026-12-27_2323`, `2026-12-27_2328`), each needed one pattern changed: the line of the first launch says now why it is not
turned, in the middle of what they pinned. Their launches, waits and docks do not move. Both owe a flight.
FFL-105 and FFL-109 are loops and need nothing; the other route lanes flown dry need nothing either.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-141-three-stations-turned-at-the-dock-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-three-stations`; 352 s) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_2308`, its first flight). A route over three stations: launch 0 is turned (`afterDock=turned docked=[+1301.11]`), keeps its stay over a save and a load while docked, leaves the real second station at 117473.2 (122859.0 without the turn) and docks at the real third one at 119889.5 (129783.8); launch 1 is not turned and meets both. 10 LiquidFuel at each stop, once a run | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, sandbox, scene-flight, warp-rails |
