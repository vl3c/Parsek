# RACE-64: a rival's looped ship circles beside its planned orbit after a long stay at a pushed station (multiplayer R7-12)

Main's pull request 4190 has a ship that leaves a pushed station far from its own path circle beside its planned orbit, and go back once its lap is over. The others are told the place it circles at (`circlesAside` in a `BESIDE`), and this lane measures it in the game.
The folder `rival-pushed-station-loop` is the made-up flight of `FFL-184` as a loop, with its first station raised by 3,000 m, made by `FlownLoopFolders` and shared by the game's own export. The player's ship flies 150 m behind the docked ship on the
pushed station's orbit, then behind the place where the ship ends its lap, then where it comes by on its own path.

`Race64LaneLogTests` plays the lane on the disk before a flight. One of its defects is another folder, whose launches do not say that the ship circles aside: the lane turns red.
Not seen by the lane: the way in between (`LaunchListTests` compares it with the owner's view), and the station, which nobody flew to its new orbit and which the others therefore see where it was recorded.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-64-rivals-ship-circles-aside | operator by the calibration discipline (stock-tree) | **LIVE-PROVEN** 2026-12-31, run 2026-12-31_1104 on 4a1fc6cdc5, 289 s, at the first attempt (multiplayer R7-12). A rival's looped ship leaves a pushed station with no jump, circles beside its planned orbit, starts back from there and is on its own path afterwards | D19 rival-loops, beside-a-rival |
