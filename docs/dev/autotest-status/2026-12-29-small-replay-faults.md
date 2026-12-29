# H80: three small faults of replays near the player

Branch `claude/project-thread-2bqhkc`, todos CABIN-LIGHTS-OF-THE-OTHER-SHIP, GHOST-OF-A-DEPLOYED-PART-COMES-LATE
and FLOWN-SHIP-LOWERED-IN-WARP-REPLAYS-THE-OLD-ORBIT. One lane for all three: each needs only a crewed ship in
orbit, and only the last one changes it. The batch runs isolated, so the flight is loaded again after that cell.

Not covered: the camera view kept after a ship switch that fails in a Mission Rewatch (todo REWATCH-SWITCH, a
source gate and unit tests). No lane can make that switch fail.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| H80-small-replay-faults | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed`) | **NOT FLOWN YET.** Cabin lights switched on a ship the background recorder follows are in its recording; a replay whose recording starts 5 s before its first orbit is drawn on that orbit from its start, within 25 m of the ship it was taken from; a recorded ship lowered by 3 km during 10x warp closes its old orbit and is recorded on the new one, and an untouched orbit in the same warp is not cut | D14 kerbin, sandbox, scene-flight |
