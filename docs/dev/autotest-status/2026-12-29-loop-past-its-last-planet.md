# FFL-151: a looped ship flies on round the Sun after it left its last planet

The recording of the flight ends on the way out of Moho. Until this branch the looped ship stood still from the edge of Moho's
space on (todo LOOP-SHIP-STANDS-PAST-LAST-PLANET). The lane follows it over that edge and looks again 100,000 s later, on two
launches running. Since the same day the predicted orbit is longer than from one launch to the next, so launch 0's ship is
still there as launch 1 leaves Moho, and the lane follows it until then (todo LOOP-OLDER-LAUNCH-ON-NEWER-ORBIT). Its first flight that way, `2026-12-29_0709`, was
PARSEK-FAIL: the camera of the followed older ship went to a place of the newer launch; fixed in the same branch. At 100,000x
the camera reads up to 34,725 km from the ghost: the one physics tick design-far-watch.md 16.2 allows for, at 17.4 km/s. Its place on every frame is compared offline by `harness/tools/compare_ghost_samples.py`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-151-kerbin-past-eve-out-of-moho-loop | operator by the calibration discipline (stock-minimal) | PASS `2026-12-29_0744`, 431 s (before that `2026-12-29_0327`, 329 s, without the older ship): the ship of launch 0 is followed on its own orbit until launch 1 is at Moho, where both orbits of the leg are kept; the ship crosses out of Moho's space with a gap of 0 m on both launches and is still followed 100,000 s later. A looped ship on the predicted ending of its recording: over the edge of the last planet's space and on round the Sun, two launches | D9 fast-forward, D11 reaim-lambert, D14 kerbin, eve, moho, scene-flight, sandbox |
