# PP-62 to PP-65: part parity of HabTech2, Planetside Exploration Technologies, Shuttle Orbiter Construction Kit and Universal Storage 2

Also 2026-12-24 (**PP-62 and PP-63 green; PP-64 flown once, not green; PP-65 not read yet**, branch `agent/project-thread-gda8y2`, todo STATION-PACKS). New install profile `modded-stations` (modded-restock plus the four pinned packs; kRPC port 50380). Stowed, deployed states, motion (PP-15's shape) and visual effects (PP-8's shape), source-filtered, report-only. PP-63 closes with the new category `StationParts` (6 cells, pin interim). The four rows are in `../autotest-status.md`.

2026-12-25: PP-63 flew at `0fffcdfe` (run `2026-12-25_0204`, 705 s): `PARSEK-FAIL(results)`, `StationParts` 5 of 6, sweep 135 cases with 115 pass, 7 warn, 4 fail and 9 not opened. One defect of the replay and two of the sweep, all fixed on the branch (todo STATION-PACKS); it flies again at the fixed commit.

2026-12-25: PP-62 flew green at `0fffcdfe` (run `2026-12-25_0230`, 529 s): 768 cases, 756 pass, 11 warn, 1 fail, every picture looked at, nothing to fix (todo STATION-PACKS).

2026-12-25: PP-63 flew green at `21307e79` (run `2026-12-25_0304`, 725 s): `StationParts` 6 of 6; 135 cases, 127 pass, 6 warn, 2 not opened (the two probe cores, whose door shows only with a neighbour below; the sweep now gives them one), every picture looked at (todo STATION-PACKS).

2026-12-25: PP-64 flew at `0fffcdfe` (run `2026-12-25_0216`): `INVALID(parity-state-press)`, 102 cases with 68 pass, 7 warn, 15 fail and 12 not timed. The fails are PP-63's lost clip shape; four faults of the sweep (the side of a surface on the centre line, a servo's number, a servo's charge and run, a clip that moves nothing) are fixed on the branch (todo STATION-PACKS); it flies again.
