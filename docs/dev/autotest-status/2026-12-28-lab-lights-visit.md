# PP-108: a look at a Station Science ship is thrown away though its lights switch by themselves

One lane on `modded-parts` (no new pin) for the fix of todo ANIMATED-LIGHT-COUNTS-AS-AN-ACTION. Its save
`eva2-lko-spectrometer` is built from `eva2-lko-crewed`: a Spectrometron on the probe, saved while its lights
come on, which the mod then switches off by itself. Green on its first flight; the visit lasts 34 s past the
second switch, kept as margin.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-108-lab-lights-visit-discarded | operator by the calibration discipline (modded-parts; tag `flown`) | **CHECKS MORE SINCE 2026-12-31, RE-FLOWN PASS `2026-12-31_1525`** (`2026-12-31-idle-base-visits.md`). **LIVE-PROVEN 2026-12-28** (`2026-12-28_1822`, PASS attempt 1, 149 s, at 7ce21bf8). Fly from the Tracking Station to a ship whose Spectrometron lights go on and off by themselves, nothing done, exit to the Space Center: both switches are recorded, the no-op check reads them as lights (`lightClips=2`) and the visit is thrown away, 0 recordings | D1 switch-segment, switch-segment-noop-discard; D14 kerbin, sandbox, scene-ts, scene-flight, scene-ksc |
