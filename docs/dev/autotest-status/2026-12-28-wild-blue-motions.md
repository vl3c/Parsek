# PP-159 to PP-161: the parts of Buffalo 2, DSEV and Airships beside their replays

Todo WILD-BLUE-MOTIONS. New install `modded-buffalo` (stock-minimal plus Buffalo 2 1.12.1, DSEV 3.35.2 and
Airships 2.22.0, kRPC port base 50820). PP-159 and PP-160 are PP-152's and PP-153's shape over the three
packs. PP-160 ends with the in-game category `WildBlueChoices`: every choice of doors, flags and truss
filling, and the blades of a mirrored propeller, beside a real part with the same choice. PP-161 runs
`WildBlueMotions`: every tilting engine, crane joint, boom, cargo lift, turning ring and gas turbine is
spawned and driven, what the recorder writes is played on a ghost, and both are compared on the way and at
rest. Authored on 2026-12-28, never flown.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-159-part-parity-buffalo-stowed | operator by the calibration discipline (modded-buffalo) | Authored 2026-12-28, first flight owed. Every part of the three packs in every skin beside its ghost | D14 kerbin, sandbox, scene-flight |
| PP-160-part-parity-buffalo-states | operator by the calibration discipline (modded-buffalo) | Authored 2026-12-28, first flight owed. The same parts deployed, open or lit, then the two `WildBlueChoices` cells | D14 kerbin, sandbox, scene-flight |
| PP-161-buffalo-parts-move | operator by the calibration discipline (modded-buffalo) | Authored 2026-12-28, first flight owed. The three `WildBlueMotions` cells | D14 kerbin, sandbox, scene-flight |
