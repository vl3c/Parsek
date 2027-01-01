# FW-45: a supply route watched from its launch to its dock, over the launch site on the way

From the owner's log of 2026-12-30 (todo ROUTE-WATCH-PASS-AND-DOCK-CAMERA): the view left the watched ship each time its orbit brought it over
the launch site and came back seconds later, and at the dock the camera stayed in the empty sky while the station flew on. The lane makes a supply
route of a made-up flight (pad, a 100 km orbit, a station on a stretched orbit), watches it with the player's ship on the runway, and lets it pass
the launch site three times and dock twice, at 10x and at 50x. `FarWatchRouteLaneTests` flies the same route with no game and holds the stops of the
spec to its passes and docks.

First flight `2026-12-30_1830`: red, both camera fixes shown (three passes with the far watch kept, both docks held for 3.0 s beside the
station). Two lines failed: a pattern that did not take 150.0 km, corrected, and a real older fault, the drone 310 and 187 km beside the ship as it
ended its wait in the low orbit, fixed in the same PR.

Second flight `2026-12-30_1855`: red, everything above shown fixed. One more recording than allowed: the stop at 115700 raised warp to 3x while the
hand-back put the player's rover back on the runway, the rover hopped and a recording began. An older fault that a warp key reaches too, fixed in
the same PR; the lane now asks that the raise waits and the rover stands (`verdict=Settled`).

Third flight `2026-12-30_1919`: **GREEN**, 435 s at 8d5227f2a, and `2026-12-30_1928` on the final build (fbee9c575). The raise was refused at the second hand-back and the rover stood after both (at most
0.03 m and 0.12 m/s; 0.63 m and 5.65 m/s before), and the camera never jumped.

LSD-2 has a line more: the coast of its ship's probe takes the attitude of the last recorded frame (`source=last-recorded`). Flown green: `2026-12-30_1903`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FW-45-far-watch-supply-route-to-its-dock | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-orbit-stretched-station`) | **CHANGED 2027-01-01 for the near camera that ends at 50 km, flown `2027-01-01_2249`**: every row held but three new patterns that named the wrong log tag (`[FarWatch]` for `[TestCommands]`); corrected, all three match that run's log, and the far watch ended only at the two docks (takeover at 50 km, hand-back at 30 km; design-far-watch.md 8.4). Green `2026-12-30_1919` after two reds, see above. The far watch keeps a ship that only passes the player's; at a dock with the live station the camera and the drone stay with the station for 3 real seconds at any warp | D9 fast-forward; D10 delivery |
