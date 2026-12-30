# FFL-171: a looped flight that docks at two stations and lands comes down on its place

A made-up flight for todo LOOP-HOME-TO-A-DEPOT-NOT-AIMED: from the ground to two stations round Kerbin and down again. The lane loops it for two
launches with the player on the second station: the ship docks there, leaves, circles beside it until its landing place is back and goes down, and
the camera goes with it to the ground. Every place it was drawn at is compared with the calculated flight afterwards. Before the change it landed
350 to 1,200 km beside its place. Flown dry by `ReplayLaneSpecTests`; not flown in the game yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-171-two-stations-then-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-two-stations-ground`) | **FLIGHT OWED.** Docks with the real second station, circles until the landing place is back, lands there; two launches | D9 fast-forward; D11 station-phase-lock |
