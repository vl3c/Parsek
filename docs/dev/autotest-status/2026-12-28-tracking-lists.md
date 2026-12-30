# PP-132 and PP-133: two mods with a ship list of their own, Haystack and Tracking Station Evolved

Branch `claude/project-thread-5sujj9`, todo HAYSTACK-LIST-SKIPS-THE-RULES. Both on `modded-parts` over
`eva2-lko-crewed`; that install pins both mods now, and was provisioned again for the flights.
The in-game cells press the mods' buttons by running what the buttons run. Not covered: a mouse click on a
mod's window, a ship a later flight needs (unit-tested, the gate is GC-2's) and a Mission Rewatch, where no
test batch runs (unit-tested).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-132-haystack-go-and-terminate | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | **LIVE-PROVEN**: run 2026-12-28_2315 PASS at 32237356. The first flight, 2026-12-28_2233, was red by the lane: all four cells passed, but the pattern wanted 3 in the second tally, which counts the first batch's cell too (4). Haystack's Go flies a ship from the Space Center with a segment, and in flight takes the switch rules; both are refused in a Re-Fly. Its Terminate ends a ship recorded in the background as the Tracking Station does, and the flight records on. Its list and counts leave out a replay the Tracking Station hides | D14 kerbin, sandbox, scene-ksc, scene-flight |
| PP-133-tracking-station-evolved-list | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | **LIVE-PROVEN**, last green 2026-12-30_2125 with the row click that opens no popup (`2026-12-30-ts-list-click.md`): run 2026-12-28_2318 PASS at 32237356, with one list rebuild and one blank frame in the 1239 frames of a loop run (the cell allows 3 rebuilds). The first flight, 2026-12-28_2248, was red by the cell: it clicked a row in the two frames the mod takes to rebuild its list, and now waits for a settled list. In the mod's list a looped replay has a row only while it replays and a click opens its popup; a real ship is selected with Fly live; Terminate and Fly work with the mod's list on screen, the latter with a standalone segment | D1 switch-segment; D14 kerbin, sandbox, scene-ts, scene-flight |
