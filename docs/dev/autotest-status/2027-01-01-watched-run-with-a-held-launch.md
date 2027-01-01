# RVR-38: a watched supply run fills its station, and the next launch is held

Todo WATCH-CUT-AT-A-HELD-LAUNCH. Written 2027-01-01, not flown. `WatchedRunFillsItsStationLaneTests` runs the lane's steps without the game: the real route tick, loop units and watch decisions, and every watch and launch pattern of the lane against the lines they write. It is red when the ended run is not kept. What only the game shows: the camera at the dock, the count on the screen, and that the three rovers settle and the tanks read as staged.

FW-14 and FW-45 now also ask for a watch that read no jump of the ship it follows (`followJumps=0`), and FW-14 forbids the jump line as FW-45 did (todo FAR-WATCH-DRONE-OFF-AT-WARP). Both are owed a flight with that.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RVR-38-watched-run-fills-its-station | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`, RVR-24's trimmed relay; authored, not flown) | A back-to-back route is watched to its dock at 5x. Its own delivery fills the station (300 to 400 LiquidFuel), so the next launch, due in the same frame, is held. Required: no mission copy in flight (`waitingForLaunch=1`), `ended run kept for the watch`, the warp down to 1x, "Watch ending" from 5 to 1 (`start reason=loop-ended`), then `ended run let go ... because the watch left it`, and the two tanks. Forbidden: `left the loop unit`. Expected about 90 s. | D14 `sandbox`, `scene-flight` (boot facts; nothing claimed before the first flight) |
