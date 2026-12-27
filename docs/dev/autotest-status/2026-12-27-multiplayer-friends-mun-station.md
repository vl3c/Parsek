# A friend's ship at a station round the Mun (multiplayer R7-12)

`RACE-49` joins a game in which a friend loops a flight from the pad to her station 50 km over the Mun. Its first flight (`2026-12-27_1555`) showed all of it and was red on one pattern: the game had chosen
the fourth launch long before the mark the pattern began at, as it does under warp. Its second (`2026-12-27_1609`) was
red on another: `docked=` reads just under a metre by its making and printed as 1.00, which RACE-47 allows and this lane and RACE-46 now do too. To be flown again. The player's ship is put
on a level orbit beside the station, where that crosses the Mun's equator. Her fourth launch comes over to the station, docks with it, goes on there
with the next recording of the flight and is gone when the launch is over. The in-game cell `RaceRivalDock` of `RACE-46` watches the dock.

What is new against `RACE-46`: at the Mun a launch is turned into the plane the station has by then, by 0.86 degrees here. 120 s before the dock the ship is
1200 m from the player's; without the turn it would be 3000 m, and `Race49LaneLogTests` plays such a folder and turns red. That class now measures the metres between
the ships from the folder's own orbits and samples. For that the bodies of `RaceLaneStage` stand turned as stock's do; before, a sample over the ground and an orbit
did not meet there, which no reading of a height could show.

The folder `friend-mun-station-loop` is made by `FlownLoopFolders` and shared by the game's own export.

A tilt of many degrees (Minmus, Duna, Jool) no lane sees. The teleport makes level orbits only, and those do not stay near such a station long enough.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-49-friends-mun-station | operator by the calibration discipline (stock-tree) | AUTHORED 2026-12-27, FLOWN TWICE, RED ON ONE PATTERN OF ITS OWN EACH TIME, both corrected (multiplayer R7-12). A friend's looped ship comes over to the friend's station round the Mun in the plane of its orbit, docks without a jump 590 m from the player's ship, stays, and is gone when the launch is over; none a vessel, touchable or a relay | D19 rival-loops, beside-a-rival |
