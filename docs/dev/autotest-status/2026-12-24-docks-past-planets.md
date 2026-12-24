# FFL-91: a flight past another planet that docks with a station

Todo FLYBY-SEAM-CENSUS-MISSES-JUMPS, `docs/dev/plans/plan-slingshot-missions.md`, "Docks". One made-up flight, flown with no
game first: every edge, both docks and every log pattern (`ReplayLaneSpecTests`). **Not flown yet.**

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-91-kerbin-past-eve-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-past-eve-duna-station`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN.** Loops a made-up flight from the pad past Eve to a station round Duna for two launches: no step at any of the four edges, and the dock with the real station under 100 m each time, 7,639,939 and 12,155,521 s after the launch. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, eve, duna, scene-flight, sandbox |
