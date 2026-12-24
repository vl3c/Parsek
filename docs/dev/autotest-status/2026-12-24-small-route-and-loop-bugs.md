# DKN-7: the undock of a pair nobody flies

Authored 2026-12-24, never flown (branch `agent/project-thread-43jrfa`, PR 3685, todo ROUTE-BACKGROUND-UNDOCK-NOT-READ). It records the tug of DKN-2's save into its dock, switches to the third ship and undocks the pair beside it: the background recorder must write an `Undock` and close the cargo window. It has no headless check. IR-19 (a route round Minmus whose station moves after the first delivery) was written beside it and taken out before any flight: since PR 3677 that route keeps its launch list through the move, so it no longer shows ROUTE-DENSER-LAUNCH-LIST-OWES-OLD-LAUNCHES, which stays with its unit tests.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| DKN-7-undock-of-a-pair-nobody-flies | operator (stock-minimal, `dkn-drift-dock-lko`) | **AUTHORED 2026-12-24, NEVER FLOWN** (todo ROUTE-BACKGROUND-UNDOCK-NOT-READ). A recorded tug drifts onto a station, the player switches to a third ship 100 m away and the pair is undocked while nobody flies it: the background recorder must write type `Undock` with its port and close the dock's cargo window. Count 4 to 6 until the first green flight | D5 bg-recording, cross-tree-foreign-dock, undock-split; D14 kerbin, sandbox, scene-flight, scene-ksc, warp-1x |
