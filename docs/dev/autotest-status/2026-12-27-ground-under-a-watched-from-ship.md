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

The second round (`2026-12-27_2048`, PASS): 224 of 224 tiles, `maxTiltDeg=0.5691`, 0.03 m off, 0.15 m of drift.

Low root parts (todos FAR-WATCH-HANDBACK-LOW-SHIP-LOCKED and FAR-WATCH-REFUSED-BESIDE-A-BUILT-ON-PORT) are flown by
two local lanes on a private save, on a copy of the owner's install; no committed fixture has such a ship:

- `2026-12-27_2201`, a one-part ship on Kerbin whose root rests at 0.013 m, PASS: six hand-backs, 0.70 to 0.79 m too
  high, each put down and Settled with at most 0.08 m of drift. Kept tiles turned back by up to 10.7 degrees.
- `2026-12-27_2212`, a probe on the Mun whose root rests at 0.100 m, PASS: the watch is accepted beside a rover with
  a built-on port; three hand-backs, 0.18 m too high, put down with 0.00 m of drift.

Both flew before the last change to how the wait counts. The Kerbin lane flew again with it (`2026-12-27_2226`, PASS):
six hand-backs, each put down at `stillTicks=75 thereTicks=76` and Settled with at most 0.06 m of drift.

Not covered: a ship on the runway, on a building or beside a base, the same watch on Duna, and the wait at its limit
(no flight makes the ground stay wrong; unit tests only).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FW-42-far-watch-ground-kept-on-the-same-body | operator by the calibration discipline (stock-minimal) | **PASS** (`2026-12-27_1948`, `2026-12-27_2048`). After 220 s of a far watch in orbit of the ship's own body the kept ground is turned back, the ship is released at its rest height, stays LANDED and moves under 0.3 m. | D14 mun, scene-flight, sandbox |
