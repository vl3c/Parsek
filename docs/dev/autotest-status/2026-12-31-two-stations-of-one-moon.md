# FFL-188, FFL-189 and FFL-192: flights to two stations round the Mun

Three made-up flights for todo TWO-STATIONS-OF-ONE-MOON (`docs/dev/route-and-loop-rules.md` section 7, `each-stop`). The loop docks with one Mun station, lands
on the Mun and docks with a second one; before the change it passed up to 520 km beside them. The supply route flies from the pad to two Mun
stations, and both are pushed while the ship of its second run is on the way. The third one, a loop, comes home
from them into a low orbit round Kerbin and goes on to a station there: it waits in that orbit until the station is in place, where before it left every 4 to 84
days. Flown dry by `ReplayLaneSpecTests` and `RouteTimelineLaneTests`; all three flew green on 2026-12-31. The first flight of FFL-189 met every dock,
brought all fuel and left without a jump, but was red on one pattern: the line of the new way off the pushed station was held back by the limit of one a minute.
That line is written at once now when its outcome is another.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-188-mun-station-landing-mun-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-mun-station-ground-station`) | GREEN 2026-12-31 (2026-12-31_0953, 370 s). Docks with both real Mun stations on two launches, no step at the edge of the Mun's space | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, scene-flight, sandbox |
| FFL-189-two-mun-stations-pushed-under-way-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-mun-stations`) | GREEN 2026-12-31 (2026-12-31_1055, 537 s; 2026-12-31_0953 red on one log pattern, see above). Two runs deliver to both Mun stations, the second with both pushed by about 0.5 m/s while its ship is on the way; the camera follows the ship over the undock without a jump | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, mun, sandbox, scene-flight, warp-rails |
| FFL-192-two-mun-stations-low-orbit-kerbin-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-mun-stations-low-orbit-kerbin-station`) | GREEN 2026-12-31 (2026-12-31_1323, 426 s). Two launches, home from the Mun into a low orbit: the ship goes round it until Station K is in place, in flight and on the map without a jump at either end, and docks with the real one | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 kerbin, mun, scene-flight, sandbox |
