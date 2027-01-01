# RDK-8: a ship left docked and undocked in a later visit is a supply route

Todo ROUTE-SAVED-WHILE-DOCKED. Seam only, on RDK-7's host, whose third Kerbal X was saved while docked to
the Station. The headless twin over the same save bytes is `RouteSavedWhileDockedFixtureTests`. RDK-7's
first undock meets the same saved dock and now closes it too; its checks start at the redock and hold.
The other half of the change (the route offer stays when another piece of the flight is flown afterwards,
todo ROUTE-OFFER-GONE-AFTER-ANOTHER-PIECE) has unit tests only, `RouteSourcePathTests`. Flown green
2027-01-01.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RDK-8-undock-of-a-dock-saved-while-docked | operator by the calibration discipline (stock-minimal, `bdock-second-dock-recorded`; tag `flown`) | **FLOWN GREEN 2027-01-01** (run 2027-01-01_0602, 57 s; commit 7495d961). The save is loaded on the docked pair, 10 LiquidFuel go to the Station, the pair undocks, the flight is committed and made a route. Gates: the undock completes a copy of the saved dock's window on the recording it ended, the flight is eligible and the route has one stop at the Station. Since 2027-01-01 it also gates the main window's route offer: one `Logistics` button before the commit, `Open Logistics` and `Dismiss` in its place after it: **FLOWN GREEN 2027-01-01** (run 2027-01-01_1722, 61 s, commit e022f281) | D10 resource-cargo; D14 kerbin, sandbox, scene-flight |
