# FFL-94: a flight past a moon to a station round its planet

Todo FLYBY-SEAM-CENSUS-MISSES-JUMPS, `docs/parsek-missions-design.md` 7.5, "Past a moon to a station round its planet". A made-up
flight, flown with no game first: every edge, both docks and every log pattern (`ReplayLaneSpecTests`). Then flown green.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-94-kerbin-past-tylo-jool-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-past-tylo-jool-station`; tag `flown`) | **FLOWN GREEN `2026-12-25_1347` PASS** (384 s, c0201e8cd4; eight edge crossings, all clean, largest gap 95.9 km at Kerbin's edge, 0.0011 of its sphere). Loops a made-up flight from the pad past Tylo to a station round Jool for two launches: no step at the edges of Kerbin, Jool and Tylo, and the dock with the real station under 100 m each time. | D9 fast-forward; D11 reaim-lambert, arrival-hold, station-phase-lock; D14 kerbin, jool, tylo, scene-flight, sandbox |
