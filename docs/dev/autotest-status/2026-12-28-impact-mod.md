# PP-91 and PP-92: the parts of Impact!, and its gun fired from a recorded ship

Todo IMPACT-GUN-SHOTS. Impact! 1.9.2 is a new pinned optional mod of `modded-parts`, so that install must be
provisioned again before either lane flies. PP-92 also runs the category `ImpactParts` (2 FLIGHT cells), pinned
whole.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-91-part-parity-impact-stowed | operator by the calibration discipline (modded-parts) | **LIVE-PROVEN 2026-12-28** (`2026-12-28_1730` PASS, 12 of 12 parts). Every part of Impact! stowed beside its ghost, in LKO; part verdicts report-only | D14 kerbin / sandbox / scene-flight |
| PP-92-part-parity-impact-states | operator by the calibration discipline (modded-parts) | **LIVE-PROVEN 2026-12-28** (`2026-12-28_1754` PASS, batch 2 of 2, spectrometer 3 of 3). The run before it, `2026-12-28_1733`, was PARSEK-FAIL on a wrong assumption of the gun cell: the rig ship flies with RCS and SAS on and its thrusters fired once the focus was back, which is a first change, so it was recorded live again (as designed) before the second shot; the cell now keeps it in the background. The large spectrometer deployed beside its ghosts, then `ImpactParts`: the gun fired twice from a recorded ship, the first shot through the live recorder and the second through the background one, each in a recording of its own with no Rewind Point | D14 kerbin / sandbox / scene-flight |
