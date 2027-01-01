# PP-181 to PP-184: five more part packs with KSPWheel's wheels

Todo KSPWHEEL-PACKS. New install `modded-wheels` (modded-restock plus REKT, Recycled Parts, Retro Future, PLANA and
Critter Crawler, their plugins and the dev install's Waterfall, kRPC port base 50940); its first provision downloads
about 260 MB. The part verdicts are report-only. PP-182 also runs the category `UsiParts` over every KSPWheel part of
the packs, whose wheel cell now walks Critter Crawler's legs as well.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-181-part-parity-wheel-packs-stowed | operator by the calibration discipline (modded-wheels) | **PASS** 2026-12-31 (`2026-12-31_1302`, attempt 1, commit 8a9645d9ad). 550 cases: 495 pass, 3 fail, 52 could not be measured. Every part of the five packs stowed, in every skin, beside its ghost in LKO | D14 kerbin / sandbox / scene-flight |
| PP-182-part-parity-wheel-packs-states | operator by the calibration discipline (modded-wheels) | **PASS** 2026-12-31 (`2026-12-31_1249`, attempt 1, commit 8a9645d9ad). 127 cases: 116 pass, 2 fail, 9 could not be measured; `UsiParts` 3 of 5 pass, 2 skip (no buoyancy or track parts here); all 18 KSPWheel parts right, `critterCrawler` legs moving=18 of 18. Every part that opens, unfolds, drops a piece or lights, in its end state beside its ghosts in LKO; then every KSPWheel leg folded out, wheel rolled and walking leg walked on made-up ground | D14 kerbin / sandbox / scene-flight |
| PP-183-part-parity-wheel-packs-motion | operator by the calibration discipline (modded-wheels) | **PASS** 2026-12-31 (`2026-12-31_1325`, attempt 1, commit 8a9645d9ad). 95 cases: 79 pass, 3 warn, 13 could not be measured. The same parts through their motion beside their ghosts | D14 kerbin / sandbox / scene-flight |
| PP-184-part-parity-wheel-packs-fx | operator by the calibration discipline (modded-wheels) | **PASS** 2026-12-31 (`2026-12-31_1332`, attempt 1, commit 8a9645d9ad). 192 cases: 155 pass, 9 warn, 16 fail, 12 could not be measured. Every engine plume, thruster puff, heat glow and lamp on a test stand in LKO beside its ghosts | D14 kerbin / sandbox / scene-flight |

PP-67 (Kerbal Foundries and the USI packs) flew again on the same build: **PASS** (`2026-12-31_1629`), its six known fails unchanged,
`UsiParts` 5 of 5. What the pictures show wrong is listed in the todo entry.

Six faults they showed are fixed in PR 4220 (folds beside control surfaces, PLANA's shuttle doors and vacuum nozzle, Retro
Future's thruster blocks and nozzle petals, Critter Crawler's engine hatch). The sweeps press each fold and the shuttle doors as
cases of their own since. All four lanes flew again on it, 2026-12-31, commit 51449b9f2e, attempt 1, all **PASS** (cases pass /
warn / fail / not measured, then the same for the first flight):

- PP-182 `2026-12-31_1823`: 121 / 0 / 4 / 11, before 116 / 0 / 2 / 9 (127 cases)
- PP-184 `2026-12-31_1829`: 167 / 7 / 6 / 12, before 155 / 9 / 16 / 12
- PP-183 `2026-12-31_1849`: 84 / 4 / 0 / 15, before 79 / 3 / 0 / 13 (95 cases)
- PP-181 `2026-12-31_1900`: 497 / 0 / 1 / 52, before 495 / 0 / 3 / 52

Of the new cases REKT's airbrake pressed while its fins are folded and its two winglets fail; both are limits in the todo entry.
PP-59 (`modded-b9aero`) flew on the same commit for SXT's folding wing: **PASS** (`2026-12-31_2334`, attempt 1, 1104 s). The replayed
wing covers the same pixels as the real one when folded and follows it through the 17 frames of the motion. The lane's other
results are in its row in `../autotest-status.md`.
