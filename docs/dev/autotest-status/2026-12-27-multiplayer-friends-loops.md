# A friend's loops in the other players' games (multiplayer R7-12)

One new lane, `RACE-43`, and a loop in the shared folder of `RACE-3` and `RACE-4`. A player shares the plain loops of his
missions (round one planet, no dock) with his flights, and the other players' games fly them again at their own dates.
`RACE-43` joins such a game and reads three launches of a hop, the date its loop was turned off, and a ship to an orbit
before and after a warp over ten launches, in the flight scene and in the Tracking Station. Not flown yet.

In `rival-station` the mission of Ada's station is looped now, so `RACE-4` plays its session with a loop flying in it and
compares the two saves as before; it has a pattern for the loop's ship, and is owed a flight with it. `RACE-3` reads nothing of
the loop and flies the same folder: it is the smoke lane for the flights that are not looped.

The patterns were matched before a flight against the lines the game's own code writes (`Race43LaneLogTests`,
`Race4LaneLogTests`, `Race3LaneLogTests`); the picture, stock's map vessels and the speed of a warp are what only the
flight can show.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-43-friends-loop | operator by the calibration discipline (stock-tree) | **PASS again with main 1.0.7 joined in (PR 4080), at 64f172ef2f: `2026-12-29_1824` (223 s).** LIVE-PROVEN 2026-12-27 on f998d1ba08, first flight, 229 s (multiplayer R7-12); RACE-4 and RACE-3 green with it on 2de90d1a7a. Three launches of a friend's looped hop in one place of the flight scene, the ship under way gone at the date the loop was turned off, a looped ship to an orbit at its first launch and ten launches later with the same vessel on the map, and in the Tracking Station; none a vessel, touchable or a relay | D19 rival-loops |
