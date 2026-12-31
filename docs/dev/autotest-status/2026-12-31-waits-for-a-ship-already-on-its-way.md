# The ship that is docked to waits, also when the arriving ship was already on its way

One new lane for the second case of todo DOCKED-TO-SHIP-GONE-AFTER-REWIND: WSH-9's host and docking, with a rewind that lands
inside the arriving ship's flight. The log patterns are WSH-9's flown lines; the line of the strip names the joined flight.
Green on its
first flight (`2026-12-31_0428`, 179 s).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-11-waits-for-a-ship-already-on-its-way | operator by the calibration discipline (stock-minimal, `dkn-drift-dock-lko`) | GREEN `2026-12-31_0428`. After a rewind to a time when the ship that docks and keeps the vessel is already on its way, the ship it docks with is a ghost with icon and orbit line in the Tracking Station until the docking | D5 cross-tree-foreign-dock; D9 rewind-to-launch |
