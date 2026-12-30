# FFL-172: a looped flight that starts docked at one station, goes to a second one and lands

A made-up flight for todo LOOP-TWO-STATIONS-NOT-TIMED: docked at a station 200 km over Kerbin, on to one at 350 km, and down. The lane loops it for two
launches, 10,528 s apart (the time the two stations take to stand the same again), with the player on the second station: the ship docks there, leaves,
circles beside it for 317 and 635 s until its landing place is under it and goes down, and the camera goes with it to the ground. Every place it was
drawn at is compared with the calculated flight afterwards. Before the change the loop was timed to neither station and missed the second one by up
to 1,900 km. Flown green on its first attempt, `2026-12-30_1730` on 3a4f2fa905 (582 s): both docks at the real station
(0.00 and 0.02 m), both landings 0 m beside their place.

The comparison of the samples reads NOT MEASURED, with no fault. The last ship is at most 0.05 m off its place. The first ship is up to 345 m off while it
comes over to the real station, inside a limit of about 620 m there: outside the game nobody knows which way that station is turned, so only the distance to
it says anything. That distance fell as calculated on all 297 frames, and to within 0.9 m once the ship was over on the station's side.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-172-docked-start-second-station-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-stations-ground`) | LIVE-PROVEN `2026-12-30_1730`. Leaves when both stations stand as recorded, docks with the real second one, circles until the landing place is there, lands on it; two launches | D9 fast-forward; D11 station-phase-lock |
