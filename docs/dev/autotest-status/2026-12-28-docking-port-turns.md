# PP-119 and PP-120: ships turned at a docking port, by KSP and by Dock Rotate

Branch `claude/project-thread-wz0sse`, todos DOCKING-PORT-TURNS and DOCK-ROTATE-TURNS. Both on PP-47's
host: the cells spawn two docked ships beside Kerbal X, turn them the way the game or the mod does, and
hold the ghost of the recorded turn beside them. `modded-parts` now pins Dock Rotate (1.12.1.57), which puts its
module on every docking port there; that install is provisioned again before PP-120. Not covered: a mouse
on the port's slider, and a loop or supply route that visits a turned port (todo TURNED-PORT-VISITS).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-119-docking-port-turns | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed`) | AUTHORED 2026-12-28, NEVER FLOWN (todo DOCKING-PORT-TURNS). Ships turned at the port of the one and, saved and loaded, at the port of the other: their ghosts stand as they do at the start, half way, at the end and at a loop's next pass; an undock in the middle of a turn ends it at that angle; the flown ship's recorder and the background recorder both write a turn | D14 kerbin, sandbox, scene-flight |
| PP-120-dock-rotate-turns | operator by the calibration discipline (modded-parts, `eva2-lko-crewed`) | AUTHORED 2026-12-28, NEVER FLOWN (todo DOCK-ROTATE-TURNS). The same with Dock Rotate from either port, with a motor that turns the part on it and with a motor that is turned itself; two ships the mod welds stay one recording, their ports gone without an explosion | D14 kerbin, sandbox, scene-flight |
