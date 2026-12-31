# PP-185 and PP-186: Mk-33 with the mod Decals, and Pathfinder's turning dishes

Todo WILD-BLUE-LOOKS-ON-REPLAYS. Decals 0.5.3 joins the install `modded-wildblue` (owner's yes to the download
2026-12-31, on the test copy only), so PP-152 and PP-153 now see Mk-33 with its tile sets and decals too, and
PP-153's `EverySwitchedPartLooksLikeTheRealOne` also switches a decal in flight. Authored on 2026-12-31, not flown yet.
RealChute's saved size (the same branch) has unit tests; PP-17 on `modded-realchute` is its regression lane.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-185-mk33-with-decals | operator by the calibration discipline (modded-wildblue) | **NOT FLOWN YET.** Mk-33's parts and the mod's own decals stowed beside their ghosts, with pictures (label `pp185`, report-only), then the two `WildBlueDecals` cells: every tile set, and a decal hidden and shown with another picture, draws on the ghost what the real part draws | D14 kerbin, sandbox, scene-flight |
| PP-186-pathfinder-dishes-turn | operator by the calibration discipline (modded-wildblue) | **NOT FLOWN YET.** The two `WildBlueDishes` cells: ground station and observatory follow a target in the sky, with two sudden turns, a slow pass and a rest; the ghost of the recorded events points where the real one pointed (12 degrees on the way, 1.5 at rest), also in a recording that starts with the dish turned | D14 kerbin, sandbox, scene-flight |
