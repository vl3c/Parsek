# LSD-25: the Tracking Station shows a looped ship at the live station it docks with and leaves

2026-12-24, todo MARKER-BESIDE-A-STATION-THAT-MOVED: **LSD-25 authored, never flown.** Host and seconds are LSD-24's (`minmus-station-recorded`), watched from the Tracking Station, which draws no ship: line, icon and marker come from the path `BesideStationPaths` puts beside the live station. Flown with no game (`MarkerMatrixTests.Lane_Lsd25_SeesThePathBesideTheStation`) the path stands 7 to 3 m from the station before the dock and 3 to 4 m after the undock. That dry run found the ship 1 km off in its first instants after the undock, because its first sample lies 0.02 s before its section; fixed before the first flight. `mapRenderTracing` is on and no anomaly is allowed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LSD-25-looped-ship-beside-station-on-map | operator by the calibration discipline (stock-minimal, `minmus-station-recorded`; tag `pending-flight`) | **AUTHORED 2026-12-24, NEVER FLOWN** (todo MARKER-BESIDE-A-STATION-THAT-MOVED). A looped ship at its live station in the Tracking Station: `map path beside the station` for the approach and for the ship that leaves, each under 10 m from the station | D14 minmus, sandbox, scene-ts |
