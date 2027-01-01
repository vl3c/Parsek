# RDC-2: a Re-Fly started right after a crash saves the crashed flight first

The live proof of REFLY-STARTED-WHILE-A-CRASHED-FLIGHT-WAITS. RDC-1 and the other Re-Fly lanes start from a loaded
save with nothing waiting, and SURV-3 (the next ship's first change saves the crashed flight) has no separation to
re-fly. Unit tests: `ReFlyStartWaitingFlightTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RDC-2-refly-right-after-a-crash | operator by the calibration discipline (stock-tree) | **FLOWN GREEN `2027-01-01_2037`** (a0d527ee, first attempt; 37 recordings after the first mission and while the crashed flight waits, 42 after the merge). A second flight is lost with no ship of its mission left, and the first mission's capsule is re-flown from the same scene: the crashed flight is on the timeline before the game is saved for the Re-Fly, the Re-Fly records in the first mission and merges there. | D1 auto-merge; D5 controlled-decoupled-child; D9 rewind-to-separation; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
