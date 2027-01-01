# MINE-2 and MINE-19: what a landed ship costs its recording in high warp

Written 2026-12-31 (todos WARP-FLICKER-FLOODS-RECORDING and WARP-STANDING-SHIP-POINT-PER-STEP, PR #4228). MINE-2 (its row is in
`../autotest-status.md`) now pins the points and snapshots of its hour at 1000x. MINE-19 is new: the owner's own miner, where
SystemHeat's coolant loop makes the radiators swing at every step; its commit cuts a flooded recording (todo
WARP-FLICKER-SPLIT-FREEZE). Frame times are read by hand, that commit's above all. MINE-2 passed on this change (`2026-12-31_2312`: 22 points, 4 periodic
snapshots for the hour); MINE-19 has not flown yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-19-hot-radiators-high-warp-steam | operator (calibration discipline; steam-mirror, operator-local fixture `hot-miner-minmus`) | **NEVER FLOWN, authored 2026-12-31.** 40,000 s at 1000x while recording: the radiators' glow is held (`Part state swings back and forth`), the save after it adds under 1,000 points and 1,000 part events, at most 19 periodic snapshots; then the recording that was flooded before the fix commits, and a Mission Rewatch jumps into its middle and passes over thousands of glow events | none |
