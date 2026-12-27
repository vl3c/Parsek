# A friend's loops to the Mun, and thirty loops at once (multiplayer R7-12)

Two new lanes for the loops a player's game lists launch by launch. Both flew 2026-12-27 on 50e6feb9b3: `RACE-44` green (run 2026-12-27_0850),
`RACE-45` red by counts that the lane had wrong. Both are green on d9c884bf6d (runs 2026-12-27_1152 and 2026-12-27_1148); nothing is owed.

`RACE-44` joins a game in which a friend loops a flight past the Mun. It reads the climb, the coast and the pass of the Mun of the first launch,
a second and a third launch, the fourteenth after a warp over ten, and the last one in the Tracking Station until it is over. The `map orbit` lines
name the node of each orbit (`lan=`), so a launch that is not turned, or turned the wrong way, reds the lane. The picture of that flight was too close to Kerbin to show the Mun;
there are two now, Kerbin from 28000 km and the Mun from 5000 km as the ship passes it.

`RACE-45` joins three friends with ten loops each and holds the `lane cost:` line under 5 ms a frame with all thirty under way, before and after a
warp of 900000 s. The cost during the warp is written too and not gated. Its first flight measured 0.18 to 0.53 ms a frame, and 93.5 ms
for the longest one, while the first ships were built: 12 to 16 of them are near enough, up to the limit of 16 for loops (`refused=24`).

What that flight had other than the lane expected, and why the game is right:

- 42 ships on the map, not 48. Eighteen flights leave a craft in space, but the six past the Mun leave its reach at about 51650 s and are gone from
  there, as no shared file says where they go next (design 7.7). The store's `leftovers=18` counts the flights that leave one, at any date.
- In the Tracking Station `rec=ada-4` to `ada-9` round Kerbin are the ships of those flights' loops; such lines end with `loop=true` now. The 48 lines
  there were 42 vessels and some hops built again: the icon of a hop that is over is taken away, and its next launch gets a new one.
- `listhandles kind=rivals ghosts=18` counts the flights the engine has a ghost of; one that found no room is on the map only.

The patterns were matched before a flight against the lines the game's own code writes (`Race44LaneLogTests`, `Race45LaneLogTests`); the
pictures, stock's map vessels, the cost and the speed of a warp are what only the flights can show.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-44-friends-mun-loop | operator by the calibration discipline (stock-tree) | LIVE-PROVEN 2026-12-27 on 50e6feb9b3, run 2026-12-27_0850, with its two pictures on d9c884bf6d, run 2026-12-27_1152 (multiplayer R7-12). A friend's loop to the Mun, turned with the pad, at three launches, after a warp over ten and in the Tracking Station, gone after the last one listed; none a vessel, touchable or a relay | D19 rival-loops |
| RACE-45-thirty-loops | operator by the calibration discipline (stock-tree) | LIVE-PROVEN 2026-12-27 on d9c884bf6d, run 2026-12-27_1148 (multiplayer R7-12). Thirty loops of three friends on the map in flight and in the Tracking Station, for under 5 ms of a frame | D19 rival-loops |
