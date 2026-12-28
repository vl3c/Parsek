# PP-132 and PP-133: two mods with a ship list of their own, Haystack and Tracking Station Evolved

Branch `claude/project-thread-5sujj9`, todo HAYSTACK-LIST-SKIPS-THE-RULES. Both on `modded-parts` over
`eva2-lko-crewed`; that install pins both mods now, so it has to be provisioned again before the flights.
The in-game cells press the mods' buttons by running what the buttons run. Not covered: a mouse click on a
mod's window, a ship a later flight needs (unit-tested, the gate is GC-2's) and a Mission Rewatch, where no
test batch runs (unit-tested).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-132-haystack-go-and-terminate | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | AUTHORED 2026-12-28, **FLOWN ONCE, RED BY THE LANE**: run 2026-12-28_2233, all four cells passed; the pattern wanted 3 in the second tally, which counts the first batch's cell too (4). Pattern corrected, reflight owed. Haystack's Go flies a ship from the Space Center with a segment, and in flight takes the switch rules; both are refused in a Re-Fly. Its Terminate ends a ship recorded in the background as the Tracking Station does, and the flight records on. Its list and counts leave out a replay the Tracking Station hides | D14 kerbin, sandbox, scene-ksc, scene-flight |
| PP-133-tracking-station-evolved-list | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | AUTHORED 2026-12-28, **FLOWN ONCE, RED BY THE CELL**: run 2026-12-28_2248, it clicked a row in the two frames the mod takes to rebuild its list. It now clicks only a settled list, and counts the rebuilds of one loop run (at most 3). Reflight owed. In the mod's list a looped replay has a row only while it replays and a click opens its popup; a real ship is selected with Fly live; Terminate and Fly work with the mod's list on screen, the latter with a standalone segment | D1 switch-segment; D14 kerbin, sandbox, scene-ts, scene-flight |
