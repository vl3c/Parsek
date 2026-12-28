# FFL-145, FFL-149: supply routes by the loops' rules of 1.0.7

A supply route now makes a big burn far from any planet, counts long waits by the laps that were flown, and a route that 1.0.6 saved
with several ships under way changes over launch by launch (todo ROUTES-KEEP-RULES-OF-1-0-6). FFL-145 flies the burn and docks with the
real station twice. FFL-149 loads a made-up save of 1.0.6 whose route has two ships under way to two Duna bases, the first of them
docked and paid at the first base; both end their runs as they left and the third ship flies by the new rules. The third ship leaves
when it would have left on 1.0.6 too, so what the flight shows is that no dock is lost or paid twice; the changed path is checked by
unit tests (`RouteRules107HandOverTests`). A rewind, an F9 and a pause over the change have unit tests only.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-145-kerbin-past-eve-burn-duna-station-route | operator by the calibration discipline (stock-minimal) | **LIVE-PROVEN 2026-12-28 `2026-12-28_2308`** (00ae4e7a5d, PASS attempt 1). A supply route past Eve with a big burn round the Sun to a Duna station: the burn is part of the path, the ship docks with the real station twice and is paid once each time | D10 delivery, resource-cargo, dispatch-cadence; D11 reaim-lambert, station-phase-lock; D14 kerbin, eve, duna, sandbox, scene-flight, scene-ksc, warp-rails |
| FFL-149-route-of-1-0-6-two-ships-under-way | operator by the calibration discipline (stock-minimal) | **LIVE-PROVEN 2026-12-28 `2026-12-28_2316`** (00ae4e7a5d, PASS attempt 1). A supply route of 1.0.6 with two ships under way to two Duna bases past Ike: each run ends as it left, a dock from before the save is not paid again, the third ship flies by the rules of 1.0.7 | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, duna, sandbox, scene-ksc, warp-rails |
