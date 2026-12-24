# FFL-31 to FFL-33: a stay on the way is as long as the way on needs, and a weak pass is left out

Todo FLYBY-SEAM-CENSUS-MISSES-JUMPS, `docs/dev/plans/plan-slingshot-missions.md`. Two made-up flights whose stops at a planet are
made longer or shorter for each launch (an orbit of Eve, the ground of Duna and home; the ground of Vall and home), and one to
Jool whose pass by Duna hardly turned it, which is left out. FFL-11 (Duna and back) leaves at other times than before, so its stops
moved. Flown at 6b429fa55: FFL-11 and FFL-31 green. FFL-32 was red on its own list of forbidden lines: its jump to the third
launch passes the rest of the second without drawing it, and those edges read `unmeasured`. On the corrected list, at 27f59cb2c, FFL-32 and
FFL-33 are green.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-31-kerbin-eve-orbit-duna-ground-and-back | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-eve-orbit-duna-ground-and-back`; tag `flown`) | **LIVE-PROVEN 2026-12-24: `2026-12-24_1540` PASS** (402 s, 6b429fa55): all twelve crossings at 0 m. Loops a made-up flight to an orbit of Eve, the ground of Duna and home in one recording for two launches: laps round Eve flown again (8,720,578 s and 1,248,510 s in place of 966,025 s), the time on Duna cut. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, eve, duna, scene-flight, sandbox |
| FFL-32-kerbin-vall-ground-and-back | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-vall-ground-and-back`; tag `flown`) | **OWES A NEW FLIGHT since 2026-12-24: the made-up flight loads as 11 rows now, 9 before (todo LOOP-DOCK-AT-A-BASE-UNTIMES-THE-FLIGHT, the forge names low orbits as the recorder does); no stop moves.** **LIVE-PROVEN 2026-12-24: `2026-12-24_2217` PASS** (372 s, 27f59cb2c): all six edges of launches 1 and 3 clean; of launch 2 only the edge from Kerbin to the Sun is measured, the jumps pass the others. Loops a made-up flight to the ground of Vall and home in one recording: on the ground for 2,840,718 s on the first launch and 6,023,194 s on the third in place of 7,292,127 s. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, jool, vall, scene-flight, sandbox |
| FFL-33-kerbin-past-duna-jool | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-past-duna-jool`; tag `flown`) | **LIVE-PROVEN 2026-12-24: `2026-12-24_2223` PASS** (169 s, 27f59cb2c): its edges at 0 m. Loops a made-up flight past Duna, which turned it by less than 5 degrees, into an orbit of Jool: the pass is left out, two launches on one arc from Kerbin to Jool, both edges clean. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, jool, scene-flight, sandbox |
