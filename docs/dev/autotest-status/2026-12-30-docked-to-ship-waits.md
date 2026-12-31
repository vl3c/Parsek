# The ship that is docked to waits until the docking, also when the arriving ship keeps the vessel

One new lane for todo DOCKED-TO-SHIP-GONE-AFTER-REWIND. It is the other half of WSH-5: there the ship that is docked to
keeps the vessel, here the arriving one does, on the same host with the two roles changed. DKN-8 flew this docking on this
host before and threw it away; WSH-9 commits it and rewinds to the arriving ship's launch.

The log patterns were compared with sample lines written from the C# format strings, not with a flown log.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-9-docked-to-ship-waits-for-the-bigger-one | operator by the calibration discipline (stock-minimal, `dkn-drift-dock-lko`) | NOT FLOWN YET. After a rewind to the launch of the ship that docks and keeps the vessel, the ship it docks with is a ghost with icon and orbit line until the docking, on the flight map and in the Tracking Station; then the joined ship comes back once | D5 cross-tree-foreign-dock; D9 rewind-to-launch |
