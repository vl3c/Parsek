# PLH-3: a placed ground part in a looped mission stands from its placement

Todo GHOST-OF-A-DEPLOYED-PART-COMES-LATE, on PLH-1's save and preset. The same branch adds a ninth cell to H37, a strut
whose far end leaves keeps its base (todo STRUT-GONE-WHEN-ITS-FAR-END-LEAVES).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PLH-3-placed-part-hold-in-a-loop | operator by the calibration discipline (stock-minimal, `gloops-airshow` + preset `placed-part-hold`; flown green `2026-12-29_1043` PASS attempt 1) | In a pass of the loop the sensor's ghost is there between its placement (30 s after the launch) and its first sample (150 s): the engine's hold line for the loop, the mesh in the gap | - |

The comparison of drawn ghosts with a calculated flight (`harness/tools/compare_ghost_samples.py`) learned three things:

- A watched ship that landed stands on its place until its next recording begins.
- A watched ship whose recording ended in orbit flies on along that orbit until its next recording begins; every place of
  it is calculated (`coast` lines).
- The game's own height below which the world turns with a body (`turnsBelow`). Without it the speed at a low end was read
  2 m/s wrong, and the calculated orbit past the end of a recording was another one than the game drew.

Flown with it on 2026-12-29: PLH-1 `2026-12-29_1042` PASS (the same hold in a plain replay). H37 went PARSEK-FAIL on its
first flight with the ninth cell, because the cell asked a ghost that was never switched on; corrected, `2026-12-29_1057`
PASS, `total=9 passed=9 failed=0 skipped=0`.
