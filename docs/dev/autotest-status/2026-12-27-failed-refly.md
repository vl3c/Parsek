# RF-31: a Re-Fly whose ship never loads puts the game back as it was

The proof of REFLY-FAILED-KEEPS-THE-OLD-WORLD. No known save reaches the failure since REFLY-PAD-SPLIT-NAN-ORBIT
is fixed, so `InvokeRewind` takes `reflyFault=ship-missing`: the Re-Fly waits for a ship no save holds. The seam refuses the
argument unless it is armed. The host and the flight are MRW-26's.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-31-failed-refly-puts-the-game-back | operator by the calibration discipline (stock-tree; about 6 min expected) | **NOT GREEN YET.** First flight 2026-12-27_2314 INVALID: the fault left the ship findable by its root part, so the Re-Fly went through; fixed. Second flight 2026-12-27_2337 PARSEK-FAIL (expectation): the game came back as it was, but the failed Re-Fly first booked the ships launched since the split as a loss of funds in the world it then dropped; fixed. The spec now names the one stand-in the committed Runway flight brings, and 41 recordings. Third flight 2026-12-28_0011 PARSEK-FAIL (expectation): every check of the game passed, but the warp before the click stopped 0.2 s early and the clock pattern missed by 0.07 s; the lane warps to 186031 now. To be flown again. A probe stand dropped on the pad is re-flown from the flight of a second ship on the Runway, and its ship never loads: after ten seconds the Space Center shows the game of the click (careerCompare against the save made then, the clock, the open slot), and the same slot then re-flies and merges. | none claimed until the first flight |
