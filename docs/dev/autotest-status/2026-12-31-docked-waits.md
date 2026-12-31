# FFL-180 and FFL-45: a ship to stations round several moons waits docked at each until the next is in place

Authored 2026-12-31 (todo SEVERAL-MOON-STATIONS-DOCKED-WAIT), both flown green the same day. Both on made-up flights in `pad-runway-pair`; steps and lines
are flown with no game in `ReplayLaneSpecTests` (FFL-180) and `RouteTimelineLaneTests` (FFL-45, whose second launch stayed at home before: its
row is in `2026-12-25-moon-stations.md`). Four stations, slow moons, steep and stretched orbits, a start at a Kerbin station, stations that are
lost and an update in mid-run are held by `StationsAtFarMoonsTests` and `ForgedMatrixTests` alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-180-kerbin-laythe-vall-tylo-stations-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-laythe-vall-tylo-stations`) | **Flown green `2026-12-31_0337` (1292 s, second flight).** A looped flight from the pad crosses the edges of Laythe, Vall and Tylo cleanly and docks with the three live stations; it leaves beside the one round Laythe 724,222 s after its dock and beside the one round Vall after 254,408 s. The same ship's next launch, with other waits, does so again; it has two ways in to Laythe 36,640 s apart that are equally soon at Tylo, and the last digits of the gravity choose, so the lane looks for that edge at both times. Ghost samples on. **Red `2026-12-31_0903`** at a3e82303 (1342 s): all docks and edges clean, the second launch numbered 0 where the lane wanted 1, because loading a station had the launches planned again (the lane's COUNT); it takes both numbers now. **Green again `2026-12-31_1059`** at 80735e6a (1267 s, first attempt): Laythe, Vall, Tylo and Tylo on the next launch, each docked at 0.00 m | D9 fast-forward; D11 reaim-lambert, station-phase-lock; D14 jool, kerbin, laythe, tylo, vall, sandbox, scene-flight |
