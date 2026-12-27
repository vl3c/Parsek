# The ground under a landed ship after a far watch round the same body

One new lane, authored 2026-12-27 with the fix of todo FAR-WATCH-HANDBACK-GROUND-TILTED. It is not flown yet.

It repeats the one watch of lane CLG-2 that ended badly on 2026-12-27: the lander on the Mun follows a
looped ghost in Mun orbit for 220 s and comes back. Both CLG-2 flights had the ship 1.7 m in the ground
(`decision=TooFar`) and thrown up at 25 m/s (`verdict=Moved`), so on the code without the fix three required
patterns are missing and two forbidden ones are there.

To read on the first flight: `maxTiltDeg` (0.57 expected), `quads` and `turned`, and whether the line
`ground under the ship is not where it was` appears at all (it should not).

Not covered: a ship on the runway, on a building or beside a base, the same watch on Duna or Kerbin, and the
wait at its limit (no flight makes the ground stay wrong; unit tests only).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FW-42-far-watch-ground-kept-on-the-same-body | operator by the calibration discipline (stock-minimal; about 3 min expected) | **NOT FLOWN.** After 220 s of a far watch in orbit of the ship's own body the kept ground is turned back, the ship is released at its rest height, stays LANDED and moves under 0.3 m. | D14 mun, scene-flight, sandbox |
