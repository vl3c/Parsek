# RF-48: a Restart of a Re-Fly whose ship never loads puts the game back as it was before the Re-Fly

The proof of what REFLY-FAILED-KEEPS-THE-OLD-WORLD had left. `ReFlyRevert choice=retry` takes InvokeRewind's
`reflyFault=ship-missing`, so the Re-Fly runs first and only its Restart fails. The host and the flight are RF-31's.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-48-failed-restart-puts-the-game-back | operator by the calibration discipline (stock-tree; 337 s) | First flight 2026-12-31_0011 (on d16c9585) PARSEK-FAIL (expectation): every check of the game passed, one clock pattern was missed by 0.02 s; widened, to be flown again. A probe stand dropped on the pad is re-flown from the flight of a second ship on the Runway; the Re-Fly runs, is restarted from the revert dialog, and the restarted one never gets its ship: after ten seconds the Space Center shows the game of the first click (careerCompare against the save made then, the clock, the open slot), and the same slot then re-flies and merges. | none claimed until the first flight |
