# SEAT-5: a kerbal leaves an outside seat while nothing records his ship

For todo SEAT-LEFT-UNRECORDED-KERBAL-TWICE, found by SEAT-4 `2027-01-01_0910` (PARSEK-FAIL: drawn twice
for 109 frames, missing for 4). SEAT-4 meets the fault only when the first-change watch takes its first look late, so
SEAT-5 switches that watch off: nothing records when he leaves the seat, every time. He stands on the
ground for 7 s before he boards. SEAT-1 accepts either road of the
boarding and of the leave: `2027-01-01_0946` was red only for the live recorder's merge line while the
background recorder had written the merge, one EVA and the expected 6 recordings. DKN-15 has five
more cells in orbit: the same leave, two kerbals thrown off that ship in one frame, a kerbal who comes
off a ship nobody flies, and both single cases with a probe that undocks in the same frame.

Green on the first version of the fix: SEAT-5 `2027-01-01_0936`, DKN-15 with its first two new cells
`2027-01-01_0939`, SEAT-4 `2027-01-01_0941`. Owed: all four on the version that also covers another piece leaving in
the same frame.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SEAT-5-seat-left-with-nothing-recording | operator by the calibration discipline (stock-minimal; tag `flown`) | **GREEN `2027-01-01_0936`** on its first flight. One EVA branch off the background leg, no undock and no rewind point; after a Rewind to Launch he is drawn exactly once across the leave | D14 kerbin, sandbox, scene-flight |
