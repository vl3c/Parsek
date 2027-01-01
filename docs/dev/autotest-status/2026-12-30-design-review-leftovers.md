# Three lanes for the design review's small leftovers: CI-17, CI-18 and EVA-31

Written with the fixes of todo DESIGN-REVIEW-2026-12-23, "Left by bugs that are fixed and archived". First
flights 2026-12-30 at af18719f2e, none green. All three are green since; what the first flights led to:

- CI-17: the loss came at 147.9 and the window began at 148. Everything else it asks for was in the log. PASS `2026-12-30_1332` at 1159cbcad6.
- CI-18: INVALID twice (`switchclick refused reason=fly-control-missing site=ksc`): both ships were put back
  while the player stood at the Space Center, and stock makes no marker for a ship added there. Fixed in the
  mod (`KscMarkerRefresh`); the lane now asks for that line too. `2026-12-30_1335` at 1159cbcad6 was red on one pattern
  that took a flight id with dashes for wrong; no mod code changed, and the corrected lane flew green: PASS
  `2026-12-30_1353` at 3bcc21ea45.
- EVA-31 `2026-12-30_1244`: INVALID, nothing recorded. Two faults of the mod: a kerbal on the pad was taken for
  a ship before its launch, and with auto-merge on the idle flight was thrown away without its message.
  `2026-12-30_1339` at 1159cbcad6: INVALID again. The message is right now and the kerbal is watched, but his walk did
  not count: stock keeps a kerbal on the pad PRELAUNCH below 2.5 m/s. Fixed: PASS `2026-12-30_1350`
  at 3bcc21ea45.

- CI-17 and CI-18 are the two S2-G1 cases CI-13 could not reach. EVA-31 holds S1-G1 and S12-G5 on one pad.
- Flown again because their code changed: RS-1 `2026-12-30_1250`, RS-2 `_1252`, IR-15 `_1256` at af18719f2e and CI-13
  `_1326` at 1159cbcad6, all PASS. LAB-15 `_1329` was red because a log line it reads had changed; with the line put
  back it is PASS, `_1344` at 748743a4a3.
- S7-G1 needed no lane: RVR-33 flies a stop that takes stored parts only since 2026-12-27.
- X1-G1 in orbit has no lane: no short flight was found in which an orbital route stops because a ship is
  gone and that very ship comes back. `RouteEndpointRescanRecoveryTests` covers the code.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CI-17-base-loses-last-piece-in-later-stay | operator by the calibration discipline (stock-minimal; PASS `2026-12-30_1332`; about 4 min expected) | **AUTHORED 2026-12-30.** A docked base loses its rover half in one stay (damaged, the other half stands) and the other half's command part in a later recorded flight: `Damaged ships installed`, then `Recorded ship destroyed ... , its last piece): event of flight`; after a rewind to the docking flight it is not put back. | D9 rewind-to-launch |
| CI-18-lost-base-in-a-save-with-its-older-copy | operator by the calibration discipline (stock-minimal; PASS `2026-12-30_1353`; about 4 min expected) | **AUTHORED 2026-12-30.** A put-back base (new pid) is destroyed; a rewind to a save that holds the first base finds it by its recording (`Destroyed ship found by its recording`), holds it (`evidence=terminated`), and it is gone past the loss. | D9 rewind-to-launch |
| EVA-31-kerbal-alone-recorded-idle-message-kept | operator by the calibration discipline (stock-minimal; PASS `2026-12-30_1350`, again `2027-01-01_0744`; about 3 min expected) | **AUTHORED 2026-12-30.** "Recording discarded - idle on pad" waits for the Space Center and is posted there; a kerbal who stepped out unrecorded, flown again from the Tracking Station, is recorded from the first steps. | D14 scene-ts |
