# FFL-190 and FFL-191: ships that wait docked round Jool while a station is pushed

Authored 2026-12-31 (todo SEVERAL-MOON-STATIONS-DOCKED-WAIT, "A push of a station changed the waits of ships under way"), both green on their first flight at a3e82303. Both take a
made-up flight an older lane flies (FFL-45, FFL-180). Their steps and lines are flown with no game in `RouteTimelineLaneTests` and
`ReplayLaneSpecTests`; the same dry flights on main without the fix red both lanes at the ships that then come at another time.
Steep orbits and pushes at other times are held by `StationsAtFarMoonsTests.Pushed.cs` alone. `flight_efficiency.py` is owed for both.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-190-docked-supply-ship-when-a-station-is-pushed | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-laythe-tylo-stations`) | **Flown green `2026-12-31_0903` (337 s, first flight).** A supply route's third ship waits docked at Laythe; both stations are raised by 2 m, then a save and a load. It docks at Tylo at the time it left Laythe for and brings its 10 LiquidFuel once | D10 delivery, resource-cargo, dispatch-cadence, ksc-origin; D11 reaim-lambert, station-phase-lock; D14 kerbin, jool, laythe, tylo, sandbox, scene-flight, warp-rails |
| FFL-191-loop-ships-under-way-when-stations-are-pushed | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-laythe-vall-tylo-stations`) | **Flown green `2026-12-31_0909` (294 s, first flight).** A looped flight with one ship docked at Laythe and more on their way: the station round Vall is raised by 3 m, then a save and a load. The first ship crosses Laythe to Jool and Jool to Vall, the second and the third Jool to Laythe, each clean and at the time it had before the push (two and three ways in are equally good to the last digits of gravity, so the lane stops at each) | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, jool, laythe, vall, tylo, sandbox, scene-flight |
