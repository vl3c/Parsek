# The scoring table's extra entries, flown (multiplayer R7-15)

`RACE-54` lets the second player, whose space center is not stock's, fly into space, find an anomaly and come down on the own runway, pad and grounds, and reads the four rows on both players'
boards. Before that a new in-game category, `RaceAnomalies` (two cells, Space Center), runs in both saves: Kerbin's green monolith stands where the race id puts it, and no anomaly of the
table is within 10 km of any of the four space centers. Stock's Set Position call moves the ship (`CheatTeleport op=position-direct`, new), so the dates are marked and bring no points.

`Race54LaneLogTests` plays the lane on the disk before a flight. First flight 2026-12-28_1940, RED: both cells of `RaceAnomalies` passed and the anomaly, the runway and the pad reached the board; `KSCLanding`
did not come, because at the first level stock gives that name to the grounds alone. The lane lands there too since. Second flight 2026-12-28_2113, RED: all five entries came and are on the board; two lines of the
ledger's own check at the commit are errors, a gap of that check (todo EARNINGS-CHECK-CUT-IN-MERGED-PAY), no money is wrong. The lane now gets the distance records before the way down that cuts the recording. Third flight 2026-12-28_2138: GREEN, first attempt. RACE-7, RACE-9, RACE-10 and RACE-26 are green with the same change.
The readings to expect are in the lane's header.

Not seen by any lane: a landing or an anomaly that scores, the sets (all moons, flags on worlds), the anomalies of the other worlds.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-54-extra-entries | operator by MECHANISM (a race lane, stock-tree) | AUTHORED 2026-12-28; GREEN 2026-12-28_2138 after two red runs (multiplayer R7-15). An anomaly and the three landings at a moved space center, stock's own completion of each, on both boards with the same dates; the green monolith in one place in two saves. EXTENDED 2027-01-02 (R9-06), not flown with it yet: on the pad the in-game category `RaceStats`; at the stop the notes of the flown ship and what the watch took of a tick (under 0.05 ms); the flight counted for Statistics and Records | D19 create, join, two-saves |
