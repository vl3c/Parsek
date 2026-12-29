# BLN-1 and PP-105: a KerBalloons balloon on a replay

Two lanes on `modded-parts`, which now also installs KerBalloons Continued 0.6.0.1 (todo KERBALLOONS-SUPPORT, owner go
2026-12-28). `PartAction button=deploy|retract` also presses the balloon's inflate and let-out buttons. The in-game
category is `KerBalloonGhost` (three cells, FLIGHT). `fresh-sandbox` carries the craft `Balloon Probe` for BLN-1. Both
lanes are green.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| BLN-1-balloon-rises-and-lands | operator by the calibration discipline (modded-parts; tag `flown`; about 7 min) | **LIVE-PROVEN 2026-12-28** (`2026-12-28_2259`, 432 s, 78e1db6ef0; the balloon let out from a share of 0.98, the probe Landed, the batch 3 of 3). Two flights before it were red by the lane's plan, not by Parsek: `2026-12-28_1804` ran the batch, which loads the flight again, before the balloon was let out, and the mod does not save how full a balloon is; `2026-12-28_1846` stopped the recording 19 m above the pad. A probe goes up under the mod's smallest balloon, the balloon is let out at about 135 m and the probe lands under parachutes. The two recorded states and the share it was let out from; the replay's balloon full, upright and gone again in a Mission Rewatch and at the Space Center after a rewind; a ghost held against the real balloon of a second launch (0.012 m apart, 0.00 degrees, the same size) | D14 kerbin, sandbox, scene-flight, scene-ksc |
| PP-105-part-parity-kerballoons-stowed | operator by the calibration discipline (modded-parts; tag `flown`) | **LIVE-PROVEN 2026-12-28** (`2026-12-28_1812`, 8d8097e75d): 16 of 16 cases, no part warning. The mod's parts stowed, the balloon in every size and planet look, photographed beside their ghosts in LKO; report-only | D14 kerbin, sandbox, scene-flight |
