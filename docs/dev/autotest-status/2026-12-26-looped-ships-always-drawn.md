# Looped and route ships are always drawn: two lanes read the stretches nobody recorded

Todo LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS. No new lane; two older ones got checks on launch 0, their flights are owed:

- LP-17-ike-station-three-launches: a far watch stays with the ship through 188 s nobody recorded and goes on to its next recording.
- FFL-97-four-probes-jool-moons-loop: the same for the Vall probe on its way to Jool, and at the end of the launch the Laythe
  probe and the carrier are still there while the last probe flies.

FFL-97's first flight (2026-12-26_1329) found a gap no dry run saw: after a time jump into such a stretch the flight view never
built the ship's ghost, because its chain of recordings was over. Fixed; `AMemberDrawnPastItsRecording_BuildsItsFirstGhostThere`.
LP-17's (2026-12-26_1330) passed, but its picture showed only stars: the far watch kept a wrong first speed
(todo FAR-WATCH-KEEPS-A-WRONG-SPEED, fixed). Both lanes forbid ten follow jumps in one watch now, and fly again.

Second flights: LP-17 PASS (2026-12-26_1352), its first picture with the ship too far off to see (todo
FAR-WATCH-STARTS-ZOOMED-OUT-AFTER-THE-MAP, fixed; the lane forbids it). FFL-97 PARSEK-FAIL(anomaly) (2026-12-26_1351): the watch
stopped at a recording's end, and the map check compared a ghost nothing drew (todo FAR-WATCH-STUCK-AT-A-LOOPED-PIECE-END, both
fixed). Its two pictures of waiting ships now wait ten seconds for the camera; the lane forbids the drone on a recorded end orbit.

`ReplayLaneSpecTests` flies both dry with the drawn-on rows. `AlwaysDrawnTests` reads every flight of the matrices: no ship is
hidden before its launch is over, and past the end of a recording the map uses the orbit the flight view uses.
