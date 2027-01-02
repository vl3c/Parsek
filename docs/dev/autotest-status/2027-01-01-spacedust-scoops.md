# MINE-25: gas from SpaceDust's scoop, delivered by a supply route

Todo SPACEDUST-SCOOPS-NO-ROUTE. SpaceDustNext (commit `17050f0`, configs only) joins the install `modded-nertea`,
provisioned for that flight; the part sweeps PP-53 to PP-56 see no new part from it.
Its first flight, `2027-01-01_2139` (and its second try), was INVALID: the lane went from the main menu straight
into flight, where SpaceDust cannot read its map of gases (`Critical error loading SpaceDustResource`), so the scoop
found nothing. It now goes through the Space Center first, as a player does, and is green: `2027-01-01_2217`, 266 s. Its patterns and the fixture's geometry are checked in
`harness/lib/test_scoop_rover_depot.py`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-25-scooped-gas-depot-route | operator by the calibration discipline (modded-nertea, `scoop-rover-depot`) | **FLOWN GREEN `2027-01-01_2217`** (f4ba9d7d): 110.2 nitrogen and 24.0 oxygen gathered in 43 s and handed over, the one run delivered 110.2 and 23.9, both tanks at 400 of 400 after the jump. A rover takes nitrogen and oxygen out of Kerbin's air with SpaceDust's atmosphere processor, docks to a depot, hands both over and undocks. The flight is offered as a supply route from the place where the gas was gathered, its one run delivers both gases, and the scoop, switched on again, fills both tanks of the rover over the time jump that run is waited for with | D5 cross-tree-foreign-dock, undock-split; D6 time-jump; D7 dock-undock; D10 harvest-provenance, dock-producer, delivery, resource-cargo; D14 kerbin, sandbox, scene-flight |
