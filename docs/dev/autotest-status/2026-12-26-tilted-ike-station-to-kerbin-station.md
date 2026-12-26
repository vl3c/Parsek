# FFL-121: a looped flight from a tilted station round Ike to a station round Kerbin

Authored 2026-12-26 (todo LOOP-STATION-ROUND-A-MOON-LEAVES-UNTURNED). A made-up flight on `pad-runway-pair`, one ship at a
time, looped: it undocks from a station round Ike on an orbit tilted by 12 degrees, leaves with no lap round Ike and docks with
a station round Kerbin. The lane looks at the first launch at the edges of Ike, Duna and Kerbin and at its dock, 6,118,142 s
after it left, and at the second launch at the edges of Ike and Duna. Steps and lines are flown with no game in
`ReplayLaneSpecTests`. Its first flight (`2026-12-26_0011`, 316 s) was red: the dock and the second launch's edges were exact
(4 m at Ike's, 0.0009 of Duna's space), but the pattern of the launch line had no minus sign, and the first launch had no map
icon, for the lane jumped away while the ship was still beside the station. Both are corrected in the lane, and it flew green
on the next try (`2026-12-26_0048`, attempt 1, 344 s, PR #3808 at 5daf72a913). The supply route of the same flight, and the stations round every other moon, are held
by `ForgedMatrixTests` and `StationsOfOtherPlanetsTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-121-ike-tilted-station-kerbin-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-ike-tilted-station-kerbin-station`) | **LIVE-PROVEN 2026-12-26: `2026-12-26_0048` PASS (attempt 1)**, after the red `2026-12-26_0011` (todo LOOP-STATION-ROUND-A-MOON-LEAVES-UNTURNED). Two launches of a looped flight that undocks from a tilted station round Ike cross the edges of Ike and Duna cleanly; the first one enters the space of Kerbin cleanly and docks with the live station there | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 duna, ike, kerbin, sandbox, scene-flight |
