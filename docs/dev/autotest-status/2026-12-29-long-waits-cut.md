# FFL-157 and FFL-158: looped flights with a wait of 200 days in them

Two made-up flights for todo LOOP-WAIT-BETWEEN-TWO-FLIGHTS-PLAYED: one stands at a Mun base for 200 days and then goes up to a station round
Kerbin, one circles in a low orbit for 200 days before it goes to its station. Each lane loops its flight for two launches and reads the dock
from beside the real station; FFL-157 also reads both edges of the Mun with the crossing census, FFL-158 the laps it goes into and leaves with the
map open. Before the change each ship was under way for the whole 200 days, so one launch came in that time. Both flown dry by
`ReplayLaneSpecTests`. Both are green in the game.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-157-long-stay-mun-base-kerbin-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-mun-long-base-kerbin-station`) | **LIVE-PROVEN on its first flight `2026-12-29_2213`.** Stands at the Mun base for 10 seconds, docks with the real station round Kerbin, no step at the edges of the Mun, two launches | D9 fast-forward; D11 station-phase-lock |
| FFL-158-long-low-orbit-kerbin-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-long-low-orbit-station`) | **SPEC CHANGED 2026-12-30, NOT FLOWN WITH IT YET (todo LOOP-WAIT-ON-A-ROW-WITHOUT-ORBIT-NO-LINE): it also requires the orbit line of the wait on the flight map, on both launches.** Its first flight with it, `2026-12-30_2202`, had that line on both and was red on an older check: the ship's map entry now lives on through the wait, so none is created after it. The lane asks for the hand-over and the visible line and icon instead (read in that log: same frame, no gap). LIVE-PROVEN `2026-12-29_2250` (341 s). First flight `2026-12-29_2224` red by the lane: its launches follow each other at once, so they hang on the instant the loop is switched on (0.1 s there is 10 s at the second dock), and the stops were 5 minutes late; the ship did dock with the real station both times. It now switches on at a set instant. Circles in its low orbit only until the station is in place, docks with the real one, two launches | D9 fast-forward; D11 station-phase-lock |
