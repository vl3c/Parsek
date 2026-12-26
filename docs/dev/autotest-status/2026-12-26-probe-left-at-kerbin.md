# FFL-123: a looped flight to Duna that leaves a probe in orbit round Kerbin

Todo LOOP-PROBE-LEFT-AT-KERBIN-STOPS-THE-TURNS. The flight's own probe was read as a station, so the loop left
Kerbin the recorded way and jumped by the size of Kerbin's sphere at its edge. The lane flies the made-up flight
`kerbin-probe-duna-orbit` for two launches: beside the ship as the probe leaves it, then over the edges of Kerbin
and Duna at 1x. Flown dry by `ReplayLaneSpecTests`; its first flight is owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-123-kerbin-probe-duna-orbit-loop | operator by the calibration discipline (stock-minimal) | **NOT FLOWN YET.** A loop that lets a probe of its own go in the parking orbit: the way out is turned to each window (`ground launch turn ELIGIBLE (Kerbin)`, no `reason=launch-station`), no step at Kerbin's nor Duna's edge, no camera jump as the probe parts | D9 fast-forward, D11 reaim-lambert, D14 kerbin, duna, scene-flight, sandbox |
