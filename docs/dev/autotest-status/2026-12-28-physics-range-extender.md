# PP-98 and PP-99: Physics Range Extender while recording and in a far watch

Todo PHYSICS-RANGE-EXTENDER-SUPPORT. New install `modded-range` (stock-minimal plus Physics Range Extender
1.22.0 with its default 100 km, kRPC port base 50560). The release zip was downloaded on 2026-12-28 and hashes
to CKAN's digest; its DLL is the one in the mod's repository, byte for byte.

PP-98 was green on its first flight. It measured 6.34 ms a frame with one ship loaded and 6.36 ms with the far
booster loaded too (means; the second cell read 6.36 and 6.39 ms). PP-99's first flight (`2026-12-28_1817`) was
INVALID, a fault of the lane: the looped ship flew 5 km from the player's, and a far watch hands back at once
within 150 km. It now watches a ship at the Mun, and was green on its first flight there.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-98-range-extender-focus-is-no-switch | operator by the calibration discipline (modded-range) | **GREEN** 2026-12-28 (`2026-12-28_1815`, 134 s). The mod's focus jump to a landed ship 9 km away: the flown ship's recording runs on as the same recording, the far ship's own recording stays on the ground | D14 kerbin, sandbox, scene-flight |
| PP-99-range-extender-off-in-far-watch | operator by the calibration discipline (modded-range) | **GREEN** 2026-12-28 (`2026-12-28_2101`, 211 s; the watch followed the replay at the Mun for 30 s, `maxGhostDevM=0.2` over 1,766 samples). The mod's long range goes off for a far watch and comes back after it, with the far ship and the focus | D14 kerbin, mun, sandbox, scene-flight |
