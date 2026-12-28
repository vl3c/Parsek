# PP-134: replays on the map beside a mod that lowers and removes ships

Space Weather and Atmospheric Orbital Decay took a replay's marker for a ship (todo ORBIT-DECAY-MODS-MOVE-REPLAYS).
The lane runs in `modded-terrain`, the smallest modded install, which carries the mod's 3.1.0 release since today
(compared with its source, pinned). Lanes BPQ-1 and BPQ-2 share that install and stay on the airless Mun, where the
mod does nothing.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-134-orbit-decay-mod-leaves-replays-alone | operator by the calibration discipline (modded-terrain; tag `never-flown`) | **NOT FLOWN YET.** One marker in flight map, Tracking Station (twice) and flight again, one removed with each scene; in-game `OrbitMods`: 200 outside `Vessel.Die` calls refused and Parsek's own removal works, the mod's decay leaves a marker's orbit alone with a control that lowers it. Batch line pinned with `passed=[1-9][0-9]*` until the first flight | D6 ghost-map-presence; D14 kerbin, sandbox, scene-flight, scene-map, scene-ts |
