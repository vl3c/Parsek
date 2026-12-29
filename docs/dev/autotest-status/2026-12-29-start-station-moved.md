# FFL-159: the station a supply ship left is moved while it is on its way to another planet

A supply ship between two planets is now drawn as it left when the station it came from is moved behind it (todo
ROUTE-SHIP-MOVES-WITH-A-PUSHED-PLANET-STATION). Its steps are flown with no game by `RouteTimelineLaneTests`, which also holds its log
patterns to the lines the code writes. How far the ship stands from its path is held by unit tests
(`TourStationTests.AStationLeftForAnotherPlanet_TakesNoShipAlong`). The two cargo fixes of the same branch have unit tests and the
existing route lanes: FFL-34 (delivery between stations of two planets) and FFL-92 (a route past several planets, whose launches are
searched).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-159-start-station-moved-behind-the-ship-route | operator by the calibration discipline (stock-minimal) | **GREEN on its first flight 2026-12-29 (`2026-12-29_1635`, 272 s).** A supply route from a Kerbin station to a Duna station: the start station is moved 60 degrees on after the undock, the ship flies on as it left, docks with the real station at the same instant and is paid once | D10 delivery, resource-cargo; D11 reaim-lambert; D14 kerbin, duna, sandbox, scene-flight, scene-ksc, warp-rails |
