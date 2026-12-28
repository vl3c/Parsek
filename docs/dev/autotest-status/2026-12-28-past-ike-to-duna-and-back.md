# FFL-143: a looped flight past Ike to the ground of Duna and back meets Ike

FFL-11's made-up flight with a close pass of Ike on the way in (part of todo FLYBY-SEAM-CENSUS-MISSES-JUMPS). The lane loops it for two
launches, reads that the coasts to and from Ike are aimed (`moonBesideTheGround=aimed`) and that nothing steps at the edges of
Duna and Ike. `ReplayLaneSpecTests` flies its steps dry and checks its log patterns. Owed: its first flight, then
`flight_efficiency.py`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-143-kerbin-past-ike-duna-and-back | operator by the calibration discipline (stock-minimal) | NEVER FLOWN (authored 2026-12-28). A looped flight past Ike to Duna's ground and home: Ike met on both launches, no step at the edges of Duna and Ike | D9 fast-forward; D11 reaim-lambert |
