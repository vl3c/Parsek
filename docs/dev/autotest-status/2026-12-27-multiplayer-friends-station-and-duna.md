# A friend's loop with a station (multiplayer R7-12)

`RACE-46` joins a game in which a friend loops a flight from the pad to her own station and home. Authored 2026-12-27, not flown.
At the first launch the player's ship stands on the pad, and ship and station are read on the map 150 km up. At the sixth the
player's ship is put 120 m from the station by a teleport, and the new in-game cell `RaceRivalDock` (one cell, category of the same
name) watches the friend's ship come in from 100 m, dock and stay: drawn in every frame, no jump, the same place. It turns the
camera to the two and takes the picture `race46-dock` while they are apart. Then the ship is read on the ground at home, and gone.

The player's Jumping Flea has the persistentId of the friend's station, 2905720181, as two players who launch the same stock craft
have. A ship put beside the player's vessel in place of the station has `fromShip=0` or stands on the pad, and reds the lane.

The folder `friend-station-loop` is a made-up flight: no committed one goes to a station and comes home. It is looped as a player loops it,
and the game's own export wrote its launches (`FlownLoopFolders`), so the lane reads the exporter and the viewer together.

The patterns were matched before a flight against the lines the game's own code writes (`Race46LaneLogTests`); the cell, the pictures,
stock's map vessels and the camera are what only the flight can show.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-46-friends-station-dock | operator by the calibration discipline (stock-tree) | AUTHORED 2026-12-27, NEVER FLOWN (multiplayer R7-12). A friend's looped ship docked with her station at one launch and docking 120 m from the player's ship at another, home again and gone; a local ship with the station's persistentId is never taken for it | D19 rival-loops, beside-a-rival |
