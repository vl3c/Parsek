# FFL-45: a supply route to stations round two moons of Jool docks with both at every window

Todo LOOP-MOON-TOUR-DRIFTS. A made-up flight, flown with no game first: every dock, launch, tank and log pattern
(`RouteTimelineLaneTests`). Time is skipped from the pad, for a jump beside a station would move it on its orbit.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-45-laythe-station-tylo-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-laythe-tylo-stations`; tag `flown`) | **RE-TIMED 2026-12-31, flown green `2026-12-31_0337` (383 s)** (`2026-12-31-docked-waits.md`): the second launch leaves too and waits docked at Laythe for 114 days, so its steps, times and patterns are new. Before: **LIVE-PROVEN 2026-12-25 on its first flight: `2026-12-25_1542` PASS** (399 s, build 1cb38f1f65, PR 3783; 0.00 m from the recorded place at both docks; launches 1, 3 and 4 `not sent`). A route from the pad to a station 70 km over Laythe and one 40 km over Tylo, tilted by 5 degrees: the first ship docks with both real stations under 100 m (@64,291,478 and @64,401,855) and leaves 10 LiquidFuel at each; the second launch would miss the Tylo station, so no ship leaves, none is drawn and nothing comes; the third ship brings its 10 to each (jumped over: booked, not drawn). | D10 delivery, resource-cargo, dispatch-cadence, ksc-origin; D11 reaim-lambert, station-phase-lock; D14 kerbin, jool, laythe, tylo, scene-flight, scene-ksc, warp-rails, sandbox |
