# A friend's loop with a station, and one to Duna (multiplayer R7-12)

`RACE-46` joins a game in which a friend loops a flight from the pad to her own station and home. Flown once, 2026-12-27 on b5849aa7f6 (run
2026-12-27_1322): the cell passed (the ship docked 0.99 m from its place, no jump in 1297 frames), and the lane was red by its own next reading, taken
70 s before the dock because the runner loads its save from before the cell again. It waits for the dock now; to fly again.
At the first launch the player's ship stands on the pad, and ship and station are read on the map 150 km up. At the sixth the
player's ship is put 120 m from the station by a teleport, and the new in-game cell `RaceRivalDock` (one cell, category of the same
name) watches the friend's ship come in from 100 m, dock and stay: drawn in every frame, no jump, the same place. It turns the
camera to the two and takes the picture `race46-dock` while they are apart. Then the ship is read on the ground at home, and gone.

The player's Jumping Flea has the persistentId of the friend's station, 2905720181, as two players who launch the same stock craft
have. A ship put beside the player's vessel in place of the station has `fromShip=0` or stands on the pad, and reds the lane.

The folder `friend-station-loop` is a made-up flight: no committed one goes to a station and comes home. It is looped as a player loops it,
and the game's own export wrote its launches (`FlownLoopFolders`), so the lane reads the exporter and the viewer together.

`RACE-48` joins a game in which a friend loops a flight round the Sun to Duna, two ships of it under way at once. Green on its first
flight, 2026-12-27 on b5849aa7f6 (run 2026-12-27_1327). It reads the climb, the way round the Sun, the arc of the launch's own, both ships at once, the arrival at Duna, the end of the first ship
while the second flies on, and the last launch until it is over. The `map orbit` lines name the size and the node of each arc, so an arc that is not
turned, or is another launch's, reds the lane. The long ways are jumped (`TimeJump`), each change of orbit that is read is warped over. Its folder
`friend-duna-loop` is made up too: no committed loop to Duna has two ships at once, and one to Duna and back is refused (`tour`).

The patterns were matched before a flight against the lines the game's own code writes (`Race46LaneLogTests`, `Race48LaneLogTests`); the cell, the pictures,
stock's map vessels and the camera are what only the flights can show.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-46-friends-station-dock | operator by the calibration discipline (stock-tree) | AUTHORED 2026-12-27, first flight red by the lane's own order of steps, put right (multiplayer R7-12). A friend's looped ship docked with her station at one launch and docking 120 m from the player's ship at another, home again and gone; a local ship with the station's persistentId is never taken for it | D19 rival-loops, beside-a-rival |
| RACE-48-friends-duna-loop | operator by the calibration discipline (stock-tree) | LIVE-PROVEN 2026-12-27 on b5849aa7f6, run 2026-12-27_1327 (multiplayer R7-12). A friend's loop to Duna, two ships at once, each launch on its own arc by size and node, over warps and jumps, gone after the last one listed; none a vessel, touchable or a relay | D19 rival-loops |
