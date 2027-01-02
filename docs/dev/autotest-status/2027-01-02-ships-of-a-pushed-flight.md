# Ships under way when a push changes how many a flight needs (2027-01-02)

Todo ROUTE-LOSES-ITS-SHIPS-WHEN-A-PUSH-CHANGES-THEIR-NUMBER. A flight that waits docked for a moon before it leaves for another planet lost
ships under way when a station was pushed by metres. Now how its ships are counted is noted, saved and kept.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-209-supply-ships-at-ike-when-the-duna-station-is-pushed | operator by the calibration discipline (stock-minimal, `pad-runway-pair`, preset `forged-duna-station-ike-station-kerbin-station`) | NEW, flight owed. Flown dry by `RouteTimelineLaneTests`. | D10 delivery / resource-cargo / dispatch-cadence; D14 duna / ike / kerbin |
| FFL-210-looped-ships-at-ike-when-the-duna-station-is-pushed | operator by the calibration discipline (stock-minimal, `pad-runway-pair`, same preset) | NEW, flight owed. Flown dry by `ReplayLaneSpecTests`. | D9 fast-forward; D11 reaim-lambert; D14 duna / ike / kerbin |

To fly again on this branch: FFL-132 (the same route with no push), FFL-196 and FFL-201 (loops that wait docked near home), FFL-203 and FFL-204 (a station pushed near home).

Flown for the change before this one (PR 4306), all green: FFL-208 `2027-01-02_0341` (186 s), FFL-206 `2027-01-02_0345` (199 s) and FFL-42 `2027-01-02_0350` (962 s).
