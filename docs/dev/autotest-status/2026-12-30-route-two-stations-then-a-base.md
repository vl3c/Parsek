# FFL-173: a supply route from one station over a second to a base on the ground

A made-up flight for todo ROUTE-ENDS-AT-A-BASE-AFTER-TWO-STATIONS: docked at a station 200 km over Kerbin, on to one at 350 km, and down to a base, with
10 LiquidFuel for each. The lane makes a supply route of it and stays for two runs, with the player on the second station: the ship docks there, leaves,
circles for 2,077 and 20 s until the base is under it and lands beside it, with the camera on it, and docks 30 s later. Every place it was drawn at is
compared with the calculated flight afterwards. Before the change such a route left once in 1.1 million s and jumped 1,590 km.

First flight `2026-12-30_1902` on ac1af87822: INVALID (driver-verdict-mismatch) after the first run, by the lane's own mistakes. That run was right: the dock at the
real second station, a wait of 2,077 s, the way down 0 m beside its place, both deliveries. But the lane stopped a watch that had already ended with the run, and the
made-up base stood where Kerbin's ground is 1,335 m high, so the ship was lifted off its place there. The base now stands where FFL-172 lands, over the sea.

Second flight `2026-12-30_1925` on e201a91cb9: PARSEK-FAIL for one reason, 14 recordings where the save has 13. The route was right on both runs, and the ship at most
0.028 m from its calculated place. The 14th was Station L, where the player sits: the watch had handed back to it, and Parsek took the route's 10 units of fuel for the player's
first change to it (todo ROUTE-CARGO-STARTS-A-RECORDING, corrected in the same pull request). The lane now asks for the line that says so, and still for 13 recordings.

Third flight `2026-12-30_2040` on 958ba03435: PASS on the first attempt, 586 s. Station L takes its 10 units on both runs and no recording starts from it. The way down
with the landing is at most 0.025 m from the calculated flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-173-two-stations-then-a-base-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-stations-base`) | LIVE-PROVEN `2026-12-30_2040`. Docks with the real second station, circles until the base is there, lands and docks at it, delivers once at each stop; two runs | D10 delivery, resource-cargo, dispatch-cadence |
