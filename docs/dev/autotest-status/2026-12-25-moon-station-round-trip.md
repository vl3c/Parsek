# FFL-101: a looped flight from a Mun station to a Kerbin station and back

Authored 2026-12-25 (todo MOON-TURN, the line on a flight from a station round a moon to its planet's station and back). A
made-up flight on `pad-runway-pair`, looped, two launches 6.4 days apart. Steps and lines are flown with no game in
`ReplayLaneSpecTests`. Not flown yet. The supply route of the same flight, and both from Minmus, are held by
`ForgedMatrixTests` alone; other shapes and moons by `MoonRoundTripTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-101-mun-station-kerbin-station-and-back-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-mun-station-kerbin-station-and-back`) | **AUTHORED 2026-12-25, first flight owed** (todo MOON-TURN). A looped ship leaves the live station round the Mun, docks with the live one round Kerbin, crosses the edge of the Mun cleanly both ways and docks with the first station again, on two launches | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, mun, sandbox, scene-flight |
