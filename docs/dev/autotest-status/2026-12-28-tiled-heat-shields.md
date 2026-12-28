# PP-139 and PP-140: heat shield tiles on replays

Branch `claude/project-thread-bmx38i`, todo TILED-HEAT-SHIELDS. Both lanes run the new in-game category
`TiledShields` in flight and again at the Space Center, once on an install without Textures Unlimited and
once with it, because the mod picks its shader by what is installed. Both installs now pin Procedural
Tiled Heatshield 2.0.0: one provisioned before that needs it again. Never flown; owed: the first flights,
the tallies pinned whole after them, the frame cost read off the `tiles measured:` line, and
`flight_efficiency.py`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-139-tiled-heat-shields | operator by the calibration discipline (modded-procedural, `eva2-lko-crewed`) | AUTHORED 2026-12-28, first flight owed. A real ship with tiles on a tank, a bay with doors and a fin with a flap beside its replay: the same tiles on the same pieces, no placeholder box, the same picture; tiles open with doors, leave with a dropped stage, glow and darken in reentry and are clean when the replay starts over; five replays share one set, cost measured; a replay at the Space Center has them too; nothing is left behind | D14 kerbin, sandbox, scene-flight, scene-ksc |
| PP-140-tiled-heat-shields-textures-unlimited | operator by the calibration discipline (modded-usi, `eva2-lko-crewed`) | AUTHORED 2026-12-28, first flight owed. The same with Textures Unlimited installed, whose shader the mod then draws with | D14 kerbin, sandbox, scene-flight, scene-ksc |
