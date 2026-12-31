# RACE-63: a rival's ship that circles right after its undock begins beside its station (multiplayer R7-12)

Main's pull request 4166 keeps such a ship beside the station it left and moves it over to its orbit during the wait. The others are told where it begins (`aside` in a `LAUNCH`), and this lane measures it in the game.
The folder `rival-circling-route` is the made-up flight of `FFL-187` as a supply route, made by `FlownLoopFolders` and shared by the game's own export. The player's ship flies 150 m behind the station the ship leaves:
3 s into the wait the ship is about 95 m from it, and on its bare orbit it would be 327 m to the side of the station. 10 s before the wait ends the player's ship is put behind the ship's own orbit, where the ship has to be by then.

`Race63LaneLogTests` plays the lane on the disk before a flight. Two of its defects are other folders: launches that do not say where the ship begins, and a ship that never moves over; each turns the lane red.
Not seen by the lane: the way over in between (`LaunchListTests` compares it with the owner's view), and the map, where the icon stays on the orbit.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-63-rivals-ship-circles-from-beside | operator by the calibration discipline (stock-tree) | **LIVE-PROVEN** 2026-12-31 on 116e1dc806 (run 2026-12-31_0601, first attempt; multiplayer R7-12). A rival's route ship undocks and begins its laps beside its station, flies off, is on its own orbit when they end and is gone after its last dock; the station stays | D19 rival-loops, beside-a-rival |
