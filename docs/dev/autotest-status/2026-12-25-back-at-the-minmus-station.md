# FFL-100: a looped flight from the pad to a Minmus station, a base, back to the station and home

Authored 2026-12-25 (todo MOON-TURN, the line on a moon whose ground turns under its station). A made-up flight on
`pad-runway-pair`, looped, two launches running, which wait 7.6 and 9.1 hours beside the station for the ground. Steps and
lines are flown with no game in `ReplayLaneSpecTests`. Green on its first
flight, `2026-12-25_2145` (44d595f1e0, 541 s, 465 s of it in 13 warps). The supply route of the same flight, the one from a
Kerbin station and back, and the one by the Mun to a Kerbin station are held by `ForgedMatrixTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-100-minmus-station-base-station-home-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-minmus-station-base-station-home`) | **GREEN 2026-12-25** on its first flight (`2026-12-25_2145`; todo MOON-TURN). A looped ship docks with the live station round Minmus, waits beside it for the ground, comes back from the base and docks with it again, and crosses the edge of Minmus cleanly, on two launches | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, minmus, sandbox, scene-flight |
