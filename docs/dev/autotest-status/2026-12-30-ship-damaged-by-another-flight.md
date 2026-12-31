# Two lanes for a base another ship's flight damages: CI-19 and CI-20

CI-13 has the base destroyed; these two break its fuel tank off instead, so the ship stands on with 18 of its 27
parts. After a rewind a base comes back in one of two ways, and each lane flies one: by its own end spawn (CI-19,
where an earlier rewind had put it back) or from the rewind's hold (CI-20, the first ship, never rewound).

CI-19's first flight (`2026-12-31_0004`) was red by its own patterns: it expected the hold after rewind 2. The game
did the right thing, once, with 18 parts, after both rewinds. Owed: the next flight of CI-19, the first of CI-20.
Not in either lane: the Space Center draws no ship that waits past the end of its recording, this one included
(todo STANDING-SHIP-NOT-IN-THE-TRACKING-STATION, last point).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CI-19-put-back-base-damaged-by-another-ship | operator by the calibration discipline (stock-minimal; 235 s) | **FLOWN 2026-12-31, red by the lane's own act 3 patterns, corrected.** A put-back rover loses its fuel tank to another ship's recorded flight (`Recorded ship damaged`). After a rewind to between the rover's end and the hit, and after one to its own launch, its end spawn waits for the hit (`Spawn held for`) and brings the smaller ship (`Damage applied`). Never two. | D9 rewind-to-launch |
| CI-20-real-base-damaged-by-another-ship-held | operator by the calibration discipline (stock-minimal; not flown yet; about 2.5 min expected) | **AUTHORED 2026-12-31.** The first rover, never rewound, loses the tank. After a rewind to the other ship's launch it is held until the hit (`evidence=rescue`) and put back without the lost parts (`Damaged ship put back after the hit`); its own end spawn brings no second one. | D9 rewind-to-launch |
