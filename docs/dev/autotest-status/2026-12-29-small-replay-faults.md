# H80: three small faults of replays near the player

Branch `claude/project-thread-2bqhkc`, todos CABIN-LIGHTS-OF-THE-OTHER-SHIP, GHOST-OF-A-DEPLOYED-PART-COMES-LATE
and FLOWN-SHIP-LOWERED-IN-WARP-REPLAYS-THE-OLD-ORBIT. One lane for all three: each needs only a crewed ship in
orbit, and only the last one changes it. The batch runs isolated, so the flight is loaded again after that cell.

Not covered: the camera view kept after a ship switch that fails in a Mission Rewatch (todo REWATCH-SWITCH, a
source gate and unit tests). No lane can make that switch fail.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| H80-small-replay-faults | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed`) | **NOT GREEN YET: first flight `2026-12-29_1552` on afde0338 passed cells 1 and 2 (undock in orbit drawn 0.22 s after its start, at most 1.4 m off); cell 3 never got into time warp, a fault of the test (below).** Cabin lights switched on a ship the background recorder follows are in its recording; a replay whose recording starts 5 s before its first orbit is drawn on that orbit from its start, within 25 m of the ship it was taken from; a recorded ship lowered by 3 km during 10x warp closes its old orbit and is recorded on the new one, and an untouched orbit in the same warp is not cut | D14 kerbin, sandbox, scene-flight |

First flight, cell 3: stock grants rails warp only while `Vessel.geeForce` is at or below 0.1 g
(`TimeWarp.getMaxOnRailsRateIdx`, `TimeWarp.GThreshold`), and that reading is the mean of the last 20 physics
frames, 0.4 s. The cell asked once, 0.38 s after the ship came off rails from the load. It now asks every 0.5 s until
the ship is on rails at 10x, and its failure text carries the reading, the rate, the mode and the altitude.
