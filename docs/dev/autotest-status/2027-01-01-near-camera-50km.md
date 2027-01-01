# The near camera ends at 50 km

Owner, 2027-01-01: "always 50km" (design-far-watch.md 8.4, todo NEAR-CAMERA-50KM). 36 older lanes state or cross the
old distances (takeover 190 km, hand-back 150 km, refusal 200 km); each was re-timed from the recorded points and its own
row says what changed. One lane is new: a watch from a ship that records a supply run and mines.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-24-watch-from-a-mining-supply-run | operator by the calibration discipline (stock-minimal, `miner-rover-pad` + preset `forged-kerbin-mun-landing`) | **AUTHORED 2027-01-01, flight owed.** A rover that records a supply run and mines watches a replayed ship climb away: at 50 km the far watch is refused (`records-mined-run`), the watch ends with its reason on screen, the mission's Watch button is greyed with the same reason, and the run keeps its proof | D14 kerbin, sandbox, scene-flight |
