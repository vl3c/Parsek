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
differences are explained in the compatibility notes. The second flights, the same day on 7243e811cd, pass.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-159-part-parity-buffalo-stowed | operator by the calibration discipline (modded-buffalo) | **LIVE-PROVEN 2026-12-29** (`2026-12-29_2213` PASS). 651 cases: 644 pass, 2 warn (the sagging Mountain Goat), 5 differ: four solar trusses that turn to the sun, and the roof lamps of the Bison cab. Report-only. Every part of the three packs in every skin beside its ghost | D14 kerbin, sandbox, scene-flight |
| PP-160-part-parity-buffalo-states | operator by the calibration discipline (modded-buffalo) | **LIVE-PROVEN 2026-12-29** (`2026-12-29_2221` PASS). 132 cases: 126 pass, 1 warn (the sagging Estonian landing leg), 4 differ (two dishes caught at another angle of their turn, the slow tracker of the large radiator, the flag of the radial airlock), 1 can not be set up (Bison jump jet). Report-only. The same parts deployed, open or lit, then the two `WildBlueChoices` cells | D14 kerbin, sandbox, scene-flight |
| PP-161-buffalo-parts-move | operator by the calibration discipline (modded-buffalo) | **LIVE-PROVEN 2026-12-29** (`2026-12-29_2230` PASS, 3 of 3, `wrong=0` in each). The three `WildBlueMotions` cells | D14 kerbin, sandbox, scene-flight |
