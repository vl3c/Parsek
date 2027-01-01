# RDC-1: a crashed Re-Fly that is discarded or retried leaves nothing behind

The live proof of REFLY-DISCARD-AFTER-A-CRASH-KEEPS-THE-DEBRIS. The older lanes that crash a Re-Fly and then
discard it keep another ship of the mission (RW-7's stand on the pad), so their flight stays live after the crash
and never met the fault. Here both ships are lost first. Unit tests: `ReFlyDiscardAfterCrashTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RDC-1-discard-or-retry-after-a-crash | operator by the calibration discipline (stock-tree) | **FLOWN GREEN `2027-01-01_1754`** (9a8bd4af, 246 s, first attempt; 37 recordings before and after the discard, 39 after the merge). A capsule re-flown and lost again, its booster recorded as a piece: after a save and Discard Re-fly the mission has the recordings it had, after a load too; lost once more, Retry starts without that attempt, and the merge adds only the last one. | D1 discard-rollback; D5 controlled-decoupled-child; D9 rewind-to-separation, revert-during-refly-dialog; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
