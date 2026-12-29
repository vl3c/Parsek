# PP-134: replays on the map beside a mod that lowers and removes ships

Space Weather and Atmospheric Orbital Decay took a replay's marker for a ship (todo ORBIT-DECAY-MODS-MOVE-REPLAYS).
The lane runs in `modded-terrain`, the smallest modded install, which carries the mod's 3.1.0 release since today
(compared with its source, pinned). Lanes BPQ-1 and BPQ-2 share that install and stay on the airless Mun, where the
mod does nothing.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-134-orbit-decay-mod-leaves-replays-alone | operator by the calibration discipline (modded-terrain; tag `flown`) | **GREEN** `2026-12-28_2322` (a6a8c296f0), first attempt. The flight before it, `2026-12-28_2247` (e985971a33), was red on one required line alone, both in-game tests passed: a flight ended for the Space Center removes its markers as `scene-change-SPACECENTER`, 0.2 s before the `scene-cleanup` the lane named. The same log showed every refused caller named Assembly-CSharp; fixed, and the green flight names `caller=Parsek`. One marker in flight map, Tracking Station (twice) and flight again, one removed with each scene; in-game `OrbitMods`: 200 outside `Vessel.Die` calls refused and Parsek's own removal works, the mod's decay leaves a marker's orbit alone with a control that lowers it (700,000 m stays, against 697,876 m for the control). 200 refused calls took 0.37 ms (numbers from the first flight) | D6 ghost-map-presence; D14 kerbin, sandbox, scene-flight, scene-map, scene-ts |
