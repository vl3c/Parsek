# FFL-175: a supply route from the ground over two stations and back to the first; FFL-44 and FFL-171 at new times

For todo ROUTE-BACK-AT-ITS-FIRST-STATION-LEAVES-RARELY: a flight from the ground over two or more stations is turned with the station it leaves at each dock,
where that lets it leave more often. FFL-175 is a made-up flight from the launch pad to a station 200 km over Kerbin, on to one at 350 km and back to the first,
with 10 LiquidFuel given at each of the three docks. The lane makes a supply route of it and stays for two runs, with the player on the first station: both of its
docks there are seen from beside it, and the one at the second station with the camera on the ship, whose drawn places are compared with the calculated flight
afterwards. Before the change 60 such routes left every 9.1 days in the middle, now every 2.0. The loops of FFL-44 and FFL-171 take the same timing and leave at
other times than on their green flights; their steps and patterns are moved, and both flew green again on 2026-12-31.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-175-ground-two-stations-back-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-two-stations-back`) | GREEN on its first flight (`2026-12-31_0053`, 944 s). Launch plan `ground-on-the-way` of a flight from the ground, the docks with the real first station before and after the second one, one delivery at each dock; two runs | D10 delivery, resource-cargo, dispatch-cadence |
