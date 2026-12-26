# PP-62 to PP-65: part parity of HabTech2, Planetside Exploration Technologies, Shuttle Orbiter Construction Kit and Universal Storage 2

Also 2026-12-24 (**all four green**, branch `agent/project-thread-gda8y2`, todo STATION-PACKS). New install profile `modded-stations` (modded-restock plus the four pinned packs; kRPC port 50380). Stowed, deployed states, motion (PP-15's shape) and visual effects (PP-8's shape), source-filtered, report-only. PP-63 closes with the new category `StationParts` (6 cells). The four rows are in `../autotest-status.md`.

2026-12-25: PP-63 flew at `0fffcdfe` (run `2026-12-25_0204`, 705 s): `PARSEK-FAIL(results)`, `StationParts` 5 of 6, sweep 135 cases with 115 pass, 7 warn, 4 fail and 9 not opened. One defect of the replay and two of the sweep, all fixed on the branch (todo STATION-PACKS); it flies again at the fixed commit.

2026-12-25: PP-62 flew green at `0fffcdfe` (run `2026-12-25_0230`, 529 s): 768 cases, 756 pass, 11 warn, 1 fail, every picture looked at, nothing to fix (todo STATION-PACKS).

2026-12-25: PP-63 flew green at `21307e79` (run `2026-12-25_0304`, 725 s): `StationParts` 6 of 6; 135 cases, 127 pass, 6 warn, 2 not opened (the two probe cores, whose door shows only with a neighbour below; the sweep now gives them one), every picture looked at (todo STATION-PACKS).

2026-12-25: PP-64 flew at `0fffcdfe` (run `2026-12-25_0216`): `INVALID(parity-state-press)`, 102 cases with 68 pass, 7 warn, 15 fail and 12 not timed. The fails are PP-63's lost clip shape; four faults of the sweep (the side of a surface on the centre line, a servo's number, a servo's charge and run, a clip that moves nothing) are fixed on the branch (todo STATION-PACKS); it flies again.

2026-12-25: PP-64 flew at `18483d87` (run `2026-12-25_0412`, 732 s): `INVALID(parity-instrument)`, 98 cases, 94 pass, 4 warn, no fail, every film looked at. In two of about 1700 frames the sweep's own check read a picture outside its interval, because a door swings back slowly past the pose it was photographed in; fixed (todo STATION-PACKS).

2026-12-25: PP-65 flew at `18483d87` (run `2026-12-25_0424`, 353 s): `INVALID(parity-state-press)`, 28 cases, 22 pass, no warn, no fail. The six others are the three engines of Universal Storage's advanced micro satellite, of which the mod runs only the one chosen in the editor; the sweep now chooses it (todo STATION-PACKS).

2026-12-25: PP-65 flew green at `0b2f39e5` (run `2026-12-25_0510`, 377 s): 28 cases, 24 pass, 4 fail (report-only): two of the micro satellite's three engines had no flame on the ghost, because it read only the first of the part's EFFECTS nodes. Fixed (todo STATION-PACKS). It flew green again at `03125802` with the fix (run `2026-12-25_0541`, 386 s): 28 of 28 pass.

2026-12-25: PP-64 flew green at `0b2f39e5` (run `2026-12-25_0516`, 717 s): 98 cases, 92 pass, 6 warn, no fail, every film looked at, nothing to fix (todo STATION-PACKS).
