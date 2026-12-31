# FFL-188 and FFL-189: flights to two stations round the Mun

Two made-up flights for todo TWO-STATIONS-OF-ONE-MOON (`docs/dev/route-and-loop-rules.md` section 7, `each-stop`). The loop docks with one Mun station, lands
on the Mun and docks with a second one; before the change it passed up to 520 km beside them. The supply route flies from the pad to two Mun
stations, and both are pushed while the ship of its second run is on the way. Flown dry by `ReplayLaneSpecTests` and `RouteTimelineLaneTests`; the flights in the game are owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-188-mun-station-landing-mun-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-mun-station-ground-station`) | Not flown yet. Docks with both real Mun stations on two launches, no step at the edge of the Mun's space | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, scene-flight, sandbox |
| FFL-189-two-mun-stations-pushed-under-way-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-mun-stations`) | Not flown yet. Two runs deliver to both Mun stations, the second with both pushed by about 0.5 m/s while its ship is on the way; the camera follows the ship over the undock without a jump | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, mun, sandbox, scene-flight, warp-rails |
