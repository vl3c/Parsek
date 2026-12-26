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

Third flights: both PASS (FFL-97 2026-12-26_1431, LP-17 2026-12-26_1432), the ship in all three pictures. Two things seen in them:

- LP-17's ship is watched from its recorded place while it is drawn beside the real station 5.7 to 9.7 km away, so the station is
  not there before the dock (todo FAR-WATCH-STATION-UNSEEN-BEFORE-THE-DOCK, fixed); and it jumps 9 km where its recording ends 45 s
  after the undock (todo LOOP-SHIP-JUMPS-ASIDE-AFTER-ITS-UNDOCK, fixed). The lane takes one more picture, 12 s before the first dock.
  Fourth flight PASS (2026-12-26_1531): the station is in that picture, the drone at most 11.5 m from the ship on the three
  approaches (5,796 to 10,485 m before), no jump after the undock. The drone still moves over once at the start of a watch, in the
  frame before the ship is first drawn.
- LSD-25 was red on that build (2026-12-26_1531): its pattern wanted the ship under 10 m from the station up to the end of its
  recording, where it is about 100 m off on its own path now. Pattern and header corrected; its flight is owed.
- FFL-97's waiting ships burn their engine: the made-up flight had no engine entry at all, which the replay takes for a dropped
  booster. `ForgedSave` writes the recorder's own entry for an idle engine now. Its flight is owed.

The other lanes the change touches passed on the same commit: FFL-42 (2026-12-26_1447), TP-4 (2026-12-26_1448), LSD-24
(2026-12-26_1450) and LP-8 (2026-12-26_1510).

`ReplayLaneSpecTests` flies both dry with the drawn-on rows. `AlwaysDrawnTests` reads every flight of the matrices: no ship is
hidden before its launch is over, and past the end of a recording the map uses the orbit the flight view uses.

2026-12-26_1743, LP-17: INVALID. Its watch after the load began 0.34 s after it and was refused (`NOT_WHILE_MOVING_OVER_SURFACE`): most likely the ship on the pad was still settling. The lane now runs 5 s at 1x before that watch.
