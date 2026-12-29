# A rival's ship that hurries to its station, and one that is led in along its orbit (multiplayer R7-12)

Two lanes for the two shapes of rivals' loops and supply routes that no lane shows (pull requests 3921 and 3934). Both are green on their first flight (2026-12-29).

- `RACE-58`: the ship of a looped flight is 7.76 s late for its station at the second launch and makes that up on a part it flies by itself. The player's ship is put 150 m behind the station, on a round orbit of the same tilt
  (`CheatTeleport op=orbit-direct` with `inc` and `lan`), once before the ship is handed over to the station and once before it docks. Without the hurry the ship would be 17 km behind.
- `RACE-59`: the ship of a supply route to a station round Duna is led in along the station's orbit. It is read 500, 200 and 10 s before the dock, each time with the player's ship put behind the station anew, because the station's
  orbit is a little stretched. Without the lead the ship would be 10 km off. The in-game cell of `RACE-46` is not used: the recorded gap at the dock is 2.95 m, more than it allows.

The folders `rival-hurrying-loop` and `rival-led-in-route` are made by `FlownLoopFolders` and shared by the game's own export. `Race58LaneLogTests` and `Race59LaneLogTests` play both lanes on the disk before a flight; each has a
folder whose launches say no hurry or no lead, which turns the lane red.

Not seen by either lane: how the hurry looks, and the start of the lead half an hour before the dock.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-58-rivals-hurrying-ship | operator by the calibration discipline (stock-tree) | **LIVE-PROVEN** on its first flight, `2026-12-29_0346`, 367 s (multiplayer R7-12). A rival's looped ship that hurries is near its station before and after it is handed over to it, docks without a jump and stays | D19 rival-loops, beside-a-rival, ingame |
| RACE-59-rivals-ship-led-in | operator by the calibration discipline (stock-tree) | **LIVE-PROVEN** on its first flight, `2026-12-29_0352`, 225 s (multiplayer R7-12). The ship of a rival's supply route comes to its station round Duna along the station's orbit, docks and is gone; the station stays | D19 rival-loops, beside-a-rival |
