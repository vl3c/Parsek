# FFL-101: a looped flight from a Mun station to a Kerbin station and back

Authored 2026-12-25 (todo MOON-TURN, the line on a flight from a station round a moon to its planet's station and back). A
made-up flight on `pad-runway-pair`, looped, two launches 6.4 days apart. Steps and lines are flown with no game in
`ReplayLaneSpecTests`. The supply route of the same flight, and both from Minmus, are held by
`ForgedMatrixTests` alone; other shapes and moons by `MoonRoundTripTests`.

First flight `2026-12-25_2204`: red, the dock at the Kerbin station exact. Two causes, both fixed:
- The made-up flight came out 670 s apart on Windows and mono: the cheapest times of its way back stand on the edge of there
  being no way. That way now has set times (`Stop.On`), and `ForgedFlightSteadyTests` forges every flight the lanes fly with a
  rounding error on it.
- A real fault: no map icon for 35 s before the edge of the Mun (todo MAP-ICON-MISSING-ON-A-COAST-AFTER-SAMPLES,
  `StateVectorGhostCoastTests`).

Second flight `2026-12-25_2252` (1f586dda): green in 498 s, both launches with every dock at 0.00 m. The map ghost went over to
its coast ("goes over to its coast", at the Mun) and no icon was refused.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-101-mun-station-kerbin-station-and-back-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-mun-station-kerbin-station-and-back`) | **AUTHORED 2026-12-25, GREEN 2026-12-25 (`2026-12-25_2252`, second flight)** (todo MOON-TURN). A looped ship leaves the live station round the Mun, docks with the live one round Kerbin, crosses the edge of the Mun cleanly both ways and docks with the first station again, on two launches | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, mun, sandbox, scene-flight |
