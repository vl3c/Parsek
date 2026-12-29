# PP-116: Orbital Material Science's labs beside their replays

Todo NEOS-PLATFORM-NOT-ON-REPLAYS. The mod (0.10.0, pinned without its KEES and Kemini folders) joins the
`modded-parts` install. PP-116 has PP-105's shape: every part as built beside its ghost, then the in-game
category `MepLab`. Its moving cell spawns a real MEP-825 lab, folds the platform out, sends the robot arm out
and back, jams it on both ways, repairs it and folds in again, through the mod's own calls; the recorders' poll
reads it, and the ghosts started in each of the lab's five states must stand like it at every stop, on the way
and on the next pass of a loop.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-116-part-parity-neos-stowed | operator by the calibration discipline (modded-parts) | **LIVE-PROVEN 2026-12-29** (`2026-12-29_1616` PASS on the first attempt, 216 s, build 3b836c99a, batch 2 of 2). Every part of Orbital Material Science beside its ghost: 26 of 26 cases pass (report-only, no baseline); then the `MepLab` cells | D14 kerbin, sandbox, scene-flight |
