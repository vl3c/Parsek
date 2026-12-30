# Three lanes for the design review's small leftovers: CI-17, CI-18 and EVA-31

Written with the fixes of todo DESIGN-REVIEW-2026-12-23, "Left by bugs that are fixed and archived". First
flights 2026-12-30 at af18719f2e, none green; the lanes and two faults of the mod are fixed, and they fly again:

- CI-17: the loss came at 147.9 and the window began at 148. Everything else it asks for was in the log.
- CI-18: INVALID twice (`switchclick refused reason=fly-control-missing site=ksc`): both ships were put back
  while the player stood at the Space Center, and stock makes no marker for a ship added there. Fixed in the
  mod (`KscMarkerRefresh`); the lane now asks for that line too.
- EVA-31 `2026-12-30_1244`: INVALID, nothing recorded. Two faults of the mod: a kerbal on the pad was taken for
  a ship before its launch, and with auto-merge on the idle flight was thrown away without its message.

- CI-17 and CI-18 are the two S2-G1 cases CI-13 could not reach. EVA-31 holds S1-G1 and S12-G5 on one pad.
- To fly again with the same build, because their code changed: CI-13, LAB-15, IR-15, RS-1, RS-2.
- S7-G1 needed no lane: RVR-33 flies a stop that takes stored parts only since 2026-12-27.
- X1-G1 in orbit has no lane: no short flight was found in which an orbital route stops because a ship is
  gone and that very ship comes back. `RouteEndpointRescanRecoveryTests` covers the code.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CI-17-base-loses-last-piece-in-later-stay | operator by the calibration discipline (stock-minimal; flown once, not green; about 4 min expected) | **AUTHORED 2026-12-30.** A docked base loses its rover half in one stay (damaged, the other half stands) and the other half's command part in a later recorded flight: `Damaged ships installed`, then `Recorded ship destroyed ... , its last piece): event of flight`; after a rewind to the docking flight it is not put back. | D9 rewind-to-launch |
| CI-18-lost-base-in-a-save-with-its-older-copy | operator by the calibration discipline (stock-minimal; flown once, not green; about 4 min expected) | **AUTHORED 2026-12-30.** A put-back base (new pid) is destroyed; a rewind to a save that holds the first base finds it by its recording (`Destroyed ship found by its recording`), holds it (`evidence=terminated`), and it is gone past the loss. | D9 rewind-to-launch |
| EVA-31-kerbal-alone-recorded-idle-message-kept | operator by the calibration discipline (stock-minimal; flown once, not green; about 3 min expected) | **AUTHORED 2026-12-30.** "Recording discarded - idle on pad" waits for the Space Center and is posted there; a kerbal who stepped out unrecorded, flown again from the Tracking Station, is recorded from the first steps. | D14 scene-ts |
