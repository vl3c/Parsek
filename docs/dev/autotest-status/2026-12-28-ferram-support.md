# Ferram Aerospace Research: its parachutes in a recorded flight, on a dropped stage and in pictures, its flaps and spoilers in motion

A new install, `modded-ferram` (modded-restock plus Ferram Aerospace Research 0.17.0.13, KSPBurst without
its compiler and Scale_Redist.dll; ports 50520), and four lanes on it (todo FERRAM-CHUTES-AND-FLAPS).
Ferram turns every stock parachute into its own `RealChuteFAR`. FERR-1 records one in a pad hop and opens
it again on the rewatch, FERR-2 is ASR-11 with Ferram's chutes, PP-88 photographs the opened ghost canopies
beside the real ones, PP-90 presses every stock control surface, which Ferram gave its own module, as a
flap and as a spoiler. The install's flight model is Ferram's, so no lane of another install flies here.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FERR-1-ferram-recorded-drop | operator by the calibration discipline (modded-ferram, `b1-pad-craft`) | AUTHORED 2026-12-28, not flown. The recorder writes the semi and full events of a Ferram chute; the rewatch ghost opens it. | none |
| FERR-2-ferram-stage-ends-landed | operator by the calibration discipline (modded-ferram, `gs1-low-chute-drop`) | AUTHORED 2026-12-28, not flown. A loaded stage under six open Ferram chutes is committed as a predicted touchdown, its Re-Fly slot open. | D5 controlled-decoupled-child |
| PP-88-part-parity-ferram-chutes-air | operator by the calibration discipline (modded-ferram, `b1-pad-craft`) | AUTHORED 2026-12-28, not flown. Every stock chute Ferram converted, at semi and full in the air, beside its ghosts; part verdicts report-only. Plus the converted-stock-chute cell of `RealChuteGhostVisual`. | none |
| PP-90-part-parity-ferram-surfaces | operator by the calibration discipline (modded-ferram, `eva2-lko-crewed`) | AUTHORED 2026-12-28, not flown. Every surface as a flap and as a spoiler, live through its motion beside its ghosts; part verdicts report-only. Plus the three `ModPartPoses` cells against Ferram's own formula. | none |
