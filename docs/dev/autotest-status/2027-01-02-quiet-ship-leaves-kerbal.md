# EVA-34: a replayed ship stays for as long as a kerbal of the flight is outside on it

For todo QUIET-SHIP-LEAVES-KERBAL, found in the pictures of EVA-33 `2027-01-02_0029`: the cut of a ship's quiet end did not
look at who was still recorded beside it. EVA-34 is that case without a mod. EVA-33 now asks for the ship too (one required
line, two forbidden ones). Neither is flown with the fix yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-34-ship-stays-under-kerbal-outside | operator by the calibration discipline (stock-minimal) | NEVER FLOWN. Valentina climbs out of the orbiting Kerbal X and holds on to its ladder for 45 s, until the flight ends. The commit keeps the ship's quiet end to hers, and 40 s on a Mission Rewatch still has the ship: no ghost of Kerbal X ends between the two marks, and portraits from behind her show it, live and replayed | D5 eva-branch, D14 kerbin, sandbox, scene-flight |
