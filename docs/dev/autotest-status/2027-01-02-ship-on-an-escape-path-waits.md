# WSH-17: a ship that left the Sun for good waits in sight

Todo ESCAPE-END-SHIP-NOT-SHOWN-WHILE-IT-WAITS. WSH-4's story and host with an open orbit around the Sun,
plus a visit to the Tracking Station during the wait. The orbit comes from a new seam op,
`CheatTeleport op=escape-direct` (`TestCommandCheatTeleportTests`, `CheatTeleportSourceSyncTests`).
The decisions are unit-tested in `EscapeEndWaitsTests`. The second fix of the branch, todo
MAP-STAND-IN-NAMED-AFTER-THE-LAST-FLIGHT, has unit tests only (`ChainMapStandInBeforeVesselBornTests`):
it needs a ship that nothing else draws.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-17-ship-on-its-way-out-of-the-sun-waits | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | PASS 2027-01-02 on `0af957ab86` (run `2027-01-01_2344`), first flight. A relay probe on an open path around the Sun, terminated later, flies on along that path after a rewind in flight, on the map and in the Tracking Station, and keeps its signal node, until it was terminated | D6 basic-playback, commnet-relay; D9 rewind-to-launch |
