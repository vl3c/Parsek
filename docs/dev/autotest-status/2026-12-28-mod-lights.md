# PP-123: the lights of three light mods on replays

Todo MOD-LIGHTS-ON-REPLAYS. New install `modded-lights` (stock-minimal plus Aviation Lights, Surface Mounted Lights and Engine Lighting Relit) and one lane that holds the ghost's lights against the real parts': every lamp in its flash pattern, five engines while they burn, two decouplers, a recording whose mod is gone, and the frame time of many engine lights. The two batches are predicted 4 / 0 and 1 / 0.

First flight `2026-12-28_2208`, INVALID (parity-state-press). Right: 12 lamps, two decoupler flashes, the removed mod, sweeps `pp123` 11 of 11 and `pp123en` 2 of 2. Two test faults, fixed since: the engine cell let its lone engine fly out of the 350 m physics range, where stock gives no thrust, so the recorder wrote a shutdown and the ghost was dark, and it put the second engine at 210 m, past the 200 m where stock unpacks a craft; two `pp123li` plates stood as far off as their lamps reach (3 and 4 m). So the engine light beside the real one is NOT proven yet. Frame cost of the engine lights: 0.07, 0.73 and 1.46 ms with 1, 3 and 6 replays of nine engines, all 20 m from the camera and 4 m apart, where every light falls on every ship; the cell now also measures them 40 m apart.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-123-mod-lights-beside-real | operator by the calibration discipline (modded-lights, `eva2-lko-crewed`) | **Flown once, INVALID by test faults, to fly again** (todo MOD-LIGHTS-ON-REPLAYS): the `LightMods` cells over real craft beside their ghosts, the `LightModsCost` frame time of 1, 3 and 6 replays of nine burning engines, and three small part parity sweeps | D14 kerbin, sandbox, scene-flight |
