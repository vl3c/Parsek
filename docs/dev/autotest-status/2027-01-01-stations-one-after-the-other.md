# Loops and supply routes by way of several stations, and a pushed station on a route with several ships (2027-01-01)

Todo LOOP-TWO-STATIONS-ON-ONE-ORBIT-THEN-A-PLANET, LOOP-START-STILL-WAITS-AT-THE-EDGE, ROUTE-DUNA-DOCK-GOES-BACK-A-LAP and
LOOP-MISSES-A-STATION-PUSHED-WHILE-ON-ITS-WAY. A ship waits docked until the next station is in place, also where it stands on
a stretched or tilted orbit, and a supply ship under way ends its run as it left when a station is pushed, also where several
ships fly the route. Both lanes are made-up flights.

Flown again on the same commit, all PASS: FFL-202 (`2027-01-01_2317`), FFL-203 (`_2327`), FFL-204 (`_2334`), FFL-201 (`_2339`),
FFL-183 (`_2351`), FFL-190 (`_2355`), FFL-191 (`2027-01-02_0001`) and FFL-50. FFL-42 (`2027-01-02_0012`) is
PARSEK-FAIL(expectation), a fault main has too: its third run flies right but is counted as launch 0, not 2 (todo
LOOP-COUNTS-FROM-0-AFTER-A-STATION-LOADS). It is not flown again until that is settled.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-205-stretched-duna-station-then-a-second-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair`, preset `forged-kerbin-stretched-duna-station-second-duna-station`) | **LIVE-PROVEN 2027-01-01: `2027-01-01_2301` PASS** on its first flight (429 s, commit 2ab5d5980c). Two launches running: a dock with each of two stations round Duna, the first on an orbit stretched by 0.05, and no step at the edges of Kerbin and Duna. Before, the ship docked 800 to 1,030 km beside the second. | D11, D14 (boot facts) |
| FFL-206-supply-ship-to-eve-when-a-station-is-pushed | operator by the calibration discipline (stock-minimal, `pad-runway-pair`, preset `forged-kerbin-station-mun-station-eve-station`) | **LIVE-PROVEN 2027-01-01: `2027-01-01_2311` PASS** on its first flight (237 s, commit 2ab5d5980c). The Kerbin station is pushed by 1 m/s after a supply ship left it, the game saved and loaded: the ship stays on its way, docks round Eve at its own time and delivers once. Before, it was gone or thousands of km away. | D10, D14 (boot facts) |
