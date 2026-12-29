# FFL-150: a looped landing on Duna from 30 laps round it, past Ike, within one lap

From a level parking orbit a looped ship or a supply route lands within one lap (owner, 2026-12-23). Eight laps used to stay when the
ship had flown close past Ike. The laps are now left out as the ground sees them, so Ike, the ship and the landing place still meet.
The flight is made up (`kerbin-past-ike-duna-laps-landing` of `ForgedFlights`); no recorded save has laps on a level orbit.
`ReplayLaneSpecTests` flies it dry, and three older lanes with it whose ships now land sooner or later: FFL-8, FFL-23 and PP-135.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-150-past-ike-laps-duna-landing-loop | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-29 `2026-12-29_0140`** (PASS attempt 1, 275 s, 0c944cda63; both landings 43 m, the cut at a gap of 0 m). Two launches: four edges of Ike's space with no jump, the moment the laps are left out followed at 1x, and the landing followed over its last change of recordings | D9 fast-forward, D11 reaim-lambert |
