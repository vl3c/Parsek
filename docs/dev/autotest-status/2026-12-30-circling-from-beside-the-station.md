# FFL-187: a route's ship that circles right after its undock stays beside the station

The made-up flight of FFL-171 as a supply route, for todo ROUTE-CIRCLING-DEPARTURE-STEPS. On its second run the ship begins to circle two seconds after it
undocked from the station where the player sits. It used to rush 200 m sideways in those two seconds and then step 1.7 km. The lane measures it beside the
station on every frame up to 13 s into the wait (within 100 m), looks at the end of the wait 4,748 s later, and compares every place the ship was drawn
at with the calculated flight afterwards. Flown dry by `RouteTimelineLaneTests`; not flown in the game yet.

LSD-24 and LSD-25 fly once more for the same change: their map marker of the leaving ship was made 10.9 km to the side and put right 0.1 s later.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-187-circles-from-beside-the-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-two-stations-ground`) | Dry; not flown yet. A route's ship leaves the real first station and circles from beside it with no step; one delivery at each of two stations a run | D10 delivery, resource-cargo, dispatch-cadence |
