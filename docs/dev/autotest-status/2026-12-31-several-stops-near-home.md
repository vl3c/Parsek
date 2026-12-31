# FFL-176 and FFL-177: looped flights that stop twice near Kerbin and go on to Duna

Two made-up flights for todo LOOP-START-STILL-WAITS-AT-THE-EDGE: one docks at a station round Kerbin and one round Minmus on the way to
Duna, one at two stations round Kerbin and then at one round Duna. Each lane loops its flight for two launches, reads every edge with the
crossing census and every dock from beside the real station. Before the change the ship docked 1,600 km beside its stations and
stepped by 860 times the size of Duna's space at the edge. Both flown dry by `ReplayLaneSpecTests` and green in the game.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-176-kerbin-station-minmus-station-duna-orbit-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-station-minmus-station-duna-orbit`) | Green, `2026-12-31_0428` (at 60b61c37). Docks with the real stations round Kerbin and Minmus, stays docked at each until the way on opens, no step at any edge, two launches | D9 fast-forward; D11 reaim-lambert, station-phase-lock |
| FFL-177-two-kerbin-stations-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-stations-duna-station`) | Green, `2026-12-31_0428` (at 60b61c37). Docks with two real stations round Kerbin and one round Duna, stays docked at the first two until the way on opens, no step at any edge, two launches | D9 fast-forward; D11 reaim-lambert, station-phase-lock |
