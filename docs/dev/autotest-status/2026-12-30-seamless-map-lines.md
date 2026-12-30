# SML-6: the lines of the replays go off while Seamless flies the camera out of the Tracking Station

Todo SEAMLESS-REPLAY-LINES-STAY-ON. Install `modded-seamless`. A looped Mun mission is on the Tracking Station's map with
both kinds of line, a path Parsek draws itself and the replay's own orbit line. The lane leaves it twice: back to the
Space Center, where the orbit line stays to the end, and by a click on Fly. There Parsek removes the replays' map vessels
before the save, and whether they are made again during the camera flight is a matter of timing, so only Parsek's own
paths are required. It reads the lines themselves in every picture of the mod's camera flights.

Two flights (`2026-12-30_2129` at 013edfbf, `_2138` at 0d2f7639b8) were red by a fault of the lane: it asked for the
orbit line on the Fly. All other patterns matched. SML-1, flown again with the change, is green (`2026-12-30_2146`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SML-6-seamless-hides-replay-lines | operator by the calibration discipline (modded-seamless, `mun-orbit-recorded`; LIVE-PROVEN 2026-12-30, `2026-12-30_2149` PASS, 165 s; tag `flown`) | Parsek's flight path and the replay's orbit line and icon are on in the Tracking Station and off in every picture of the camera flight out of it, to the Space Center and to a ship | D11 phase-lock; D14 kerbin, mun, sandbox, scene-flight, scene-ksc, scene-ts |
