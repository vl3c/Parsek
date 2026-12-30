# FFL-172: a looped flight that starts docked at one station, goes to a second one and lands

A made-up flight for todo LOOP-TWO-STATIONS-NOT-TIMED: docked at a station 200 km over Kerbin, on to one at 350 km, and down. The lane loops it for two
launches, 10,528 s apart (the time the two stations take to stand the same again), with the player on the second station: the ship docks there, leaves,
circles beside it for 317 and 635 s until its landing place is under it and goes down, and the camera goes with it to the ground. Every place it was
drawn at is compared with the calculated flight afterwards. Before the change the loop was timed to neither station and missed the second one by up
to 1,900 km. Flown dry by `ReplayLaneSpecTests`; not flown in the game yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-172-docked-start-second-station-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-stations-ground`) | Not flown yet. Leaves when both stations stand as recorded, docks with the real second one, circles until the landing place is there, lands on it; two launches | D9 fast-forward; D11 station-phase-lock |
