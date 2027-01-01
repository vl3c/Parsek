# GS-14: an engine on a dropped stage lights nothing on the ship it left

Authored on branch `agent/project-thread-7kjtyy` with the fix of todo DROPPED-STAGE-ENGINE-LIT-AGAIN-AFTER-A-CUT. The ship of
`dres-orbit-recorded` is the only one in the committed saves whose recording holds ignitions on parts that had left: eight
separation motors, one physics step after the side stages went. Flown green on the first try.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| GS-14-dropped-stage-engine-stays-dark | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2027-01-01** (`2027-01-01_1913`, 108 s, build e8c5dc5ebb). The launch of the Dres rocket plays as a loop beside a flea on the pad, and the camera watches it. The three main engines light; after the side stages drop, the ignitions of their eight separation motors are skipped for flame and for sound (`reason=ignored-recorded-signal`), where the old build lit all eight on the ship. The two dropped stages light their own four each | none claimed |
