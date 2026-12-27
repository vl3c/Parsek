# FFL-50 to FFL-52: supply routes between planets send a ship at every window

Branch `ships-routes`, plan `docs/dev/done/plans/plan-ships-at-every-window.md`, 2026-12-24. All three flown green 2026-12-25. FFL-50 and
FFL-51 run one made-up route from the pad to a station 3000 km over Jool (preset
`forged-kerbin-ground-jool-station`, new): its flight is longer than three transfer windows, so four ships fly it. No committed save has such a route: the one
between planets goes to Duna and is shorter than a window. `RouteTimelineLaneTests` flies the steps of every lane with
no game: the production tick, launch check, unit build and map census, with every ship drawn as the scenes draw it.

FFL-52 runs a second made-up route (preset `forged-kerbin-ground-station-jool-station`, new) with a stop 200 km over
Kerbin and one at Jool, 37.4 million s apart: up to four of its runs have docked at the first and not at the second.

No lane reads the drawn arrival at Jool: the aim steps at Jool's edge, waits there and leaves the ship undrawn
for 20 s at the dock, for one ship as for four (planner steps 5.1 and 5.2, `docs/dev/plans/plan-one-launch-planner.md`).

The switch from the older one-ship clock is not a lane: no committed save holds a route on it with a flight longer than
its window. `RouteShipsTests` and `RouteTimingHandOverTests` cover it with no game.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-50-jool-route-two-ships-under-way | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-jool-station`; LIVE-PROVEN 2026-12-25) | **LIVE-PROVEN 2026-12-25: `2026-12-25_0537`** (7653a99cf, first flight, 211 s). Red on one pattern of its own: both docks came 0.3 s before the dry flight's (75322117.22 and 85486488.88), because the live station drifts a little on its rails, and a dock was read to the second. It is read one second to each side now, and all 32 patterns fit the stored log. A supply route to Jool sends ships at two consecutive windows: each crosses Kerbin's edge clean, the Tracking Station draws both at once, a save and a load with both under way keep them, and each docks under its own cycle id and leaves 10 LiquidFuel, none twice. | D10 delivery, resource-cargo, dispatch-cadence, ksc-origin; D11 reaim-lambert; D14 kerbin, sandbox, scene-flight, scene-ts |
| FFL-51-jool-route-third-ship-stays-home | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-jool-station`; LIVE-PROVEN 2026-12-25) | **LIVE-PROVEN 2026-12-25: `2026-12-25_1241`** (main bf8734a180, first flight). The same route with room for two loads: the third launch is held as DestinationFull for the cargo on its way, that ship alone is not drawn (Tracking Station, and in flight before and after a load), the other two fill the tank, and the held run is counted once and brings nothing. | D10 delivery, resource-cargo, dispatch-cadence, destination-full-gate, hold-reasons; D11 reaim-lambert; D14 kerbin, sandbox, scene-flight, scene-ts |
| FFL-52-jool-route-two-stops-five-runs | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-station-jool-station`; LIVE-PROVEN 2026-12-25) | **LIVE-PROVEN 2026-12-25: `2026-12-25_1011`** (main 2ed5e9b6b9, first attempt with its new times, 203 s; docks at Jool at 77888742.85 and 87982485.70). Its first flight `2026-12-25_0534` (7653a99cf, 140 s) was green with the times before LOOP-STATIONS-OF-TWO-PLANETS: since then the flight lifts off when the first station passes over the pad, so the launches are 44716393.3, 54808164.5, 64899935.7, 74991706.9 and 85083478.1, and the docks at Jool 77888743.2 and 87982486.1. A route with a stop round Kerbin and one at Jool: three ships dock at the first before any reaches the second, a save and a load keep the list of runs, and the first two each bring 10 LiquidFuel to Jool once, under the cycle id they began with, while two more leave. | D10 delivery, resource-cargo, dispatch-cadence, ksc-origin; D11 reaim-lambert; D14 kerbin, sandbox, scene-flight, scene-ts |
