# FFL-91 to FFL-93: flights past other planets, and there and back, that dock with a station

Todo FLYBY-SEAM-CENSUS-MISSES-JUMPS, `docs/dev/plans/plan-slingshot-missions.md`, "Docks". Two made-up flights, flown with
no game first: every edge, every dock and every log pattern (`ReplayLaneSpecTests`, `RouteTimelineLaneTests`). Time is skipped
from the ship on the pad, for a jump beside the station would move it on its orbit. **Not flown yet.**

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-91-kerbin-past-eve-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-past-eve-duna-station`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN.** Loops a made-up flight from the pad past Eve to a station round Duna for two launches: no step at any of the four edges, and the dock with the real station under 100 m each time, 7,639,939 and 12,155,521 s after the launch. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, eve, duna, scene-flight, sandbox |
| FFL-92-kerbin-past-eve-duna-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-past-eve-duna-station`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN.** The flight of FFL-91 as a supply route: two deliveries of 10 LiquidFuel, one each, at docks with the real station under 100 m, @224,129,914 and @301,568,273. | D10 delivery, resource-cargo, dispatch-cadence; D11 reaim-lambert, station-phase-lock; D14 kerbin, eve, duna, scene-flight, scene-ksc, warp-rails, sandbox |
| FFL-93-kerbin-duna-station-and-back-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-duna-station-and-back`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN.** Loops a made-up flight from the pad to a station round Duna and home for two launches: no step at any of the four edges, the dock with the real station under 100 m, and the ship docked for as many whole laps as the way home needs. | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, duna, scene-flight, sandbox |
