# SVC-1: what a save and a flight frame cost in a career of 551 recordings

Written 2026-12-26 (todos SAVE-FREEZE-MANY-RECORDINGS and FRAME-COST-MANY-RECORDINGS, PR #3833). The lane saves while
recording, after a stop and after a load, with the readable `.txt` copies on as the owner plays. It gates that the shortcuts are taken in the game; the times are read by
hand and compared with the same flight on a build without the change.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SVC-1-save-and-frame-cost-steam-career | operator (calibration discipline; steam-mirror, operator-local fixture `steam-c1-save42`) | **NEVER FLOWN.** Every save lists the recordings folder once, the first save after a load reads no recording again, and the list counter the kept bounds rest on is usable in the game. | - |
