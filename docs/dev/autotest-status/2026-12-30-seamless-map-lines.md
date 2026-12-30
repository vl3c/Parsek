# SML-6: the lines of the replays go off while Seamless flies the camera out of the Tracking Station

Todo SEAMLESS-REPLAY-LINES-STAY-ON. Install `modded-seamless`. A looped Mun mission is on the Tracking Station's map with
both kinds of line, a path Parsek draws itself and the replay's own orbit line; then the click on Fly. The lane reads
the lines themselves in every picture of the mod's camera flight, and needs the mod's own log line that it holds the load.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SML-6-seamless-hides-replay-lines | operator by the calibration discipline (modded-seamless, `mun-orbit-recorded`; authored 2026-12-30, tag `pending-flight`) | Parsek's flight path and the replay's orbit line and icon are on before the click, off in every picture of the camera flight, and the flight starts | D11 phase-lock; D14 kerbin, mun, sandbox, scene-flight, scene-ksc, scene-ts |
