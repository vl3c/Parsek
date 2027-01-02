# RDK-10: a supply route to a station that is docked to a bigger station

For todo STATION-DOCKED-INTO-A-BIGGER-SHIP. No save had a recorded station docked to a ship that keeps its own id, so the host
is derived: `route-station-big-station` is RDK-1's save with one heavier station more, which drifts onto Station B's free port
by itself (`harness/tools/build_second_station.py`, held by `harness/lib/test_second_station.py`). The lane creates the route,
lets the two dock, saves and loads, and watches the first run dock.

AUTHORED, not flown. Its times, cargo and three of its log patterns are dry-run by
`RouteTimelineLaneTests.AStationOnABiggerStation_TheRunsAreTheSame`, which is red without the fix. Owed: the first flight, which
also shows whether the two ports close at 0.15 m/s as in the four saves built this way before.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RDK-10-route-to-a-station-on-a-bigger-station | operator by the calibration discipline (stock-minimal) | AUTHORED 2027-01-02, never flown. Station B docks to a bigger station that keeps its own id before the first run. Gated: the dock's row (root part 1710013000), `rule=Part` with live vessel 2710534000, the reading Match over a scene change, no hold, the ship at the dock within 10 m of its place, Ore 150 to 105 at Station A and 45 to 90 in Station B's tanks, one run | D10 delivery, resource-cargo, D14 kerbin, sandbox, scene-flight, warp-rails |
