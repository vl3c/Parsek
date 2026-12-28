# PP-108: a look at a Station Science ship is thrown away though its lights switch by themselves

One lane on `modded-parts` (no new pin) for the fix of todo ANIMATED-LIGHT-COUNTS-AS-AN-ACTION. Its save
`eva2-lko-spectrometer` is built from `eva2-lko-crewed`: a Spectrometron on the probe, saved while its lights
come on, which the mod then switches off by itself. Owed: the first flight, then the dwell re-cut from it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-108-lab-lights-visit-discarded | operator by the calibration discipline (modded-parts; tag `never-flown`) | **AUTHORED 2026-12-28, NEVER FLOWN.** Fly from the Tracking Station to a ship whose Spectrometron lights go on and off by themselves, nothing done, exit to the Space Center: both switches are recorded, the no-op check reads them as lights (`lightClips=2`) and the visit is thrown away, 0 recordings | D1 switch-segment, switch-segment-noop-discard; D14 kerbin, sandbox, scene-ts, scene-flight, scene-ksc |
