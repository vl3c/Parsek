# PP-98 and PP-99: Physics Range Extender while recording and in a far watch

Todo PHYSICS-RANGE-EXTENDER-SUPPORT. New install `modded-range` (stock-minimal plus Physics Range Extender
1.22.0 with its default 100 km, kRPC port base 50560). The release zip was downloaded on 2026-12-28 and hashes
to CKAN's digest; its DLL is the one in the mod's repository, byte for byte.

Both lanes were written on 2026-12-28 and are NOT YET FLOWN. After the first flights: pin the batch line of
PP-98 whole, close the count window of PP-99, and read the frame time with the far ship loaded.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-98-range-extender-focus-is-no-switch | operator by the calibration discipline (modded-range) | **NOT YET FLOWN.** The mod's focus jump to a landed ship 9 km away: the flown ship's recording runs on as the same recording, the far ship's own recording stays on the ground | D14 kerbin, sandbox, scene-flight |
| PP-99-range-extender-off-in-far-watch | operator by the calibration discipline (modded-range) | **NOT YET FLOWN.** The mod's long range goes off for a far watch and comes back after it, with the far ship and the focus | D14 kerbin, sandbox, scene-flight |
