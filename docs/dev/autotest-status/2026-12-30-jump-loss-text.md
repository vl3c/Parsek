# H89 and H90: a jump without a question names the ships it will lose

Branch `agent/project-thread-v4mzr6`, todo DESIGN-REVIEW-2026-12-23, flight recorder design 14.5 and 14.6. Each cell puts a real
probe over the Mun that falls onto it within half a minute, reads the text the player reads, and then presses the jump:
`[JumpLossTest] cell=` carries what was judged. Not covered live: the pointer over the button (a source gate).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| H89-jump-loss-spawn-control | operator by the calibration discipline (stock-minimal, `gloops-airshow` + `spawn-control-target`, UI Scale 1.5) | GREEN 2026-12-30 (`2026-12-30_2146`, 56 s, first flight). The hover of Real Spawn Control's Warp names a probe that hits the Mun before the jump ends, says nothing of it while an alarm ends the jump first, and the Warp then loses that probe | D13 real-spawn-control, D14 kerbin, sandbox, scene-flight |
| H90-jump-loss-tracking-station | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` + `leaves-departure`, UI Scale 2) | GREEN 2026-12-30 (`2026-12-30_2147`, 47 s, first flight; popup 180 x 139). The popup of a selected replay names a probe that hits the Mun before the spawn, its text fits the popup and the popup the screen, and Warp to Spawn then loses that probe | D14 kerbin, sandbox |
