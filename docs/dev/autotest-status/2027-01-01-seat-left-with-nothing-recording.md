# SEAT-5: a kerbal leaves an outside seat while nothing records his ship

For todo SEAT-LEFT-UNRECORDED-KERBAL-TWICE, found by SEAT-4 `2027-01-01_0910` (PARSEK-FAIL: drawn twice
for 109 frames, missing for 4). SEAT-4 meets the fault only when the first-change watch takes its first look late, so
SEAT-5 switches that watch off: nothing records when he leaves the seat, every time. He stands on the
ground for 7 s before he boards. SEAT-1 now takes either road of the seat leave. DKN-15 has two
more cells: the same leave in orbit, and a kerbal who comes off a ship nobody flies.

Owed: the first flight of SEAT-5, and DKN-15, SEAT-4 and SEAT-1 again on the fix.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SEAT-5-seat-left-with-nothing-recording | operator by the calibration discipline (stock-minimal; tag `pending-flight`) | Not flown yet. One EVA branch off the background leg, no undock and no rewind point; after a Rewind to Launch he is drawn exactly once across the leave | none claimed until the first green flight |
