# Two lanes for a base another ship's flight damages: CI-19 and CI-20

CI-13 has the base destroyed; these two break its fuel tank off instead, so the ship stands on with 18 of its 27
parts. After a rewind a base comes back in one of two ways, and each lane flies one: by its own end spawn (CI-19,
where an earlier rewind had put it back) or from the rewind's hold (CI-20, the first ship, never rewound).

CI-19's first flight (`2026-12-31_0004`) was red by its own patterns: it expected the hold after rewind 2. The game
did the right thing, once, with 18 parts, after both rewinds. Both lanes are green since: `2026-12-31_0019` and `_0029`.
Since 2026-12-31 the Space Center draws a waiting ship (todo STANDING-SHIP-NOT-IN-THE-TRACKING-STATION, last point) and
CI-19 asks for it: the rover from the end of its replay to the hit, and the other ship, held, until its flight. Green `2026-12-31_0953`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CI-19-put-back-base-damaged-by-another-ship | operator by the calibration discipline (stock-minimal; 230 s) | **LIVE-PROVEN 2026-12-31 (`2026-12-31_0019`).** A put-back rover loses its fuel tank to another ship's recorded flight (`Recorded ship damaged`). After a rewind to between the rover's end and the hit, and after one to its own launch, its end spawn waits for the hit (`Spawn held for`) and brings the smaller ship (`Damage applied`). Never two. | D9 rewind-to-launch |
| CI-20-real-base-damaged-by-another-ship-held | operator by the calibration discipline (stock-minimal; 172 s) | **LIVE-PROVEN 2026-12-31 (`2026-12-31_0029`).** The first rover, never rewound, loses the tank. After a rewind to the other ship's launch it is held until the hit (`evidence=rescue`) and put back without the lost parts (`Damaged ship put back after the hit`); its own end spawn brings no second one. | D9 rewind-to-launch |
