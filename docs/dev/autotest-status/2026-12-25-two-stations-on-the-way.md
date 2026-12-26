# FFL-102: a looped flight by two stations round Kerbin to one round the Mun

Authored 2026-12-25 (todo MOON-TURN, the line on two stations round the planet on the way to its moon). A made-up flight on
`pad-runway-pair`, looped, two launches 2.1 days apart. Steps and lines are flown with no game in `ReplayLaneSpecTests`. First flight
2026-12-26_0050: red, with all five docks within 0.01 m of the live stations and launch 1's edge clean. On launch 0 the game had
planned a shorter wait than the dry run (a pick by rounding noise, fixed in `MoonBends`), so the lane jumped over the edge of the
Mun. The dry run now reads no edge a jump leaves over 600 s behind. The lane's times are those of the game's plan, which both
make now. LIVE-PROVEN 2026-12-26_0205 (599 s, at `181aaf5de4`): docks within 0.01 m, both edges clean (1 m and 0 m), every time
as in the dry run. FFL-101 (0206) and FFL-93 (0214) are green on the same commit. The supply route of the same flight, and both ways without the start on the ground, are held by `ForgedMatrixTests`
alone; other shapes and moons by `TwoStationsOnTheWayTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-102-kerbin-two-stations-mun-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-two-stations-mun-station`; tag `flown`) | **LIVE-PROVEN `2026-12-26_0205` PASS** at `181aaf5de4`, 599 s (todo MOON-TURN). A looped ship docks with the live station 150 km over Kerbin and then with the live one at 300 km, on two launches with waits of different length between them, waits beside the higher one, crosses the edge of the Mun cleanly and docks with the live station there | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, mun, sandbox, scene-flight |
