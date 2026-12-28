# A friend's supply route: the ships that left, and none after the pause (multiplayer R7-12)

`RACE-47` joins a game in which a friend sends a supply route from the pad to her station. Green on 318a5b813f (run
2026-12-27_1422, 357 s). On its first flight (2026-12-27_1357) one pattern had the player's own share wrong: the teleport earns stock's altitude record. The first ship docks
120 m from the player's own, watched by the in-game cell `RaceRivalDock` of `RACE-46` (picture `rival-dock`). At the date the second would be 10 s
from the dock no ship is there: it stayed home. The third is 10 s from the dock again. Then the friend's next share is laid in the folder: she paused
the route while the fourth was under way. In the Tracking Station that one is on the map before the pause and gone after it, and the fifth never comes.

On 2026-12-28 it was red on the merged version (run `2026-12-28_1306`): the lane had looked at the folder before the pause was laid in it (todo MP-LANE-47-READS-THE-OLD-FOLDER). It asks for a new look now.

The run of a route ends at its last dock, as in its owner's game, so the ship is gone from that date on. The cell stops watching there.

The folders `friend-supply-route` and `friend-supply-route-paused` are a made-up flight, sent as the route the game offers of it. The game's own export
shared it at each change (`FlownLoopFolders`). The same build wrote `friend-station-loop` of `RACE-46` anew: it was older than the last mend of the export.

The patterns were matched before a flight against the lines the game's own code writes (`Race47LaneLogTests`). Two of the defects are other folders: one
in which the second ship was never held, and one that never hears of the pause. The cell, the picture, stock's map vessels and the camera are what only
the flight can show.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-47-friends-supply-route | operator by the calibration discipline (stock-tree) | LIVE-PROVEN 2026-12-27 (run 2026-12-27_1422, multiplayer R7-12). A friend's supply route: its ship docks with her station beside the player's ship, the launch that stayed home is not drawn, the next one is, and after the pause the ship under way is gone and no other comes; none a vessel, touchable or a relay | D19 rival-loops, beside-a-rival |
