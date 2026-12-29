# PP-142, PP-143, PP-157 and PP-158: parts painted with Textures Unlimited beside their replays

Branch `claude/project-thread-cvvk61`, todo TEXTURES-UNLIMITED-SUPPORT, steps 1 to 3. On the new install
`modded-paint` (modded-restock plus Textures Unlimited 1.6.4.30 and ReStock Recolour 1.00.005, kRPC port
base 50740). A new sweep skin, `skins=painted`, puts every paintable part into its paintable texture set
in magenta, yellow and cyan, so a replay without the set or without the colours cannot match. ReStock
Recolour names panel sets that only a second pack defines, so a committed test folder (`ParsekTestPaint`)
defines them.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-142-part-parity-paint-stowed | operator by the calibration discipline (modded-paint) | Flown once, INVALID (`parity-controls`, 2026-12-29_1446): the wrong-skin control took a tank whose paint hides its variants; 362 of 395 painted cases right, 24 of 24 and 37 of 37 in the other two labels; the fairing bases and sides were plain, fixed since; to be flown again. Every paintable ReStock part in loud colours (`pp142`), the Making History panels, whose skin follows the stock variant, in every variant (`pp142v`), the pods as they come (`pp142d`). Required: a `GhostPaint made` line for a texture switch in the loud colours and one for a variant's set; `GhostPaint failed` is forbidden. Instrument gates gate, part verdicts report-only | D14 kerbin, sandbox, scene-flight |
| PP-143-part-parity-paint-moving | operator by the calibration discipline (modded-paint) | NEVER FLOWN (authored 2026-12-28). The same painted parts deployed, lit and with shrouds thrown (`pp143st`), and with plumes and heat glow (`pp143fx`). Gates as PP-142 | D14 kerbin, sandbox, scene-flight |
| PP-157-part-parity-paint-procedural | operator by the calibration discipline (modded-paint) | NEVER FLOWN (authored 2026-12-28, step 2). Procedural Parts, B9 Procedural Wings and Decoupler Shroud in loud colours (`pp157`), the same and Procedural Fairings in every shape (`pp157s`), stock fairings with a gold test set, closed and open (`pp157f`). Required: a `ProceduralShape built` line with the loud colours for a tank and for a wing; `ProceduralShape failed` and `GhostPaint failed` are forbidden. Gates as PP-142 | D14 kerbin, sandbox, scene-flight |
| PP-158-repaint-in-flight-replay | operator by the calibration discipline (modded-paint) | NEVER FLOWN (authored 2026-12-28, step 3). The Jumping Flea recorded on the pad while its three paintable parts are painted magenta, then yellow, through the mod's own methods (`PartAction button=repaint`: a test batch would put the ship back), one event for each finished repaint also with a dragged slider (`RepaintRecording`), its Mission Rewatch with pictures before, after and in the climb, and repainted ghosts against ghosts built in the paint, material by material, and against the built ones after a restart (`RepaintGhost`). Required: both events of the capsule and both repaints of its ghost in the rewatch, in order; `GhostPaint not repainted` and `GhostPaint failed` are forbidden | D14 kerbin, sandbox, scene-flight |

For PP-157 `modded-paint` also carries `modded-procedural`'s shaping mods, so PP-142's painted selection
holds their parts too from that commit on.
