# EVA-34: a replayed ship stays for as long as a kerbal of the flight is outside on it

For todo QUIET-SHIP-LEAVES-KERBAL, found in the pictures of EVA-33 `2027-01-02_0029`: the cut of a ship's quiet end did not
look at who was still beside it. EVA-34 is that case without a mod.

First flights with the fix, both on b7847bc4, both PARSEK-FAIL on the line `quiet end of 'Kerbal X' ... kept`, with the ship in
every picture: EVA-34 `2027-01-02_0110` and EVA-33 `2027-01-02_0116`. No cut was due in either (`terminal-mismatch`): a ship is cut
only when it ends on a recorded orbit, which it has only from time on rails. EVA-34 now commits while time warp runs, so the cut is
always due; EVA-33 passes on each end.

EVA-34 `2027-01-02_0156` on e8d7b3a5 reached the rule: the ship was cut at UT 461.3, the end of the kerbal's recording, and not at
about 434. PARSEK-FAIL on the lane's patterns, which asked for an uncut ship; both lanes now take `cut later` at her own end too.

**EVA-34 `2027-01-02_0213` on c8df2322: PASS.** Cut at UT 461.3 instead of 433.9, with the ship in every picture.

**EVA-33 `2027-01-02_0224` on c8df2322: PASS.** Cut at UT 491.1 instead of 433.9; the ship is under her on the replay to the jump.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-34-ship-stays-under-kerbal-outside | operator by the calibration discipline (stock-minimal) | PASS `2027-01-02_0213` (c8df2322). Valentina climbs out of the orbiting Kerbal X, lets go, floats beside it for 32 s, fires her jetpack once, and the flight ends in time warp. The commit keeps the ship's quiet end until hers, and 25 s on a Mission Rewatch still has the ship: no ghost of Kerbal X ends between the two marks, and portraits from behind her show it, live and replayed | D5 eva-branch, D14 kerbin, sandbox, scene-flight |
