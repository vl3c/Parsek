# FFL-197: a loop from the pad to a Mun station, one round Minmus, a second Mun station and home

A made-up flight for todo TWO-STATIONS-OF-ONE-MOON, flights that stop at both the Mun and Minmus and at one place more. Before, the way from the one moon to
the other was timed for the moons alone, and the ship passed hundreds of km beside the station there. Now it stays docked at each stop until the next one is
in place. Flown dry by `ReplayLaneSpecTests`. Flown in the game 2027-01-01, green on the first try (`2027-01-01_0238`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-197-both-moons-second-mun-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-mun-minmus-mun-stations-home`) | PASS 2027-01-01 (`2027-01-01_0238`, 593 s). Launch 0: the ship docks with the real station round the Mun, the one round Minmus and the second one round the Mun, and enters and leaves both moons without a step, on the map as the census measures it. Launch 1: the same from Minmus on | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, minmus, mun, scene-flight, sandbox |
