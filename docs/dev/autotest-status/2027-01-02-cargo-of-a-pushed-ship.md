# The cargo of a supply ship whose station was pushed while it is on its way (2027-01-02)

Todo LOOP-MISSES-A-STATION-PUSHED-WHILE-ON-ITS-WAY, its point (1). A ship under way flew on as it left, but its cargo was handed
over when a ship of the new launches would have docked. Now it is handed over when the ship docks.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-208-cargo-of-a-supply-ship-whose-station-was-pushed | operator by the calibration discipline (stock-minimal, `pad-runway-pair`, preset `forged-kerbin-dres-station-tilted-dres-station`) | NEW, green on its first flight, `2027-01-02_0341` (186 s). Flown dry by `RouteTimelineLaneTests`, and red there on main: the second station's tank reads 670 at the push, 31 minutes before the dock. | D10 delivery / resource-cargo / dispatch-cadence; D14 dres |

Flown again with it, green: FFL-206 `2027-01-02_0345` (a push that moves no dock) and FFL-42 `2027-01-02_0350`, which now takes every
number a loop can count its launches by after a station was loaded.
