# LCO-2: a looped flight that brakes low over Dres in one burn, circles and lands

Its stops are at the launch dates of the windows' own paths (rule G7).

Written 2026-12-24 for the flight that todo REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK still owed; green 2026-12-25 (`2026-12-25_1915`, 638 s). The new
preset `low-capture-landing` is a computed flight, because no recorded one brakes that low in under 120 s: LCO-1's flight
up to its 6.5 turns, then a deorbit burn, a descent and a stay, committed through the product's own commit into four rows
(the capture burn and the parking orbit in one).

With the clock back on the capture burn (the code before the fix, tried headless) both required lines are gone, one
forbidden one appears, and the ship jumps 2,833 km at the deorbit burn and 297 km at the top of the descent.

Not proven by the lane: the last 7 km and the touchdown. No committed flight tells the height of the ground on Dres, so the
watch ends above its highest hills, straight over the landing place.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LCO-2-dres-low-capture-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `low-capture-landing`; tag `flown`) | **LIVE-PROVEN 2026-12-25: `2026-12-25_1915` PASS**, 638 s wall, on main's fixes; green before it on `2026-12-25_1424`. Its first flight (`2026-12-25_1230`) found MAP-KEEPS-THE-OLD-ORBIT-AFTER-A-JUMP (fixed, PR 3768); `2026-12-25_1351` was red on the map check alone (fixed), and `2026-12-25_1431` flew a build without PR 3768 and showed the same old orbit. The loop of a flight that brakes 10 km over Dres in 40 s, goes round 6.5 times and lands: whole turns of the parking orbit are cut for the landing, not for the capture burn. Beside the ship through the capture burn, the deorbit burn and the top of the descent, and the top of the descent again on the second launch, with no jump; no jump at Kerbin's edge nor at Dres's on two launches running. | D14 dres, kerbin, scene-flight, scene-map, sandbox |
