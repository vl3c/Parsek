# A rival's ship in a pause of its flight that nobody recorded (todo MP-RIVAL-CONTINUATION-COAST)

One flight can have a second or two that nobody recorded, where its recording is cut into pieces. A rival's ship was gone in that time; now it is drawn as the player's own ghost is. No committed
race folder had such a pause, so no lane ran the new code. `RACE-60` does, on the new folder `rival-pauses` (`RaceFixtureFolders.RivalPauses`), with pauses as long as two in flown saves:

- a camp 524 m south of the pad stands through 1.76 s, and its next piece takes over;
- a ship 300 m in front of the player's own in orbit flies on through 1.34 s, and its next piece takes over.

The in-game cell `RaceRivalBeside` watches each from half a minute before the pause to a second after it, in every frame. The cell now follows a flight into its next piece, and its report says which one (`next=`).
The first pieces do not say how they ended: with an ending they would be shared as ships left behind and drawn without the new code. `Race60LaneLogTests` plays the lane on the disk before a flight and checks that too.

Not seen by it: the map, a pause in the air, a longer pause, and a ship that leaves the reach of its body in a pause.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-60-rival-through-a-pause | operator by the calibration discipline (stock-tree) | **PASS again with main 1.0.7 joined in (PR 4080), at 64f172ef2f: `2026-12-29_1833` (255 s).** **LIVE-PROVEN, GREEN ON ITS THIRD FLIGHT** `2026-12-29_1428` on 43f14ed504 (multiplayer): the camp 0.00 m over 2248 frames, the tug 0.00 m over 2137, none blank, both next pieces took over. `2026-12-29_0446`: the camp held still and no frame was blank, but the tug was 21.59 m off for one frame as its next piece took over (todo SEAM-FIRST-FRAME-HELD-BACK, fixed). `2026-12-29_0640`: both held still, jump 0.00 m, no blank frame; red because the lane listed the camp's next piece right after the batch, which ends with the save from before the pause (a step was missing, added). What it shows: a rival's camp and a rival's ship are drawn through a pause of a second or two that nobody recorded, and the next piece takes over without a gap or a jump | D19 rival-ghosts, beside-a-rival, ingame |
