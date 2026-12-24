# A loop or route docks with a station round a moon of another planet

LP-17 (todo REAIM-LANDING-ARRIVAL-TURN), written, not green yet: three launches of DSI-2's recording, the edges of Kerbin and Duna, and the docked ship within 100 m of the real station, where it was 183 to 380 km beside it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LP-17-ike-station-three-launches | operator by the calibration discipline (stock-minimal, `ike-station-recorded`; NOT GREEN YET; tag `pending-flight`) | **AUTHORED 2026-12-24; first flight `2026-12-24_2218` INVALID at the first dock (the far watch refuses SetSetting; launch 0's edges clean), lane corrected. Second flight `2026-12-24_2245` PARSEK-FAIL(anomaly): every edge clean on the three launches (gaps 11.9 to 42.6 km), but the docked ship's whole orbit showed for 3 to 4 frames at two docks (todo MAP-LINE-FLASH-AT-A-DOCK, fixed); re-flight owed.** The recorded flight from Kerbin past a depot round Duna to a station round Ike, looped for three launches: the edges of Kerbin and Duna clean, and at each dock the ship drawn within 100 m of the real station (`[GhostNearVessel]`). | D9 fast-forward; D11 reaim-lambert, arrival-hold; D14 kerbin, duna, ike, scene-flight, sandbox |
