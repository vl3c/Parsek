# A rival's ship that stays docked, and one at a base on the ground (multiplayer R7-12)

Two lanes for the three newest parts of rivals' supply routes: a start at a station, a dock on the way (its recording has the station's parts too, which are hidden), and a stay that is too long to be written
out whole. `RACE-50` flew green on its first flight (run 2026-12-27_1959 on b5350a6fcc, 501 s): the ship comes in from 100 m without a jump or a missing frame in 652 frames, and in the middle of the stay
it is 0.01 m from the station. Its pictures are of the night side and show little. Before `RACE-51` flew, the review of the lane found that a rival's ship was gone for some frames where one recording
ends and the next begins (todo MP-RIVAL-SEAM-BLANK), which the lane would have been red for. That is fixed. Its first flight (2026-12-27_2302 on 12fa553cb7, 272 s) had both docks without a missing frame (2025 and
239 frames, `blank=0 jump=0.00`) and was red on one pattern of its own: it wanted no model for the ship at its station, 550 km away, and a ship drawn under warp keeps its model for 300 s after it, hidden. The
pattern allows both now, and the second flight is green (2026-12-28_0031 on 2a70121f53, 351 s; 2032 and 239 frames, `blank=0 jump=0.00`).

- `RACE-50`: the route goes from a station 150 km up to one at 400 km and on to one at 700 km. The stations' orbits are tilted by 20 degrees. The ship stays docked at the second for 34 minutes. The player's ship flies
  along 150 m behind a station, on the station's own orbit: `CheatTeleport op=orbit-direct` takes `inc` and `lan` for that.
- `RACE-51`: the route goes from a station down to a base and back to the station. The base stands 314 m north of the launch pad of the second space center, which the joining player gets, and that player's ship stands on the pad.

Both use the in-game cell `RaceRivalDock` of `RACE-46` twice: for the dock, and in the middle of the stay after a warp, where it finds the two docked. The cell now goes on where one recording of a launch follows
another (`handovers=`), so a ship that is missing for a frame there is seen (`blank=`), and it allows a lander's speed.

The folders `rival-long-stay` and `rival-base-route` are made by `FlownLoopFolders` and shared by the game's own export. `Race50LaneLogTests` and `Race51LaneLogTests` play both lanes on the disk before a flight.

Not seen by any lane: a stay of days, a base that was moved, a rival's loop (not a route) that starts at a station.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-50-rivals-long-stay | operator by the calibration discipline (stock-tree) | **PASS again with main 1.0.7 joined in (PR 4080), at 64f172ef2f: `2026-12-29_1837` (457 s).** **LIVE-PROVEN 2026-12-27**: `2026-12-27_1959` PASS at b5350a6fcc on its first flight, 501 s (multiplayer R7-12). A rival's route between three stations on tilted orbits: the ship starts at the first, docks with the second without a jump, stays in one place with it for 34 minutes, also after a warp, leaves it, and is gone when its run is over | D19 rival-loops, beside-a-rival |
| RACE-51-rivals-base-route | operator by the calibration discipline (stock-tree) | **PASS again with main 1.0.7 joined in (PR 4080), at 64f172ef2f: `2026-12-29_1828` (336 s).** **LIVE-PROVEN 2026-12-28**: `2026-12-28_0031` PASS at 2a70121f53, 351 s (multiplayer R7-12). A rival's route from a station to a base on the ground beside the player's launch pad and back: the ship comes down, docks without a jump or a missing frame, stays, goes up; the base stays | D19 rival-loops, beside-a-rival |
