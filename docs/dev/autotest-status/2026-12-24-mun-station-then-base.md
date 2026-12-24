# FFL-16: a loop from the pad to a station round the Mun and then to a base on its ground

2026-12-24, todo LOOP-DOCK-AT-A-BASE-UNTIMES-THE-FLIGHT. No recording of ours visits both a station and a base; the lane flies the made-up flight `kerbin-ground-mun-station-base`. The loop is timed to the station, the dock at the base leaves that timing alone, and the time docked at the base is played in full. Dry flight: `ReplayLaneSpecTests`. Its first flight is owed on the build that joins the ground bases (PR 3686) with the station loops (PR 3684).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-16-kerbin-ground-mun-station-base | operator (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-ground-mun-station-base`; never flown; tag `pending-flight`; calibration discipline) | **AUTHORED 2026-12-24** (todo LOOP-DOCK-AT-A-BASE-UNTIMES-THE-FLIGHT). A made-up flight from the pad to a station round the Mun and then a base on its ground, looped for four launches: timed to the station, the dock at the base leaves that timing alone, the Mun's edge clean on every launch, with another wait in low orbit each time | D9 fast-forward, D14 kerbin/mun |
