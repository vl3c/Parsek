# FFL-180 and FFL-45: a ship to stations round several moons waits docked at each until the next is in place

Authored 2026-12-31 (todo SEVERAL-MOON-STATIONS-DOCKED-WAIT), not flown yet. Both on made-up flights in `pad-runway-pair`; steps and lines
are flown with no game in `ReplayLaneSpecTests` (FFL-180) and `RouteTimelineLaneTests` (FFL-45, whose second launch stayed at home before: its
row is in `2026-12-25-moon-stations.md`). Four stations, slow moons, steep and stretched orbits, a start at a Kerbin station, stations that are
lost and an update in mid-run are held by `StationsAtFarMoonsTests` and `ForgedMatrixTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-180-kerbin-laythe-vall-tylo-stations-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-laythe-vall-tylo-stations`) | **Not flown yet.** A looped flight from the pad crosses the edges of Jool, Laythe, Vall and Tylo cleanly and docks with the three live stations; it leaves beside the one round Laythe 394,127 s after its dock and beside the one round Vall after 142,043 s. The same ship's next launch, with other waits, does so again. Ghost samples on | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 jool, kerbin, laythe, tylo, vall, sandbox, scene-flight |
