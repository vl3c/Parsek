# SVC-1: what a save and a flight frame cost in a career of 551 recordings

Written 2026-12-26 (todos SAVE-FREEZE-MANY-RECORDINGS and FRAME-COST-MANY-RECORDINGS, PR #3833). The lane saves while
recording, after a stop and after a load, with the readable `.txt` copies on as the owner plays. It gates that the shortcuts are taken in the game; the times are read by
hand and compared with the same flight on a build without the change.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SVC-1-save-and-frame-cost-steam-career | operator (calibration discipline; steam-mirror, operator-local fixture `steam-c1-save42`) | **LIVE-PROVEN 2026-12-26: `2026-12-26_1708` PASS attempt 1** (263 s, 10d8411fd). On main 8bbde7327a the same flight reds as meant (`2026-12-26_1713`). After it the pattern for the first save after a load was tightened: the old one was met by a later save, while that save read 166 recordings again (fixed in the same PR; `2026-12-26_1727` PASS on e9208fa8e, that save 83 ms and none read again). Every save lists the recordings folder once, the first save after a load reads no recording again, and the list counter the kept bounds rest on is usable in the game. | - |
