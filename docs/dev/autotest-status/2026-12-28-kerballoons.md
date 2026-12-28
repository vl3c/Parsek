# BLN-1 and PP-105: a KerBalloons balloon on a replay

Two lanes on `modded-parts`, which now also installs KerBalloons Continued 0.6.0.1 (todo KERBALLOONS-SUPPORT, owner go
2026-12-28). `PartAction button=deploy|retract` also presses the balloon's inflate and let-out buttons. The in-game
category is `KerBalloonGhost` (three cells, FLIGHT). `fresh-sandbox` carries the craft `Balloon Probe` for BLN-1. PP-105
is green; BLN-1 flies once more, with more time to land.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| BLN-1-balloon-rises-and-lands | operator by the calibration discipline (modded-parts; about 11 min expected) | FIRST FLIGHT 2026-12-28 (`2026-12-28_1804`, 456 s, 8d8097e75d): PARSEK-FAIL(expectation) on the let-out share alone, the lane's own order. The batch ended by loading the flight again, the mod does not save how full a balloon is, so the balloon let out afterwards vanished at once. The batch now runs last, on a second launch; SECOND FLIGHT (`2026-12-28_1846`, 479 s, 43e7c852d8): PARSEK-FAIL(expectation) on the landing alone; let out from a share of 0.98, emptied over 2 s on the ship and on its replay, the batch 3 of 3, but the recording stopped 19 m above the pad. The balloon is now let out lower and the recording runs about 40 s past the expected touchdown; NOT FLOWN IN THIS FORM. A probe goes up under the mod's smallest balloon, the balloon is let out at about 135 m and the probe lands under parachutes. The two recorded states and the share it was let out from; the replay's balloon full, upright and gone again in a Mission Rewatch and at the Space Center after a rewind; a ghost held against the real balloon of a second launch (first flight: 0.012 m, 0.00 degrees, the same size) | D14 kerbin, sandbox, scene-flight, scene-ksc |
| PP-105-part-parity-kerballoons-stowed | operator by the calibration discipline (modded-parts; tag `flown`) | **LIVE-PROVEN 2026-12-28** (`2026-12-28_1812`, 8d8097e75d): 16 of 16 cases, no part warning. The mod's parts stowed, the balloon in every size and planet look, photographed beside their ghosts in LKO; report-only | D14 kerbin, sandbox, scene-flight |
