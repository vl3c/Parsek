# SML-6: the lines of the replays go off while Seamless flies the camera out of the Tracking Station

Todo SEAMLESS-REPLAY-LINES-STAY-ON. Install `modded-seamless`. A looped Mun mission is on the Tracking Station's map with
both kinds of line, a path Parsek draws itself and the replay's own orbit line. The lane leaves it twice: back to the
Space Center, where the orbit line stays to the end, and by a click on Fly, before which Parsek removes the replays' map
vessels, so that only its own paths are left. It reads the lines themselves in every picture of the mod's camera flights.

Its first flight (`2026-12-30_2129`, 013edfbf, 138 s) was red by a fault of the lane: it asked for the orbit line on the
Fly. All its other patterns matched (`legs=1`, `stockStillShown=0`). SML-1 was green on the same commit (`_2134`, 121 s).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SML-6-seamless-hides-replay-lines | operator by the calibration discipline (modded-seamless, `mun-orbit-recorded`; authored 2026-12-30, tag `pending-flight`) | Parsek's flight path and the replay's orbit line and icon are on in the Tracking Station and off in every picture of the camera flight out of it, to the Space Center and to a ship | D11 phase-lock; D14 kerbin, mun, sandbox, scene-flight, scene-ksc, scene-ts |
