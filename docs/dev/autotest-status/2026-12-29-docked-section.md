# FRM-7: "Docked" ends on the map where the joined ships leave

Todo S11-G1, design-mission-profile.md 4.5 and design-map-lines-by-section.md G7. New preset `docked-pair-map` (`SyntheticRecordingTests.DockedPairMapPreset`: FRM-3's Mun flight, docked with a tanker in its second Kerbin parking orbit and never undocked). Its readings are pre-registered by `MissionProfileSectionsMapTests.Frm7Preset_MarkReadings`. Flown green on commit 0936aba8e2 on 2026-12-29. FRM-3, FRM-4 and FRM-5 flew green beside it on the same commit, because the map's stay test now reads a docked stay too, and so did MRW-6 (`2026-12-29_2221`, 174 s), because Mission Rewatch lands by the same sections.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FRM-7-map-docked-pair-leaves | operator by the calibration discipline (stock-minimal, `gloops-airshow`) | **FLOWN GREEN: PASS `2026-12-29_2131`.** In the Tracking Station the docked stay is its own map group, from the dock to the transfer burn (`group=Docked groupStart=2731.2 groupEnd=3811.2`), drawn as its full ellipse although it is stored for 1,074 s of a 1,958 s orbit; on the burn the map draws the transfer to the Mun | D14 kerbin, sandbox, scene-ts |
