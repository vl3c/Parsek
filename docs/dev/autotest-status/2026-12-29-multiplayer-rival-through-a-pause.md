# A rival's ship in a pause of its flight that nobody recorded (todo MP-RIVAL-CONTINUATION-COAST)

A flight can be recorded in two pieces with time between them. A rival's ship was gone in that time; now it is drawn as the player's own ghost is. No committed race folder had such a
pause, so no lane ran the new code. `RACE-60` does, on the new folder `rival-pauses` (`RaceFixtureFolders.RivalPauses`):

- a camp 524 m south of the pad stands through a pause of 1000 s, and its next piece takes over;
- a ship 300 m in front of the player's own in orbit flies on through a pause of 600 s. The in-game cell `RaceRivalBeside` watches it over the end of the first piece and over the beginning of the
  next, in every frame. The cell now follows a flight into its next piece, and its report says which one (`next=`).

`Race60LaneLogTests` plays the lane on the disk before a flight. Not seen by it: a pause of a few seconds in the air, and a ship that leaves the reach of its body in a pause.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-60-rival-through-a-pause | operator by the calibration discipline (stock-tree) | **NEVER FLOWN** (multiplayer). A rival's camp and a rival's ship are drawn through a pause that nobody recorded, and the next piece takes over without a gap or a jump | D19 rival-ghosts, beside-a-rival, ingame |
