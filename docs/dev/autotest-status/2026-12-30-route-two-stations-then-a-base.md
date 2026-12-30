# FFL-173: a supply route from one station over a second to a base on the ground

A made-up flight for todo ROUTE-ENDS-AT-A-BASE-AFTER-TWO-STATIONS: docked at a station 200 km over Kerbin, on to one at 350 km, and down to a base, with
10 LiquidFuel for each. The lane makes a supply route of it and stays for two runs, with the player on the second station: the ship docks there, leaves,
circles for 2,078 and 1,578 s until the base is under it and lands, and the camera goes with it to the dock at the base. Every place it was drawn at is
compared with the calculated flight afterwards. Before the change such a route left once in 1.1 million s and jumped 1,590 km. Not flown yet; flown dry by
`RouteTimelineLaneTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-173-two-stations-then-a-base-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-stations-base`) | Dry only. Docks with the real second station, circles until the base is there, lands and docks at it, delivers once at each stop; two runs | D10 delivery, resource-cargo, dispatch-cadence |
