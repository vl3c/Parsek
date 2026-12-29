# FFL-157 and FFL-158: looped flights with a wait of 200 days in them

Two made-up flights for todo LOOP-WAIT-BETWEEN-TWO-FLIGHTS-PLAYED: one stands at a Mun base for 200 days and then goes up to a station round
Kerbin, one circles in a low orbit for 200 days before it goes to its station. Each lane loops its flight for two launches and reads the dock
from beside the real station; FFL-157 also reads both edges of the Mun with the crossing census, FFL-158 the laps it goes into and leaves on the
map. Before the change each ship was under way for the whole 200 days, so one launch came in that time. Both flown dry by
`ReplayLaneSpecTests`; the first flight in the game is owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-157-long-stay-mun-base-kerbin-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-mun-long-base-kerbin-station`) | **AUTHORED 2026-12-29, not flown.** Stands at the Mun base for 10 seconds, docks with the real station round Kerbin, no step at the edges of the Mun, two launches | D9 fast-forward; D11 station-phase-lock |
| FFL-158-long-low-orbit-kerbin-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-long-low-orbit-station`) | **AUTHORED 2026-12-29, not flown.** Circles in its low orbit only until the station is in place, docks with the real one, two launches | D9 fast-forward; D11 station-phase-lock |
