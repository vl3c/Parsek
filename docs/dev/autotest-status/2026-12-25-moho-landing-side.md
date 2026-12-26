# FFL-104: a loop straight down to a Moho base comes in on the right side

Also 2026-12-25 (**FFL-104 AUTHORED, NEVER FLOWN: A LOOP STRAIGHT DOWN TO A MOHO BASE CROSSES MOHO'S EDGE WITHOUT A STEP**, todo LOOP-MOHO-LANDING-FROM-THE-WRONG-SIDE). The flight is made up (`ForgedFlights` on `pad-runway-pair`); no recording has the shape. Flown dry by `ReplayLaneSpecTests`: launches 0 and 1 cross Moho's edge within 6 km where the build before the fix steps 1.44 and 1.66 of its space (the lane is red there); launches 2 and 3 have no path from the right side and jump by design, so the lane stops before them.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-104-kerbin-moho-direct-base-loop | operator (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-moho-direct-base`; AUTHORED 2026-12-25, never flown, calibration discipline) | Seam only, from the pad. On both launches `landing place: ... way=turned-way-in` with a corner of 60 to 79 degrees, `seam-crossing ... verdict=clean` at Kerbin and at Moho, and a far watch from 240 s before the landing onto the docked pair at the base (`via=branch`) with `maxGhostDevM` under 10 km. Expected wall 330 s. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, moho, scene-flight, sandbox |
