# FFL-201: a loop from the pad to a tilted Kerbin station, a Mun station, a second Kerbin station and Duna

A made-up flight for todo LOOP-START-STILL-WAITS-AT-THE-EDGE. Before, such a flight was timed for Duna alone and docked up to 1,700 km beside its stations.
Now the ship stays docked at each until the next one is in place. Flown in the game `2027-01-01_0455` (173a4da981, 650 s), green at the first try.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-201-tilted-station-mun-station-second-station-duna-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-tilted-station-mun-station-second-station-duna-orbit`) | Green `2027-01-01_0455`. Launches 0 and 1: the ship reaches each of the three live stations within 100 m, seen from beside it, and takes no step at the edges of the Mun, Kerbin and Duna on the map | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, duna, scene-flight, sandbox |
