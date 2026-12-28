# KER-2 and KER-3: Kerbal Engineer shows the ship on screen in a far watch and a Mission Rewatch

Branch `claude/project-thread-v4xnn9`, todo KER-NUMBERS-OF-THE-CAMERA. Both on `modded-parts`, which pins the mod.
KER-2 reads every line the mod draws, in one in-game cell on FW-20's host. KER-3 rewatches CAM-2's launch: no batch
can read the mod inside a visit, so it gates the log line of the values lent, on the pad (landed) and in the climb,
and keeps two pictures. Not covered: a career whose panels come from an Engineer, and the Tracking Station
reference (unit tests and reading). All three KER lanes flew green on one build, `06469b61`: KER-1 again
(`2026-12-28_1712`), because the new patches share the mod's `Update` with its button.

KER-2's first flight (`2026-12-28_1649`, `9fc82c47`) was red without testing the watch: the cell skipped, and the
four unmet log lines follow from that. The mod was recognised and every patch applied. The cell asked for a far
ghost once, on the frames after the warp. The ghost had just been built again there, and a new ghost reads distance
0 until the playback has measured it, 30 ms later (426 km). The cell now waits up to 8 s for one
(`FarWatchInGameFixture.WaitForFarGhost`). FW-20 asks later in its batch, so it does not meet this.

KER-3's pad picture shows a fault of its own, not the mod's: stock's altimeter reads 84 m where the mod reads the
ship's 74.6 m (the host's save: 74.58 m). It reads the camera (todo WATCH-ALTIMETER-READS-THE-CAMERA).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| KER-2-kerbal-engineer-in-far-watch | operator by the calibration discipline (modded-parts, `refly-a-recorded`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1705` PASS** (first flight `2026-12-28_1649` red, the cell skipped, see above). In a far watch of the looped Kerbal X from the Jumping Flea on the pad: the watched ship's name, altitude, speeds, situation, heading and apoapsis, "--" for G-force, charge and what else needs the real ship, the Flea's own numbers before and after | none |
| KER-3-kerbal-engineer-in-rewatch | operator by the calibration discipline (modded-parts, `b1-pad-craft`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1709` PASS** on its first flight. A Mission Rewatch of a recorded launch: landed on the pad in the countdown, then climbing, in the log and in two pictures; the mod's section is given back at the end | D14 kerbin, sandbox, scene-flight |
