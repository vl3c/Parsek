# RF-31: a Re-Fly whose ship never loads puts the game back as it was

The proof of REFLY-FAILED-KEEPS-THE-OLD-WORLD. No known save reaches the failure since REFLY-PAD-SPLIT-NAN-ORBIT
is fixed, so `InvokeRewind` takes `reflyFault=ship-missing`: the Re-Fly waits for a ship no save holds. The seam refuses the
argument unless it is armed. The host and the flight are MRW-26's.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-31-failed-refly-puts-the-game-back | operator by the calibration discipline (stock-tree; about 6 min expected) | **NOT GREEN YET.** First flight 2026-12-27_2314 INVALID: the fault left the ship findable by its root part, so the Re-Fly went through; fixed, to be flown again. A probe stand dropped on the pad is re-flown from the flight of a second ship on the Runway, and its ship never loads: after ten seconds the Space Center shows the game of the click (careerCompare against the save made then, the clock, the open slot), and the same slot then re-flies and merges. | none claimed until the first flight |
