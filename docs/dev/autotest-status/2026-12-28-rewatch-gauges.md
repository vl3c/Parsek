# MRW-32: stock's own gauges show the watched ship in a Mission Rewatch

Todo WATCH-ALTIMETER-READS-THE-CAMERA, found in KER-3's pad picture. The lane rewatches CAM-2's launch with no mod
and gates one log line that holds the number on stock's altimeter and the camera's own height: 74.6 m against about
84.8 m on the pad, and both the same in the climb. Two pictures. Not covered: a ship in the last 20 m of a landing
and a landed ship under high warp (unit tests).

FW-22 (a coast past a recording's end) and MRW-22 (a placed part at rest, reached with `]`) gate the same line
each: `2026-12-28_2240` and `2026-12-28_2245` PASS at the first attempt with the new pattern.

The first gauge line of a rewatch still prints the navball speed of the frame before it, 2214.7 m/s, which is the
drone's on its parking orbit. The player does not see it: the entry curtain lifts only after the drone's first
follow write and the pad framing (`FarWatchController.UpdateRewatchFollowingEntry`), and the gauges have the ship
from that write on. In MRW-32 the line is logged 0.27 s before the curtain lifts, in MRW-22 0.28 s.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-32-rewatch-gauges-read-the-ship | operator by the calibration discipline (stock-minimal, `b1-pad-craft`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_2237` PASS attempt 1** (157 s): altimeter 74.5 m on the pad (camera 84.8), speed 0.0; in the climb 595.8 m and 249.9 m/s. A Mission Rewatch of a recorded launch: altimeter, vertical speed and navball speed on the pad in the countdown and in the climb | D14 kerbin, sandbox, scene-flight |
