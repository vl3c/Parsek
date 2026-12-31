# FFL-187: a route's ship that circles right after its undock stays beside the station

A made-up flight to two stations 40 km apart as a supply route, for todo ROUTE-CIRCLING-DEPARTURE-STEPS. Its ship begins to circle two seconds after it
undocked from the station where the player sits, and used to step 327 m aside then. The lane measures it beside the station on every frame up to 5 s into
the wait (within 180 m; it flies off at 18 m/s, the speed of its laps), looks at the end of the wait 21,001 s later, and compares every place the ship was
drawn at with the calculated flight afterwards. Flown dry by `RouteTimelineLaneTests`. Green `2026-12-31_0337`, 402 s, at a2474c64.

The first flight, `2026-12-31_0217`, green, 321 s, at 081f8e97, was on the made-up flight of FFL-171 (1.7 km aside before). With PR 4172 that one is turned
with the station it leaves and no longer circles there. 9 of 44 made-up routes from the ground over two stations, with a base after them or not, still do.

LSD-24 (`2026-12-31_0223`) and LSD-25 (`2026-12-31_0229`) flew once more, green, for the same change: their map marker of the leaving ship was made 10.9 km to the side and put right 0.1 s later.
LSD-7 (`2026-12-31_0234`) and LSD-11 (`2026-12-31_0236`), whose ships leave a station too, are green as well.

FFL-97 (`2026-12-31_0202`, 930 s) is green with the probes that leave their ship as flown (todo LOOP-PROBE-APART-FROM-ITS-SHIP-ROUND-THE-SUN), and
once more (`2026-12-31_0355`, 917 s) with the carrier that stays behind (todo LOOP-SHIP-LEFT-ON-THE-WAY-STAYS-INSIDE).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-187-circles-from-beside-the-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-two-near-stations`) | **GREEN** `2026-12-31_0337`. A route's ship leaves the real first station and circles from beside it with no step; one delivery at each of two stations | D10 delivery, resource-cargo, dispatch-cadence |
