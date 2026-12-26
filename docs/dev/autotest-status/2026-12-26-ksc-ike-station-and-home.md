# FFL-122: a looped flight from the KSC to a tilted station round Ike and home

Authored 2026-12-26 (todo LOOP-THERE-AND-BACK-TO-A-FAR-MOONS-STATION-JUMPS, PR #3824), green on its first flight
(`2026-12-26_0851`, attempt 1, 439 s, at 5d3e7a8839). A made-up flight on
`pad-runway-pair`, looped: from the pad to a station 100 km over Ike on an orbit tilted by 12 degrees, docked until the window
home, down at Kerbin. The lane looks at the first launch at all six edges (Kerbin, Duna and Ike, out and home) and at its dock,
7,197,979 s after it left, and at the second launch at the four edges of Duna and Ike and at its dock, 7,687,490 s after it
left. In the game the steps were 3 m and 2 m as the ship came to Ike and 0 m at the other edges looked at. Steps and lines are flown with no game in `ReplayLaneSpecTests`. The other far moons' stations and bases are held by
`FarMoonThereAndBackTests`, and the supply route of the same flight by `ForgedMatrixTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-122-kerbin-ike-station-and-back-loop | operator by the calibration discipline (stock-minimal; tag `flown`; `pad-runway-pair` + preset `forged-kerbin-ike-tilted-station-and-back`) | **LIVE-PROVEN 2026-12-26: `2026-12-26_0851` PASS (attempt 1)** (todo LOOP-THERE-AND-BACK-TO-A-FAR-MOONS-STATION-JUMPS). Two launches of a looped flight to a tilted station round Ike and home cross the edges of Duna and Ike cleanly both ways, the first one also those of Kerbin, and both dock with the live station | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 duna, ike, kerbin, sandbox, scene-flight |
