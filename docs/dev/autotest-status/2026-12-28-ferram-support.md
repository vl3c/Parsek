# Ferram Aerospace Research: its parachutes in a recorded flight, on a dropped stage and in pictures, its flaps and spoilers in motion

A new install, `modded-ferram` (modded-restock plus Ferram Aerospace Research 0.17.0.13, KSPBurst without
its compiler and Scale_Redist.dll; ports 50580; the four flights of 2026-12-28 had 50520), and four lanes on it (todo FERRAM-CHUTES-AND-FLAPS).
Ferram turns every stock parachute into its own `RealChuteFAR`. FERR-1 records one in a pad hop and opens
it again on the rewatch, FERR-2 is ASR-11 with Ferram's chutes, PP-88 photographs the opened ghost canopies
beside the real ones, PP-90 presses every stock control surface, which Ferram gave its own module, as a
flap and as a spoiler. The install's flight model is Ferram's, so no lane of another install flies here.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FERR-1-ferram-recorded-drop | operator by the calibration discipline (modded-ferram, `b1-pad-craft`) | LIVE-PROVEN 2026-12-28 (`2026-12-28_1652`, 486 s). The recorder writes the semi and full events of a Ferram chute; the rewatch ghost opens it half and then full. The first flight `2026-12-28_1637` was PARSEK-FAIL on waits worked out too short: it left the rewatch 100 s before the full opening. Both waits were moved 20 s later after the green flight, for margin. | none |
| FERR-2-ferram-stage-ends-landed | operator by the calibration discipline (modded-ferram, `gs1-low-chute-drop`) | LIVE-PROVEN 2026-12-28 (`2026-12-28_1635`, 95 s). A loaded stage under six open Ferram chutes (4499 m2, 3.3 m/s) is committed as a predicted touchdown, its Re-Fly slot open. | D5 controlled-decoupled-child |
| PP-88-part-parity-ferram-chutes-air | operator by the calibration discipline (modded-ferram, `b1-pad-craft`) | LIVE-PROVEN 2026-12-28 (`2026-12-28_1627`, 116 s). Every stock chute Ferram converted, at semi and full in the air, beside its ghosts: size, shape and place are the real ones, 0.4 to 4.5 degrees of sway apart. Part verdicts report-only, all ten "fail" on the sway and on the canopies of a ghost built with the chute already open, which stand 34 degrees round their line for the two clusters; no recording holds that. Plus the converted-stock-chute cell of `RealChuteGhostVisual`. | none |
| PP-90-part-parity-ferram-surfaces | operator by the calibration discipline (modded-ferram, `eva2-lko-crewed`) | LIVE-PROVEN 2026-12-28 (`2026-12-28_1629`, 335 s). Fifteen surfaces as a flap and as a spoiler, live through their motion beside their ghosts: 30 of 30 pass, no pixel apart at the end; part verdicts report-only. Plus the three `ModPartPoses` cells against Ferram's own formula. | none |
