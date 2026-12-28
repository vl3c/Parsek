# MRW-32: stock's own gauges show the watched ship in a Mission Rewatch

Todo WATCH-ALTIMETER-READS-THE-CAMERA, found in KER-3's pad picture. The lane rewatches CAM-2's launch with no mod
and gates one log line that holds the number on stock's altimeter and the camera's own height: 74.6 m against about
84.8 m on the pad, and both the same in the climb. Two pictures. Not covered: a ship in the last 20 m of a landing
and a landed ship under high warp (unit tests).

FW-22 (a coast past a recording's end) and MRW-22 (a placed part at rest, reached with `]`) gate the same line
each; both are flown green before and owe one flight with the new pattern.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-32-rewatch-gauges-read-the-ship | operator by the calibration discipline (stock-minimal, `b1-pad-craft`) | **NEVER FLOWN.** A Mission Rewatch of a recorded launch: altimeter, vertical speed and navball speed on the pad in the countdown and in the climb | D14 kerbin, sandbox, scene-flight |
