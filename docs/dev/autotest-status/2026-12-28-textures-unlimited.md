# PP-142 and PP-143: parts painted with Textures Unlimited beside their replays

Branch `claude/project-thread-cvvk61`, todo TEXTURES-UNLIMITED-SUPPORT, step 1. On the new install
`modded-paint` (modded-restock plus Textures Unlimited 1.6.4.30 and ReStock Recolour 1.00.005, kRPC port
base 50740). A new sweep skin, `skins=painted`, puts every paintable part into its paintable texture set
in magenta, yellow and cyan, so a replay without the set or without the colours cannot match. ReStock
Recolour names panel sets that only a second pack defines, so a committed test folder (`ParsekTestPaint`)
defines them. Not flown yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-142-part-parity-paint-stowed | operator by the calibration discipline (modded-paint) | NEVER FLOWN (authored 2026-12-28). Every paintable ReStock part in loud colours (`pp142`), the Making History panels, whose skin follows the stock variant, in every variant (`pp142v`), the pods as they come (`pp142d`). Required: a `GhostPaint made` line for a texture switch in the loud colours and one for a variant's set; `GhostPaint failed` is forbidden. Instrument gates gate, part verdicts report-only | D14 kerbin, sandbox, scene-flight |
| PP-143-part-parity-paint-moving | operator by the calibration discipline (modded-paint) | NEVER FLOWN (authored 2026-12-28). The same painted parts deployed, lit and with shrouds thrown (`pp143st`), and with plumes and heat glow (`pp143fx`). Gates as PP-142 | D14 kerbin, sandbox, scene-flight |
