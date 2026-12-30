# One lane for a put-back base another ship's flight damages: CI-19

CI-13 has the base destroyed; CI-19 breaks its fuel tank off instead, so the ship stands on with fewer parts. It
flies CI-13's first two acts on the same save without the missing-part preset. Owed: its first flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CI-19-put-back-base-damaged-by-another-ship | operator by the calibration discipline (stock-minimal; not flown yet; 4 to 5 min expected) | **AUTHORED 2026-12-30.** A put-back rover loses its fuel tank to another ship's recorded flight (`Recorded ship damaged`). A rewind to between the rover's end and the hit holds it and puts it back at the hit without the lost parts (`Damaged ship put back after the hit`); a rewind to its own launch lets its end spawn wait for the hit (`Spawn held for`), then brings the same smaller ship. Never two. | D9 rewind-to-launch |
