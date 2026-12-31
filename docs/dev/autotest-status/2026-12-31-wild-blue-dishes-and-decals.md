# PP-185 and PP-186: Mk-33 with the mod Decals, and Pathfinder's turning dishes

Todo WILD-BLUE-LOOKS-ON-REPLAYS. Decals 0.5.3 joins the install `modded-wildblue` (owner's yes to the download
2026-12-31, on the test copy only), so PP-152 and PP-153 now see Mk-33 with its tile sets and decals too, and
PP-153's `EverySwitchedPartLooksLikeTheRealOne` also switches a decal in flight. Authored and first flown on 2026-12-31.
RealChute's saved size (the same branch) has unit tests; PP-17 on `modded-realchute` is its regression lane.

Both repeats are green on `34e49766cc`. PP-17 (`2026-12-31_1642`): 9 of 9 cases pass. PP-153 (`2026-12-31_1631`): the
four cells pass, the decal's button included; of 114 cases 99 pass, 4 warn, 5 fail and 6 are set-up errors. None is new
against `2026-12-29_1815`: the four window lamps pressed on a folded base, the two-axis panels, the booster's cover, the
crew tower's long clip and the three wheels are the sweep's own or known, SPF-3's panels pass now, and the Corvette's
cover was still wrong although a fix for it was in (todo). With the second fix PP-153 `2026-12-31_1713` (`5b03b8021d`)
has both Corvette cases pass: 101 pass, 3 warn, 4 fail, 6 set-up errors, the other 13 the same cases as before.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-185-mk33-with-decals | operator by the calibration discipline (modded-wildblue) | **LIVE-PROVEN 2026-12-31** (`2026-12-31_1626` PASS attempt 1, 139 s, on `34e49766cc`; `total=2 passed=2`, 25 choices on the parts, none wrong). 61 of 62 cases pass; the one warn, the payload crane (59 px of shape, 180 px of colour), is its servo trolley, which settles a little on the real part, as in PP-154. The pictures were looked at: every decal stands where the real part has it, with its picture. They show the first tile set only; the other sets are compared object by object in the cell. Armed after this flight with the read list `pp185` (no fails). Mk-33's parts and the mod's own decals stowed beside their ghosts, with pictures (label `pp185`, report-only), then the two `WildBlueDecals` cells: every tile set, and a decal hidden and shown with another picture, draws on the ghost what the real part draws | D14 kerbin, sandbox, scene-flight |
| PP-186-pathfinder-dishes-turn | operator by the calibration discipline (modded-wildblue) | **LIVE-PROVEN 2026-12-31** (`2026-12-31_1621` PASS attempt 1, on `34e49766cc`; `total=2 passed=2`). Stock held the unfolding clip in every tick of a set-up part (`held=150 free=0` on both), and the dish was drawn at rest and read so. Free, 107 events for the observatory and 83 for the ground station in 95 s of nearly constant turning. The two `WildBlueDishes` cells: ground station and observatory follow a target in the sky, with two sudden turns, a slow pass and a rest; the ghost of the recorded events points where the real one pointed (12 degrees on the way, 1.5 at rest), also in a recording that starts with the dish turned | D14 kerbin, sandbox, scene-flight |
