# The ground under a landed ship after a far watch round the same body

One new lane, authored 2026-12-27 with the fix of todo FAR-WATCH-HANDBACK-GROUND-TILTED. Its first flight passed
(`2026-12-27_1948`).

It repeats the one watch of lane CLG-2 that ended badly on 2026-12-27: the lander on the Mun follows a
looped ghost in Mun orbit for 220 s and comes back. Both CLG-2 flights had the ship 1.7 m in the ground
(`decision=TooFar`) and thrown up at 25 m/s (`verdict=Moved`), so on the code without the fix three required
patterns are missing and two forbidden ones are there.

The first flight: 224 of 224 kept tiles turned back, `maxTiltDeg=0.5694`; the ship 0.03 m off its rest height
before the placement, then Settled and LANDED with 0.16 m of drift. The line `ground under the ship is not where
it was` did not appear. FW-38 (clamped pad rocket, `2026-12-27_1949`) and FW-30 (`2026-12-27_1951`) passed on the
same build: their hand-backs go through the new check too.

Not covered: a ship whose root part rests under 0.12 m (no committed fixture has one), a ship on the runway, on a building or beside a base, the same watch on Duna or Kerbin, and the
wait at its limit (no flight makes the ground stay wrong; unit tests only).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FW-42-far-watch-ground-kept-on-the-same-body | operator by the calibration discipline (stock-minimal) | **PASS** (`2026-12-27_1948`). After 220 s of a far watch in orbit of the ship's own body the kept ground is turned back, the ship is released at its rest height, stays LANDED and moves under 0.3 m. | D14 mun, scene-flight, sandbox |
