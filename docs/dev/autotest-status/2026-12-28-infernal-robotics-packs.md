# Two lanes for the arm packs of Infernal Robotics Next, authored, never flown

Todo INFERNAL-ROBOTICS-CONNECTION-PACKS. The `modded-parts` install gains IR-Canadarm 1.0.3 and IR-Kinematics 1.0.307 (both pinned from their GitHub releases). The three `InfernalArms` cells drive the mod through its own public menu methods. PP-47 and PP-48 fly on the same install and should be flown again with these two, because the install changed and the rig helper of the KAS cells was split.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-100-part-parity-canadarm-stowed | operator by the calibration discipline (modded-parts) | **AUTHORED 2026-12-28, NEVER FLOWN.** The Canadarm and ConnectionSystem parts beside their ghosts, as they stand on the pad. | D14 kerbin, sandbox, scene-flight |
| PP-101-part-parity-canadarm-states | operator by the calibration discipline (modded-parts) | **AUTHORED 2026-12-28, NEVER FLOWN, interim `passed=` pin.** The same parts in the states the player can put them in, then the `InfernalArms` cells: a latching end docks another ship and undocks it, an arm docked at both ends lets go of one and stays on the replay, a servo in rotor mode turns like its ghost. | D14 kerbin, sandbox, scene-flight |
