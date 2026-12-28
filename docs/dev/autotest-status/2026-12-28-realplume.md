# RealPlume on replays

PP-86 and PP-87 (todo REALPLUME-SUPPORT), authored 2026-12-28, never flown. New install `modded-realplume` (kRPC 50540: stock-minimal plus SmokeScreen, RealPlume and RealPlume Stock Configs). A new sweep word, `fx=plume-air`, holds every rocket engine's burn in the air (`design-part-ghost-parity.md` E.5). A new FLIGHT category, `SmokeScreenPlumes` (3 cells, `SmokeScreenPlumeGhostTests.cs`, in PP-86), checks the ghost's plumes against SmokeScreen's own code.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-86-part-parity-realplume-orbit | operator by the calibration discipline (modded-realplume, `eva2-lko-crewed`) | **AUTHORED 2026-12-28, never flown** (todo REALPLUME-SUPPORT). PP-60's shape: every rocket engine of KSP and Making History burning full and low beside its Parsek ghost in LKO; then the three `SmokeScreenPlumes` cells. Instrument gates and the cells gate, part verdicts report-only | D14 kerbin, sandbox, scene-flight |
| PP-87-part-parity-realplume-air | operator by the calibration discipline (modded-realplume, `b1-pad-craft`) | **AUTHORED 2026-12-28, never flown** (todo REALPLUME-SUPPORT). PP-61's shape: the same engines and the jets burning over the KSC, where the air makes the plumes short and bright. Instrument gates gate, part verdicts report-only | D14 kerbin, sandbox, scene-flight |
