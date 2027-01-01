# PP-190 to PP-193: Sunk Works Maritime on replays

Todo SUNK-WORKS-MARITIME. New install `modded-sunkworks` (stock-minimal plus Sunk Works Maritime 1.4.4 with its own
WildBlueCore 1.7.1, kRPC port base 50920); its first provision downloads about 50 MB. New host `psub-sunkworks`,
SUB-1's submarine with two parts of the mod, built by `harness/tools/build_psub_sunkworks.py`. New in-game categories
`SunkWorksParts` and `SunkWorksDiver` (`SunkWorksGhostTests`). The part verdicts are report-only.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-190-part-parity-sunkworks-stowed | operator by the calibration discipline (modded-sunkworks) | NEVER FLOWN. Every part of the mod and its WildBlueCore stowed, in every skin, beside its ghost in LKO | D14 kerbin / sandbox / scene-flight |
| PP-191-part-parity-sunkworks-states | operator by the calibration discipline (modded-sunkworks) | NEVER FLOWN. Every part that opens, deploys or lights, in its end state beside its ghosts in LKO; then beside real parts the hull's colours, the bubble against the mod's own mesh, reverse thrust, the ballast vent and the thruster's screw | D14 kerbin / sandbox / scene-flight |
| PP-192-sunkworks-divers-gear | operator by the calibration discipline (modded-sunkworks) | Red on its first flight (2027-01-01_2225, commit 4f6b85f5): the builder looked for the bones inside the body model, and the skeleton stands beside it, so no piece was drawn; fixed, to be flown again. A kerbal on EVA given each piece of diving gear, without and with a jetpack: on the ghost every piece hangs on its bone at its place and the same stock packs show | D14 kerbin / sandbox / scene-flight |
| PP-193-sunkworks-submarine-dive | operator by the calibration discipline (modded-sunkworks) | NEVER FLOWN. SUB-1's dive with two parts of the mod aboard: the reversed jet and the ballast vent recorded at sea, the real sub back at its recorded depth after a rewind | D1 commit-revert-merge, D4 surface-mobile, D6 basic-playback, D9 rewind-to-launch, D14 kerbin / warp-1x / scene-flight / scene-ksc / sandbox |
