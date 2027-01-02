# The near camera ends at 50 km

Owner, 2027-01-01: "always 50km" (design-far-watch.md 8.4, todo NEAR-CAMERA-50KM). 36 older lanes state or cross the
old distances (takeover 190 km, hand-back 150 km, refusal 200 km); each was re-timed from the recorded points and its own
row says what changed. One lane is new: a watch from a ship that records a supply run and mines.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-26-watch-from-a-mining-supply-run | operator by the calibration discipline (stock-minimal, `miner-rover-pad` + preset `forged-kerbin-mun-landing`) | **LIVE-PROVEN 2027-01-02: `2027-01-02_0013` PASS on 42d643f1, 354 s, on its second flight** (MINED-RUN-PROOF-THROUGH-FAR-WATCH). Its first flight `2027-01-01_2318` was INVALID(driver-gate) and found a fault: the far watch had stopped the drills (FAR-WATCH-STOPS-THE-DRILLS, fixed). A rover that records a supply run and mines watches a replayed ship climb away; the far watch takes over at 50 km and is stopped five minutes later. The rover's recording goes on with its proof and the same harvest window, and after MINE-17's dock the flight makes a route that starts at the mining site | D14 kerbin, sandbox, scene-flight |
