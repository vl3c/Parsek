# PP-152 to PP-155: the parts of MOLE, Pathfinder and Mk-33 beside their replays, and a modded drill put back

Todos WILD-BLUE-LOOKS-ON-REPLAYS and RENAMED-DRILL-STOPS-AFTER-A-REPLAY. Mk-33 1.3.2 joins the installs
`modded-wildblue` (with MOLE 1.31.2 and Pathfinder 1.45.1) and `modded-lights` (where no Wild Blue plugin is).
PP-152 and PP-153 are PP-124's and PP-125's shape over the three packs. PP-153 ends with the in-game category
`WildBlueParts`: every part with variants, logo panels, a workshop, a mirrored panel, a lamp, a brake light or
a smoke pipe is spawned, a ghost of it compared, its button pressed and the ghost compared again. PP-154 does
the same for Mk-33 alone. PP-155 is MINE-7 on `modded-wildblue`, whose drills carry the mod's renamed
harvester. Authored on 2026-12-28, never flown.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-152-part-parity-wild-blue-stowed | operator by the calibration discipline (modded-wildblue) | Authored 2026-12-28, first flight owed. Every part of MOLE, Pathfinder and Mk-33 in every skin beside its ghost | D14 kerbin, sandbox, scene-flight |
| PP-153-part-parity-wild-blue-states | operator by the calibration discipline (modded-wildblue) | Authored 2026-12-28, first flight owed. The same parts deployed, open or lit, then the four `WildBlueParts` cells (`total=4 passed=4`) | D14 kerbin, sandbox, scene-flight |
| PP-154-part-parity-mk33-alone | operator by the calibration discipline (modded-lights) | Authored 2026-12-28, first flight owed. Mk-33 without the Wild Blue plugins, stowed and in its states, then its landing and brake lights (`total=4 passed=2 skipped=2`) | D14 kerbin, sandbox, scene-flight |
| PP-155-modded-drill-put-back-mines-on | operator by the calibration discipline (modded-wildblue) | Authored 2026-12-28, first flight owed. A mining rover with Wild Blue's renamed drills, put back after its recording, digs on | D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-flight, warp-rails |
