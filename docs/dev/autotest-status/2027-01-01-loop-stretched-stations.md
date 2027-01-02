# FFL-202: a loop from the pad to a stretched Mun station and on to a stretched Duna station

A made-up flight for todo LOOP-START-STILL-WAITS-AT-THE-EDGE. Until now only stations stretched by 2.5% at most were met on the way to another planet,
and the ship raced over to a near one in its last seconds. Now it meets stations stretched up to 25% and goes over to them in the last 5 minutes, at
30 m/s at most, earlier where more than some 5 km are left, and takes up the station's other speed on the way. Flown dry by `ReplayLaneSpecTests`. First flight `2027-01-01_0818`
(501 s): green.

The dry run of a lane now draws the ways to and from its stations too (`DryFlight`), as the game does: without them it showed this flight a jump of 113 km
after the undock that the game does not have.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-202-stretched-mun-and-duna-stations-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-stretched-mun-station-stretched-duna-station`) | Green `2027-01-01_0818`, first flight. Launches 0 and 1: the ship slides over to both live stations and reaches each within 100 m, seen from beside it, and takes no step at the edges of the Mun, Kerbin and Duna on the map | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, duna, scene-flight, sandbox |
