# The modded part picture lanes again: a plume of an engine that is off is no difference

The owed lanes flew on main e18ebcd85b. PASS on 2026-12-28: AST-4 (`_1111`, second attempt), BOAT-1 (`_1117`),
PP-9 (`_1117`), PP-10 (`_1107`), MC-2, MC-3, MC-6 (`_1111`), PP-11 (`_1113`) and PP-15 (`_1115`).
PP-4 (`_1124`) was red: since ghosts carry Waterfall plume meshes (PR 3487) every engine that is off counted as a
renderer the ghost hides, and its plume framed the picture (todo PART-PICTURES-OFF-ENGINE-PLUMES). The judge and the
framing know such a mesh now. On a05bde74ec: PP-4 `2026-12-28_1221` PASS, PP-2 `2026-12-28_1233` PASS, PP-8 `2026-12-28_1251` PASS (151 pass / 7 warn / 6 fail of 164, controls ok).
Both gates note accepted entries that match nothing any more (14 and 13), left as they are. S1.9: `2026-12-28-s19-spawn-hold.md`.
