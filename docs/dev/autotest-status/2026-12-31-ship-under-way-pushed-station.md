# FFL-182 and FFL-183: a ship is on its way when the player pushes its station, and the game is saved and loaded

The ship of a loop or of a supply route stays where it is drawn, finishes its run, and the launches after it are timed by the station as it orbits
now (todo SHIP-UNDER-WAY-STEPS-WHEN-ITS-STATION-IS-PUSHED, `docs/dev/route-and-loop-rules.md`, "The limit"). The steps of both lanes are flown with no
game by `ReplayLaneSpecTests` and `RouteTimelineLaneTests`, which also hold their log patterns to the lines the code writes; both dry flights now
save and load the runs under way. Every kind of flight is held by `PushedStationTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-182-loop-ship-under-way-when-its-station-is-pushed | operator by the calibration discipline (stock-minimal) | Green, `2026-12-31_0344` (247 s, bd0a1790) and, with PR 4166 in, `2026-12-31_0411` (238 s, 12ae335c). Before it, `2026-12-31_0223` was INVALID before the push (a jump of the clock broke the wheels of the rover on the pad, todo JUMP-BREAKS-ROVER-WHEELS; it warps to its launch now) and `2026-12-31_0252` at the undock, where the far watch ended by itself (on main too, todo FAR-WATCH-ENDS-AT-A-GHOST-STATIONS-UNDOCK; the watch goes on past the undock since, that flight is owed). A looped flight from the pad to a Mun station that is pushed and tilted by 3.6 m/s while the ship is half way: no icon jumps, a save and a load keep the run, the ship docks at its own time under a far watch, the next launch is timed by the pushed station | D9 fast-forward; D11 zero-drift-schedule; D14 kerbin, sandbox, scene-flight, warp-rails |
| FFL-183-supply-ship-under-way-when-its-station-is-pushed | operator by the calibration discipline (stock-minimal) | Green on its first flight, `2026-12-31_0234` (185 s, DLL of c68b72cd). The same flight as a supply route, pushed by about 4.6 m/s: after a save and a load the ship docks at its own time and delivers once, the route is not held and goes on by the pushed station | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, sandbox, scene-flight, warp-rails |

Flown again for the same change, both green on c68b72cd: FFL-165 (`2026-12-31_0237`, 419 s; again at bd0a1790 with PR 4172 in, `2026-12-31_0348`, 417 s) and FFL-159 (`2026-12-31_0247`, 281 s). FFL-187 (circles from beside its station) is green with this change too: `2026-12-31_0405`, 385 s, 12ae335c.
