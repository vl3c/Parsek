# FFL-171: a looped flight that docks at two stations and lands comes down on its place

A made-up flight for todo LOOP-HOME-TO-A-DEPOT-NOT-AIMED: from the ground to two stations round Kerbin and down again. The lane loops it for two
launches with the player on the second station: the ship docks there, leaves, circles beside it until its landing place is back and goes down, and
the camera goes with it to the ground. Every place it was drawn at is compared with the calculated flight afterwards. Before the change it landed
350 to 1,200 km beside its place. Flown dry by `ReplayLaneSpecTests`.

First flight, 2026-12-30_1441 at eb8548ec89, 581 s: PARSEK-FAIL (expectation). Both landings were within 5 cm of their place. Red was the dock at
station L on launch 1, 181 m away when the loop's clock got to it: the ship was 14.2 s late there, which is allowed (a late ship flies the end
of its approach into its docked stay, `MissionPeriodicity.LateLimitSecondsFor`; launches and docks are the ones of main), and it was at the port 14 s
later at 0.00 m. The lane asked for less than 100 m, and the dry run wrote the dock of a late ship as if it were at the port already. Both now
hold the ship to its recorded approach at that moment. The comparison of the samples called two things a fault that are none: the last half minute
before the dock, where the ship comes over from its own path to a station turned otherwise than the test project assumes (now `not measured` within
what that can move it), and the map showing
the station alone while the ship is docked there (by design, now accepted).

Second flight, 2026-12-30_1554 at 2a13479cba, 586 s: PASS. Both docks at the place the approach was recorded at (delta 0.00 m), the landings 6 and 2 cm
off. The comparison still called three samples of the last second before the ship is on the station's own frame a fault, by 16 to 32 m: there 1 to 2% of
its own path was left, 26 to 45 m of a way of 2.8 km, which the comparison took for none. One turn of the live station (51 degrees on launch 0, 71 on
launch 1) puts every sample of the last 10 seconds within 0.4 and 5.4 m of where it was drawn, and the way over ends without a step. The row now says how much of
the own path is left (`over`), and a ship nearer to or farther from the station than the two shares can put it is a fault. The samples of this flight then have none.

Since the coast to every later station is aimed (PR #4135, `2026-12-30-followed-stations.md`) the ship of launch 1 is at station L on time, 0.04 m from its place in
the dry flight where it was 181 m away. The lane asks for that. Third flight, 2026-12-30_1817 at a1348902 with that change, 586 s: PASS.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-171-two-stations-then-landing-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-two-stations-ground`) | GREEN (`2026-12-31_0121`, 578 s) on its launches since 2026-12-31, 110764.6 and 129602.5, and (`2026-12-30_1554`) on those before. Docks with the real second station, circles until the landing place is back, lands there; two launches | D9 fast-forward; D11 station-phase-lock |
