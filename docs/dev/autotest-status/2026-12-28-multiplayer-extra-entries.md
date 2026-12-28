# The scoring table's extra entries, flown (multiplayer R7-15)

`RACE-54` lets the second player, whose space center is not stock's, fly into space, find an anomaly and come down on the own runway and pad, and reads the four rows on both players'
boards. Before that a new in-game category, `RaceAnomalies` (two cells, Space Center), runs in both saves: Kerbin's green monolith stands where the race id puts it, and no anomaly of the
table is within 10 km of any of the four space centers. Stock's Set Position call moves the ship (`CheatTeleport op=position-direct`, new), so the dates are marked and bring no points.

`Race54LaneLogTests` plays the lane on the disk before a flight. Never flown; the readings to expect are in the lane's header.

Not seen by any lane: a landing or an anomaly that scores, the sets (all moons, flags on worlds), the anomalies of the other worlds.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-54-extra-entries | operator by MECHANISM (a race lane, stock-tree) | AUTHORED 2026-12-28, never flown (multiplayer R7-15). An anomaly and the three landings at a moved space center, stock's own completion of each, on both boards with the same dates; the green monolith in one place in two saves; no message names the anomaly | D19 create, join, two-saves |
