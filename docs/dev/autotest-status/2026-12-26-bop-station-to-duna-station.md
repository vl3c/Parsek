# FFL-140: a looped flight from a station round Bop to a station round Duna

Authored 2026-12-26 (todos LOOP-FIRST-LAUNCH-TO-A-DUNA-STATION and LOOP-ONE-FRAME-BESIDE-ITS-PATH). A made-up flight on
`pad-runway-pair`, looped: it undocks from a station 30 km over Bop and docks with a station 60 km over Duna. On its first
launch the straight line between the two planets is 65 degrees steep, the window that jumped at the edge of Duna's space and
was not drawn at the dock. The lane looks at the edges of Bop, Jool and Duna and at the dock, 29,450,399 s after the launch.
Steps and lines are flown with no game in `ReplayLaneSpecTests`. Its first flight (`2026-12-26_1607`, 272 s, 02f604d378) was
green: 31 km of 48,000 at the edge of Duna, and 897 samples of the ship at the station round the dock. The supply route of the same
flight is held by `ForgedMatrixTests` and `NoFrameBesideThePathTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-140-bop-station-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-bop-station-duna-station`) | **LIVE-PROVEN 2026-12-26: `2026-12-26_1607` PASS (attempt 1)** (todo LOOP-FIRST-LAUNCH-TO-A-DUNA-STATION). The first launch, whose way in is steep, crosses the edges of Bop, Jool and Duna cleanly and is drawn at its dock with the live station | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 bop, duna, jool, sandbox, scene-flight |
