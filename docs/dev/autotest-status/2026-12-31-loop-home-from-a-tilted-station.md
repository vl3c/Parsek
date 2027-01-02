# FFL-198: a loop from the pad to a Mun station, a tilted Kerbin station and home

A made-up flight for todo LOOP-SLIDES-HOME-FROM-A-TILTED-STATION-IN-SECONDS. Before, the ship raced from the station to its own path, 25 to 38 km aside, in the
40 s before its burn for home. Now it slides over in its next recordings too. Flown dry by `ReplayLaneSpecTests`. Flown in the game 2027-01-01: the first run
(`2027-01-01_0248`) flew right, but its last step asked to stop a far watch the game had already ended; without that step it is green (`2027-01-01_0307`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-198-home-from-a-tilted-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-mun-station-tilted-station-home`) | **CHANGED 2027-01-01 for the near camera that ends at 50 km, GREEN `2027-01-02_0101`** (the far watch is stopped before the next step; design-far-watch.md 8.4). PASS 2027-01-01 (`2027-01-01_0307`, 569 s). Launch 0 on the map: no step of the icon or the line at the undock, the burn, the edge of the air and 20 km up. Launch 1 in a far watch: the ship makes no jump over the same stretch. Both slide at less than 100 m/s | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, scene-flight, sandbox |
