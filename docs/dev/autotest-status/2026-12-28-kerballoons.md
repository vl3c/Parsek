# BLN-1 and PP-105: a KerBalloons balloon on a replay

Two lanes on `modded-parts`, which now also installs KerBalloons Continued 0.6.0.1 (todo KERBALLOONS-SUPPORT, owner go
2026-12-28). `PartAction button=deploy|retract` also presses the balloon's inflate and let-out buttons. The in-game
category is `KerBalloonGhost` (three cells, FLIGHT). `fresh-sandbox` carries the craft `Balloon Probe` for BLN-1. Neither
lane has flown.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| BLN-1-balloon-rises-and-lands | operator by the calibration discipline (modded-parts; about 11 min expected) | AUTHORED 2026-12-28, NEVER FLOWN. A probe goes up under the mod's smallest balloon, the balloon is let out at about 150 m and the probe lands under parachutes. The two recorded states and the share it was let out from; in the climb the ghost held against the real balloon; the replay's balloon full, upright and gone again in a Mission Rewatch and at the Space Center after a rewind | D14 kerbin, sandbox, scene-flight, scene-ksc |
| PP-105-part-parity-kerballoons-stowed | operator by the calibration discipline (modded-parts) | AUTHORED 2026-12-28, NEVER FLOWN. The mod's parts stowed, the balloon in every size and planet look, photographed beside their ghosts in LKO; report-only | D14 kerbin, sandbox, scene-flight |
