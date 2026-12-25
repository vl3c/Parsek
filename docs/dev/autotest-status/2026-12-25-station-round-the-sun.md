# FFL-95: to a station round the Sun and home

Todo FLYBY-SEAM-CENSUS-MISSES-JUMPS, `docs/dev/plans/plan-slingshot-missions.md`, "Stations round the Sun". A made-up flight, flown
with no game first: both edges, the docks, the undocks and every log pattern (`ReplayLaneSpecTests`). Not flown in the game yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-95-kerbin-sun-station-and-back-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-sun-station-and-back`; tag `pending-flight`) | **NOT FLOWN.** Loops a made-up flight from the pad to a station round the Sun and home for two launches: no step at Kerbin's edge out and home, the dock with the real station under 100 m, and no jump of the map icon at the undock, each time. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, scene-flight, sandbox |
