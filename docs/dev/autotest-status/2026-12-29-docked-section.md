# FRM-7: "Docked" ends on the map where the joined ships leave

Todo S11-G1, design-mission-profile.md 4.5 and design-map-lines-by-section.md G7. New preset `docked-pair-map` (`SyntheticRecordingTests.DockedPairMapPreset`: FRM-3's Mun flight, docked with a tanker in its second Kerbin parking orbit and never undocked). Its readings are pre-registered by `MissionProfileSectionsMapTests.Frm7Preset_MarkReadings`. Never flown; FRM-3, FRM-4 and FRM-5 are owed a flight beside it, because the map's stay test now reads a docked stay too.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FRM-7-map-docked-pair-leaves | operator by the calibration discipline (stock-minimal, `gloops-airshow`) | **AUTHORED 2026-12-29, NEVER FLOWN.** In the Tracking Station the docked stay is its own map group, from the dock to the transfer burn (`group=Docked groupStart=2731.2 groupEnd=3811.2`), drawn as its full ellipse although it is stored for 1,074 s of a 1,958 s orbit; on the burn the map draws the transfer to the Mun | D14 kerbin, sandbox, scene-ts |
