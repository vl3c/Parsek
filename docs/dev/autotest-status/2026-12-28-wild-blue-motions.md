# PP-159 to PP-161: the parts of Buffalo 2, DSEV and Airships beside their replays

Todo WILD-BLUE-MOTIONS. New install `modded-buffalo` (stock-minimal plus Buffalo 2 1.12.1, DSEV 3.35.2 and
Airships 2.22.0, kRPC port base 50820). PP-159 and PP-160 are PP-152's and PP-153's shape over the three
packs. PP-160 ends with the in-game category `WildBlueChoices`: every choice of doors, flags and truss
filling, and the blades of a mirrored propeller, beside a real part with the same choice. PP-161 runs
`WildBlueMotions`: every tilting engine, crane joint, boom, cargo lift, turning ring and gas turbine is
spawned and driven, what the recorder writes is played on a ghost, and both are compared on the way and at
rest.

First flights 2026-12-29, all on commit 4de6419de. PP-159: 651 cases, 37 differ. PP-160 and PP-161 red on their
in-game cells. Six faults of the replay and two of the cells, all fixed since (the todo names each); the rest of the
differences are explained in the compatibility notes. The second flights are owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-159-part-parity-buffalo-stowed | operator by the calibration discipline (modded-buffalo) | First flight 2026-12-29 PASS, report-only: 37 of 651 differ. Second owed. Every part of the three packs in every skin beside its ghost | D14 kerbin, sandbox, scene-flight |
| PP-160-part-parity-buffalo-states | operator by the calibration discipline (modded-buffalo) | First flight 2026-12-29 PARSEK-FAIL(results): the doors cell, 18 differ. Second owed. The same parts deployed, open or lit, then the two `WildBlueChoices` cells | D14 kerbin, sandbox, scene-flight |
| PP-161-buffalo-parts-move | operator by the calibration discipline (modded-buffalo) | First flight 2026-12-29 PARSEK-FAIL(results): the lift and the turbine, both faults of the cells. Second owed. The three `WildBlueMotions` cells | D14 kerbin, sandbox, scene-flight |
