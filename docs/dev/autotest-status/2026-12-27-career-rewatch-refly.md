# Career: Mission Rewatch, Re-Fly and Rewind to Launch, one after the other

Five new lanes and one changed one, authored 2026-12-27; each row says whether it has flown. Each does two of the time
features in one career, with ordinary play between or after them, and ends with the career's ground truth
(`LedgerGroundTruth`) on an unrecorded check launch. All are seam lanes on `cs-career-mun4`, because
the launch they rewind to or rewatch has to be recorded in the lane.

Changed: `RW-29-standin-retired-dismissed-across-rewind` also reads the Kerbals window's Flights tab,
which must say `(flown by <stand-in>)`. Its row stays in `../autotest-status.md`; flown again 2026-12-27 (`2026-12-27_0120`, 103 s, green).

Read on the first flights: the recordings counts (windows of two or three values; a hop is cut at its
landing or not). MRW-26's first flight (`2026-12-27_0104`) found REFLY-PAD-SPLIT-NAN-ORBIT. The rewind, structure and crew blocks report only until then.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-25-two-rewatches-with-a-flight-between | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0055`, 568 s). Flight A is flown, recovered and rewatched; flight B is then flown with auto-record on and recorded as usual; B and A are rewatched back to back; save, reload. Each return restores its save (`verified=True`), the career save after the visits equals the one before them (careerCompare), the recordings count survives the reload. | none claimed (a Mission Rewatch lane) |
| MRW-26-rewatch-with-an-open-slot-then-refly | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0311`, 359 s). A ship leaves its probe stand on the pad with an open slot; the Runway is upgraded, the mission is rewatched. The slots read the same before and after the visit, careerCompare is clean, the stand is then re-flown from the split and merged, and the upgrade crosses once. | none claimed (a Mission Rewatch lane) |
| MRW-27-rewatch-after-rewind-to-launch | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0500`, 364 s). After a Rewind to Launch that holds an older ship back for its later recovery, that ship's mission is rewatched. careerCompare is clean; the next flight restores the hold from the save, shows the ship as a ghost and lets it go at its recovery; it never turns real. | none claimed (a Mission Rewatch lane) |
| RF-26-rewind-a-later-mission-after-a-merged-refly | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0431`, 322 s). Mission A's ship is re-flown from its split and merged, mission B is flown and recovered, then Rewind to Launch of B. The rewind point and the supersede rows are carried across it unchanged, the merged slot stays closed and the open one open, the replaced attempt never comes back, and after B's dates pass the pools are what they were. | D8 / D9 / D14, as declared in the spec |
| RF-27-eva-and-flag-then-refly-the-booster | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0439`, 378 s). After the split the pilot plants a flag and boards again, the ship hops and lands; the stand is then re-flown from the split and merged before the plant's date. When the clock passes it the flag stands once, the ship's end is settled once and no second pilot appears. | D5 eva-branch / controlled-decoupled-child, D7 flag-plant, D8 ground-truth-harness, D9 rewind-to-separation / supersede-relation, D14 |
