# FFL-63 and FFL-64: supply routes between a station round Kerbin and one round the Mun, both ways

Authored 2026-12-24 (todo MOON-TURN, plan `plan-route-catch-up-hop.md` section 11). Made-up
flights on `pad-runway-pair`, both stations in the save. FFL-63 leaves the Kerbin station, waits 542 and
1083 s in its low orbit and docks at the Mun station at 160396.8 and 191866.7; FFL-64 goes home on a coast 290
and 580 s longer and docks at 274874.6 and 413632.3. The ends of the waits and the place where the path goes
over from one turn to the other are flown at 1x on the map. Steps and lines are flown with no game in
`RouteTimelineLaneTests`. FFL-63 is LIVE-PROVEN (`2026-12-24_2357`, 469 s, at `cb949aa09`). FFL-64's first
flight (`2026-12-25_0005`) was red on the map check itself; on the corrected check it is LIVE-PROVEN
(`2026-12-25_0115`, 672 s, at `84bee4157`).

Since 2026-12-26 FFL-63's first ship leaves one lap of the station earlier (the place to aim its coast is no longer
picked by the last digits, `2026-12-25-two-stations-on-the-way.md`): launch 131306.1, wait 487 s, a coast 873 s
shorter, dock 157249.8; the second is as before. LIVE-PROVEN
with these numbers 2026-12-26_0215 (499 s, at `181aaf5de4`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-63-forged-kerbin-station-mun-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-station-mun-station`; tag `flown`) | **LIVE-PROVEN `2026-12-24_2357` PASS** at `cb949aa09`, 469 s (todo MOON-TURN). A made-up supply route from a station round Kerbin to one round the Mun: the ship seen leaving, both ends of its wait in the low orbit at 1x on the map, two docks at the live station, 10 LiquidFuel each | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, mun, sandbox, scene-flight, warp-rails |
| FFL-64-forged-mun-station-kerbin-station-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-mun-station-kerbin-station`; tag `flown`) | **LIVE-PROVEN `2026-12-25_0115` PASS** at `84bee4157`, 672 s (todo MOON-TURN); its first flight was red on the map check, since corrected. The way home of FFL-63 as a route of its own: no low orbit, so the coast is flown longer, its changes at 1x on the map, two docks at the live Kerbin station, 10 LiquidFuel each. Timed again 2026-12-25 (todo MOON-TO-PLANET-STATION-ONCE-A-LAP: launches at 174917.1 and 209534.0): **LIVE-PROVEN `2026-12-26_0507` PASS** on those times, 687 s, at 27b3e4ef | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, mun, sandbox, scene-flight, warp-rails |
