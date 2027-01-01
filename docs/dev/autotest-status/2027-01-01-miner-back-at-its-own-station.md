# MINE-22: a ship that makes fuel on Minmus and brings it back to the station it left

todo MINER-BACK-AT-ITS-STATION-NOT-OFFERED. No committed save has a flight that undocks from a station it has recorded,
lands, mines and docks back, and no seam verb flies a landing ship down and up, so this one is made up
(`minmus-station-fuel-made-on-the-ground-same-station` in `Source/Parsek.Tests/LoopRules/RetouchedFlights.cs`) and cut into
pieces by the product's own commit pass, which is what the fault hung on: neither vessel before the second dock has a run
manifest. MINE-16 starts at a mining site too, but its depot is in no recording of the flight.

`RouteTimelineLaneTests` flies the lane dry. Without the fix `RouteCommand action=create` is refused: the flight has no part
that can be a route. Not covered: the kerbal who goes outside at the mining site (unit tests only) and a dock flown in the game.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-22-fuel-made-on-minmus-for-its-own-station | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-minmus-station-fuel-made-on-the-ground-same-station`; tag `pending-flight`) | **FLOWN GREEN 2027-01-01** (run 2027-01-01_0621, 104 s). A made-up flight from a station round Minmus down to the ground, where a refinery makes fuel, and back to the same station. The player makes the route from the mining site, starts it and waits on the pad. Gates: the route is made, its run goes from the start of the refinery to the second dock, and 10 LiquidFuel arrive in the unloaded station once, at 180115.07 | D10 delivery/resource-cargo/harvest-provenance, D14 kerbin/minmus |
