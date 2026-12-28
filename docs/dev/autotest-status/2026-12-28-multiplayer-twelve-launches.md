# Twelve launches ahead between planets (multiplayer R7-12)

`RACE-56` loops the recorded tour of Jool's moons in the player's own multiplayer save. The tour is the committed loop that takes longest to work out of those that are told in full, and three of its ships are under way at once. At the
Space Center the game works out one launch a second until each ship has twelve ahead. The `loop launches read:` lines say what a launch costs in the real game (`ms=` for all of them, `longestMs=`).

Its patterns were tried on sample lines before the flight, and on the same lines with too few launches and without the third ship.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-56-far-loop-twelve-ahead | operator by the calibration discipline (stock-tree) | AUTHORED 2026-12-28, not flown yet (multiplayer R7-12). The next twelve launches of each of the three ships of an own loop to Jool, worked out at the Space Center and shared | D19 rival-loops |
