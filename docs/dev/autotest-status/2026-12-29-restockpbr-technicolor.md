# PP-113 and PP-114: ReStockPBR's parts, painted with Technicolor, beside their replays

Branch `claude/project-thread-37yrd2`, todo TECHNICOLOR-PAINT-ON-REPLAYS. On the new install `modded-pbr`
(modded-restock plus Deferred 1.3.5.0, Shabby 0.4.2, Resurfaced 1.3 with Technicolor and ReStockPBR 0.0.6,
kRPC port base 50900). The sweep skin `skins=painted` now also paints parts with a `ModuleTechnicolor`,
each zone in another pair of strong colours. New fixture `satellite-carrier-painted`
(`harness/tools/build_satellite_carrier_painted.py`): `satellite-carrier-lko` with its Kerbal X painted.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-113-part-parity-technicolor | operator by the calibration discipline (modded-pbr) | NEVER FLOWN (authored 2026-12-29). Every part Technicolor paints in loud colours (`pp113`), ReStockPBR's parts in every variant (`pp113v`), the stock fairings in their config's paint, closed and open (`pp113f`), painted engines and boosters at work (`pp113fx`). Required: a `TechnicolorPaint` line with two zones in the loud colours that reached a mesh, and one fairing panel each for side and cap in the paint of the config; `TechnicolorPaint failed` is forbidden. Instrument gates gate, part verdicts are report-only until read | D14 kerbin, sandbox, scene-flight |
| PP-114-painted-staging-replay | operator by the calibration discipline (modded-pbr) | NEVER FLOWN (authored 2026-12-29). A painted Kerbal X in orbit lets a probe go from a radial decoupler, then parts at a stack decoupler, while it records; its Mission Rewatch with the same three pictures. Required: both presses made a new ship, the saved colours on the ghosts of five kinds of part and the configs' own on an unpainted one, both decouplings played in order | D14 kerbin, sandbox, scene-flight |
