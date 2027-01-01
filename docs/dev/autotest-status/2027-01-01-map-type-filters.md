# The map's vessel type filters and replays

The filters hid a replay's icon and row, never its lines (todo MAP-FILTER-LEAVES-REPLAY-LINES). MTF-1 reads
the lines themselves in the flight map and the Tracking Station. FW-20's cell `DroneHasNoPresence` also reads
the number on the filter button for unknown objects, which counted the far-watch camera
(MAP-FILTER-SMALL-FAULTS-2027-01-01). Both green on 188bca41aa: MTF-1 `2027-01-01_2007`, FW-20 `2027-01-01_2009`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MTF-1-map-type-filter-hides-replay-lines | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2027-01-01: `2027-01-01_2007` PASS attempt 1** (188bca41aa; `2027-01-01_1952` PASS on 223b37ed39, before its Tracking Station cell also read the CommNet view). With the replay's vessel type off, its orbit line and the lines Parsek draws are off for ten pictures in a row in both scenes; as the flight target the orbit line is back; with the filter back all are back. In the Tracking Station the selected replay's row stays lit when the list is built again | D11 phase-lock, D14 kerbin, mun, sandbox, scene-flight, scene-ts |
