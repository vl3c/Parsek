# FFL-90: a fast trip on an open path round the Sun, looped

Todo FLYBY-SEAM-CENSUS-MISSES-JUMPS, step 7 of `docs/dev/plans/plan-reaim-two-arc-trips.md`. TOF-2 recorded the trip; this lane loops
it. Owed: its first flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-90-fast-jool-trip-loop | operator by the calibration discipline (stock-minimal, `jool-fast-trip-recorded`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN.** Loops the recorded trip to Jool in 0.39 of the usual time for two launches, one window apart: each is aimed on an open path as fast, out of Kerbin's space and into Jool's with no step (`ReplayLaneSpecTests`). | D9 fast-forward; D11 reaim-lambert; D14 kerbin, jool, scene-flight, sandbox |
