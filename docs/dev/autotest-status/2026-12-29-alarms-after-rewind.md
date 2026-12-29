# RF-34 to RF-36: a rewind keeps every alarm

Owner ruling of 2026-12-29 ("Keep all my alarms", flight recorder design 14.1). New seam verb `Alarms` (stock alarms set, deleted, read) and a new `alarms` facet of the career-compare row. Authored, not flown yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-34-rewind-keeps-every-alarm | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`) | **AUTHORED 2026-12-29, NEVER FLOWN.** One alarm before the recording, three during it: after Rewind to Launch all four at once, the one that rang rings again, the maneuver's waits for its ship and points at it and its node again. careerCompare report-only | D9 rewind-to-launch |
| RF-35-refly-keeps-every-alarm | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`) | **AUTHORED 2026-12-29, NEVER FLOWN.** The Re-Fly of a dropped tender has the save's own alarm and the two set later; the lab's maneuver alarm waits through the merge and a load and finds the lab when it is back | D9 rewind-to-separation |
| RF-36-refly-discard-keeps-every-alarm | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`) | **AUTHORED 2026-12-29, NEVER FLOWN.** Discard Re-fly lands with the alarm list as it stood in the attempt: one set there kept, one deleted there gone | D9 rewind-to-separation |
