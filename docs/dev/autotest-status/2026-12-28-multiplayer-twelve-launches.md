# Twelve launches ahead between planets (multiplayer R7-12)

`RACE-56` loops the recorded tour of Jool's moons in the player's own multiplayer save. The tour is the committed loop that takes longest to work out of those that are told in full, and three of its ships are under way at once. At the
Space Center the game works out one launch a second until each ship has twelve ahead. The `loop launches read:` lines say what a launch costs in the real game (`ms=` for all of them, `longestMs=`).

First flight, run 2026-12-28_2159: green. Twelve launches of a ship took 1.09 to 1.19 s in all, 100 to 149 ms the longest. Since then a list reads two launches of a loop that is shared already, and the lane goes to the Tracking Station
and back to see it.

Second flight, run 2026-12-28_2231: `PARSEK-FAIL`. The second ship had two launches ahead and not twelve on the first visit (it got its twelve on the second): two launches in a row took over 100 ms (103 and 101), which ended a list
then. The game takes about 100 ms for each of this tour, so chance said how many were told. Fixed: slow launches only cut a list short, and it goes on to twelve once it is told (`LaunchList.LongMs`, `r7-owner-review.md`).

Third flight, run 2026-12-28_2331, on that fix: green. Each ship had its twelve on the first visit (1.11 to 1.49 s in all, 92 to 124 ms a launch, 140 to 174 ms the longest) and two after the visit to the Tracking Station.

Its patterns were tried on sample lines before the flight, and on the same lines with too few launches and without the third ship.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-56-far-loop-twelve-ahead | operator by the calibration discipline (stock-tree) | AUTHORED 2026-12-28, green 2026-12-28_2331 (multiplayer R7-12). The next twelve launches of each of the three ships of an own loop to Jool, worked out at the Space Center and shared | D19 rival-loops |
