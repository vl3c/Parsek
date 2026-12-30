# FW-44 act 3: a ship that waits for its next flight is there in a scene that begins during the wait

Branch `claude/project-thread-2bqhkc`, todo WAITING-SHIP-GONE-AFTER-A-SCENE-CHANGE. No new lane: FW-44 already has the two
flights and the second rover beside them, so it saves in the wait during act 1 and loads that save as its act 3. No ghost
of the first flight reaches its end there. Required: the wait starts, the model is built near the player, the census draws
the rover at UT 7x to 8x and the second flight takes over. **LIVE-PROVEN 2026-12-29: `2026-12-29_1853` PASS**, 257 s wall
(build of a4be6199de), and FW-43 green again on the same build (`2026-12-29_1857`, 294 s). Its row is in
`2026-12-29-landed-ship-with-no-mark.md`.

Not covered by a lane: the same wait in orbit, and a model unloaded by distance (unit tests).
