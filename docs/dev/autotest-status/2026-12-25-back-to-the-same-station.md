# FFL-96: a looped flight comes back to the station round Duna it went to Ike from

Authored 2026-12-25 (todo LOOP-BACK-TO-THE-SAME-STATION). A made-up flight on `pad-runway-pair`, two launches: from a
station round Kerbin to one round Duna, down to a base on Ike, and back to the same Duna station. The player sits on that
station at both docks and both undocks of each launch; the edges of Ike are crossed on the map. The docks are 5574676 and
5632583 s after the first launch and 5572417 and 5648898 s after the second. Steps and lines are flown with no game in
`ReplayLaneSpecTests`. Green on its second
flight, `2026-12-25_1707` (1,071 s, commit a9ab13b5eb): all four docks 0.00 m from the real station, all four edges of Ike clean.
The first, `2026-12-25_1625`, was INVALID on a step's time: the second launch waits 6.5 hours docked, which the lane now jumps
over from the pad. The same shape by way of Kerbin's ground, and the supply routes, are held by
`ForgedMatrixTests` and `StationThenItsMoonTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-96-duna-station-ike-base-and-back-loop | operator by the calibration discipline (stock-minimal; tag `flown`; `pad-runway-pair` + preset `forged-kerbin-duna-station-ike-base-duna-station`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_1707` PASS** (todo LOOP-BACK-TO-THE-SAME-STATION). A looped flight docks with the live Duna station, waits docked until Ike is in reach, crosses both edges of Ike cleanly and docks with the same live station again, and leaves it both times | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, duna, ike, sandbox, scene-flight |
