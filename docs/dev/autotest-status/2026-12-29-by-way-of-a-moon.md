# FFL-155 and FFL-156: looped flights that stop at Minmus and go on to Duna

Two made-up flights for todo LOOP-START-STILL-WAITS-AT-THE-EDGE: one docks at a station round Minmus on the way to Duna, one lands on
Minmus and goes on to a station round Duna. Each lane loops its flight for two launches, reads every edge with the crossing census
(Minmus in and out, Kerbin, Duna) and the dock from beside the real station. Before the fix the ship stepped at Minmus' edge, by up to
4.3 and 41 times the size of its space. Both flown dry by `ReplayLaneSpecTests`; both flown green on PR #4083's commit a2b90186 (runs `2026-12-29_1833` and `2026-12-29_1840`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-155-kerbin-minmus-station-duna-orbit-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-minmus-station-duna-orbit`) | **GREEN 2026-12-29 (PASS, first attempt).** Docks with the real station round Minmus, stays docked until the window to Duna, no step at any edge, two launches | D9 fast-forward; D11 reaim-lambert, station-phase-lock |
| FFL-156-kerbin-minmus-ground-duna-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-minmus-ground-duna-station`) | **GREEN 2026-12-29 (PASS, first attempt).** Stands on Minmus until the window, docks with the real station round Duna, no step at any edge, two launches | D9 fast-forward; D11 reaim-lambert, station-phase-lock |
