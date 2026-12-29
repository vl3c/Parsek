# A replayed ship where it is on the map: a burn on a tour, a sparse track, a ship docked by another mission

New lane CI-16 for a ship whose next flight only the ghost chain knows (todo MAP-VESSEL-STAYS-WHEN-ONLY-A-GHOST-CHAIN-HOLDS-THE-END).
FFL-31 got two stops, over the burn into the orbit of Eve and the one out of the orbit of Duna, and requires `basis=flown` there;
FFL-33 forbids the burn of the pass that is left out (todo MAP-BURN-LINE-BESIDE-THE-SHIP-ON-A-TOUR). All three are owed a flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CI-16-depot-docked-by-another-mission | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` + preset `depot-docked-elsewhere`) | **AUTHORED 2026-12-29, NOT FLOWN.** The depot's icon in the Tracking Station and on the flight map stays until the docking recorded in another mission and goes with it; `DepotDockedElsewhereTests` runs the patterns over the shipped code | D14 scene-ts, scene-map |
