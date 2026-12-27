# A friend's loops to the Mun, and thirty loops at once (multiplayer R7-12)

Two new lanes for the loops a player's game lists launch by launch, neither flown yet.

`RACE-44` joins a game in which a friend loops a flight past the Mun. It reads the climb, the coast and the pass of the Mun of the first launch,
a second and a third launch, the fourteenth after a warp over ten, and the last one in the Tracking Station until it is over. The `map orbit` lines
name the node of each orbit (`lan=`), so a launch that is not turned, or turned the wrong way, reds the lane.

`RACE-45` joins three friends with ten loops each and holds the `lane cost:` line under 5 ms a frame with all thirty under way, before and after a
warp of 900000 s. The cost during the warp is written too and not gated.

The patterns were matched before a flight against the lines the game's own code writes (`Race44LaneLogTests`, `Race45LaneLogTests`); the
pictures, stock's map vessels, the cost and the speed of a warp are what only the flights can show.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-44-friends-mun-loop | operator by the calibration discipline (stock-tree) | AUTHORED 2026-12-27, not flown (multiplayer R7-12). A friend's loop to the Mun, turned with the pad, at three launches, after a warp over ten and in the Tracking Station, gone after the last one listed; none a vessel, touchable or a relay | D19 rival-loops |
| RACE-45-thirty-loops | operator by the calibration discipline (stock-tree) | AUTHORED 2026-12-27, not flown (multiplayer R7-12). Thirty loops of three friends on the map in flight and in the Tracking Station, for under 5 ms of a frame | D19 rival-loops |
