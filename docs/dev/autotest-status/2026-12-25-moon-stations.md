# FFL-45: a supply route to stations round two moons of Jool sends no ship that would miss one

Todo LOOP-MOON-TOUR-DRIFTS. A made-up flight, flown with no game first: every dock, launch, tank and log pattern
(`RouteTimelineLaneTests`). Time is skipped from the pad, for a jump beside a station would move it on its orbit. First flight
owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-45-laythe-station-tylo-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-laythe-tylo-stations`; tag `pending-flight`) | **NOT FLOWN, authored 2026-12-25.** A route from the pad to a station 70 km over Laythe and one 40 km over Tylo, tilted by 5 degrees: the first ship docks with both real stations under 100 m (@64,291,478 and @64,401,855) and leaves 10 LiquidFuel at each; the second launch would miss the Tylo station, so no ship leaves, none is drawn and nothing comes; the third ship brings its 10 to each. | D10 delivery, resource-cargo, dispatch-cadence, ksc-origin; D11 reaim-lambert, station-phase-lock; D14 kerbin, jool, laythe, tylo, scene-flight, scene-ksc, warp-rails, sandbox |
