# Loops and supply routes by way of several stations, and a pushed station on a route with several ships (2027-01-01)

Todo LOOP-TWO-STATIONS-ON-ONE-ORBIT-THEN-A-PLANET, LOOP-START-STILL-WAITS-AT-THE-EDGE, ROUTE-DUNA-DOCK-GOES-BACK-A-LAP and
LOOP-MISSES-A-STATION-PUSHED-WHILE-ON-ITS-WAY. A ship waits docked until the next station is in place, also where it stands on
a stretched or tilted orbit, and a supply ship under way ends its run as it left when a station is pushed, also where several
ships fly the route. Both lanes are made-up flights.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-205-stretched-duna-station-then-a-second-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair`, preset `forged-kerbin-stretched-duna-station-second-duna-station`) | Not flown yet; flown dry by `ReplayLaneSpecTests`. Two launches running: a dock with each of two stations round Duna, the first on an orbit stretched by 0.05, and no step at the edges of Kerbin and Duna. Before, the ship docked 800 to 1,030 km beside the second. | D11, D14 (boot facts) |
| FFL-206-supply-ship-to-eve-when-a-station-is-pushed | operator by the calibration discipline (stock-minimal, `pad-runway-pair`, preset `forged-kerbin-station-mun-station-eve-station`) | Not flown yet; flown dry by `RouteTimelineLaneTests`. The Kerbin station is pushed by 1 m/s after a supply ship left it, the game saved and loaded: the ship stays on its way, docks round Eve at its own time and delivers once. Before, it was gone or thousands of km away. | D10, D14 (boot facts) |
