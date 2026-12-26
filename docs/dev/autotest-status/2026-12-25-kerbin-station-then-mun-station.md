# FFL-65 and FFL-66: from Kerbin's ground to a Kerbin station and then a Mun station, as a supply route and as a loop

Authored 2026-12-25 (todo MOON-TURN, plan `plan-route-catch-up-hop.md` section 11). One made-up flight on
`pad-runway-pair`, both stations in the save, that docks round Kerbin, circles in a low orbit and docks round the Mun.
FFL-65 is the route: it leaves at 225580.07 and 266635.1, docks at 227015.1, 265081.4 and 306483.9 and leaves 10 LiquidFuel
at each station it reaches. FFL-66 is the loop: two launches, both ends of the wait in the low orbit (184.1 and 1036.9 s) and
the edge of the Mun's space at 1x on the map, where the ship used to miss the Mun's station by 1,480 km. Steps and lines are
flown with no game in `RouteTimelineLaneTests` and `ReplayLaneSpecTests`. FFL-65 flew green on 2026-12-25 (run `2026-12-25_1015`).
FFL-66's first flight (`2026-12-25_1024`) docked four times at 0.00 m and was red at the Mun's edge: the map joined the two halves of a
coast that is flown longer and drew the ship behind by all of it (186 and 96 km). Fixed (`MoonBend.TryAddSegments`); it now passes the
end of that wait and the edge at 1x, and is green (`2026-12-25_1056`): no gap at the edge, four docks at 0.00 m.
Green again with the fix of the map icon where such a coast changes its clock (`2026-12-25_1433`, at 760e521ee5).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-65-forged-kerbin-station-then-mun-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-station-mun-station`) | GREEN 2026-12-25 (first flight, 502 s) (todo MOON-TURN). A made-up supply route from the ground with two stops: the dock at the live Kerbin station, then at the live Mun station, twice, 10 LiquidFuel to the station that is due | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, mun, sandbox, scene-flight, warp-rails |
| FFL-66-forged-kerbin-station-then-mun-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-station-mun-station`) | GREEN 2026-12-25 (second flight, 626 s; the first was red on the map at the edge) (todo MOON-TURN). The same flight as a loop: two launches with waits of 184.1 and 1036.9 s in the low orbit, on the map at 1x, no jump at the edge of the Mun's space, both docks | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, mun, sandbox, scene-flight |
