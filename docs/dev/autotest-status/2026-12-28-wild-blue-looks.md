# PP-152 to PP-155: the parts of MOLE, Pathfinder and Mk-33 beside their replays, and a modded drill put back

Todos WILD-BLUE-LOOKS-ON-REPLAYS and RENAMED-DRILL-STOPS-AFTER-A-REPLAY. Mk-33 1.3.2 joins the installs
`modded-wildblue` (with MOLE 1.31.2 and Pathfinder 1.45.1) and `modded-lights` (where no Wild Blue plugin is).
PP-152 and PP-153 are PP-124's and PP-125's shape over the three packs. PP-153 ends with the in-game category
`WildBlueParts`: every part with variants, logo panels, a workshop, a mirrored panel, a lamp, a brake light or
a smoke pipe is spawned, a ghost of it compared, its button pressed and the ghost compared again. PP-154 does
the same for Mk-33 alone. PP-155 is MINE-7 on `modded-wildblue`, whose drills carry the mod's renamed
harvester. Authored on 2026-12-28.

**The mods' scenario modules must be in the save.** `WBIOmniStorage.GetModuleCost` reads
`WBIOmniScenario.Instance` without a null check, and stock's `ProtoPartSnapshot` asks for that cost, so a ship
with such a tank cannot be saved while the module is missing. A real game always has it: stock's load from the
main menu and F9, and Parsek's rewind and Re-Fly, add the modules a save lacks. The seam's `LoadGame` straight
into flight does not (known-gate 6), so every lane on these mods goes through the Space Center first, as KER-2,
PP-133 and TRJ-1 do.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-152-part-parity-wild-blue-stowed | operator by the calibration discipline (modded-wildblue) | **LIVE-PROVEN 2026-12-29** (`2026-12-29_1609` PASS attempt 1, 261 s, on `aa45ee0939`). Every part of MOLE, Pathfinder and Mk-33 in every skin beside its ghost: 242 of 254 cases pass, 3 warn, 9 fail. (The first flight, before the detour through the Space Center, had no snapshot of 35 parts.) One fail was ours, the white wall of the MOBL (fixed since, todo). Five are two-axis solar panels, whose real one turns to the Sun at once while this sweep takes a still picture of the ghost; PP-153 measures them turning. Three are the skins of the retired Bigby Fairing, which stock itself draws without its texture (todo) | D14 kerbin, sandbox, scene-flight |
| PP-153-part-parity-wild-blue-states | operator by the calibration discipline (modded-wildblue) | Authored 2026-12-28, flown twice (2026-12-29_1549 on `f80a62f7ed` and 2026-12-29_1650 on `4786fa95a4`, both PARSEK-FAIL(results)), third flight owed. The same parts deployed, open or lit, then the four `WildBlueParts` cells (`total=4 passed=4`). Two cells and most of the 32 fails had the missing scenario module (below); two looks faults were ours (Spyglass windows, Corvette covers, todo). Read as the sweep's own, not a fault: seven bases did not unfold for want of 200 Equipment, which the sweep now waives; a two-axis panel's first joint has no clip and is "already deployed"; the window lamps of DocSciLab, Casa, Chuckwagon and Hacienda are pressed while the base is folded, when the mod has the module switched off and no player can; the solid booster on a stack has thrown its cover before the press; the crew tower's clip takes 70 s of a 55 s wait. Second flight: three of the four cells pass, and the 28 differences of `EverySwitchedPartLooksLikeTheRealOne` were the cell's own: it spawned the real parts without MODULE nodes, so `WBIMeshHelper` and `WBIMeshToggle` never had their OnLoad and did not answer their button, while the sweep, which writes the nodes, found the same parts equal. The cell writes them now and names a part that does not answer | D14 kerbin, sandbox, scene-flight |
| PP-154-part-parity-mk33-alone | operator by the calibration discipline (modded-lights) | **LIVE-PROVEN 2026-12-29** (`2026-12-29_1438` PASS attempt 1, 261 s). Mk-33 without the Wild Blue plugins, stowed (43 of 44 pass, 1 warn: 98 px of colour on the payload crane) and in its states (18 of 22 pass), then its landing and brake lights (`total=4 passed=2 skipped=2`). The three warns are the wheels' suspension, which is not replayed: the hanging bogie of the main gear stands level. The one error is the sweep's 55 s wait against the crew tower's 70 s clip, no fault of the replay | D14 kerbin, sandbox, scene-flight |
| PP-155-modded-drill-put-back-mines-on | operator by the calibration discipline (modded-wildblue) | **LIVE-PROVEN 2026-12-29** (`2026-12-29_1606` PASS attempt 1, 205 s, on `aa45ee0939`). A mining rover with Wild Blue's renamed drills, put back after its recording, digs on | D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-flight, warp-rails |
