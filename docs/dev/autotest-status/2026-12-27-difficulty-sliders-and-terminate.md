# Career: the difficulty sliders across every way back in time, and a ship terminated in the Tracking Station

Five new lanes, authored 2026-12-27 from a reading of the code; each row says whether it has flown. All run on
`cs-career-mun4` in the stock-tree instance and end with the career's ground truth
(`LedgerGroundTruth`) on an unrecorded check launch. No lane before them changed a difficulty slider
or terminated a ship.

New for these lanes, both in `../design-autotest-command-seam.md`:

- `DifficultySettings` reads the career's sliders, or changes them in stock's own difficulty dialog and
  presses its Accept.
- `TrackingStationTerminate` presses stock's Terminate for a ship in the Tracking Station and answers
  the confirm dialog.

Both verbs work in the game. The regexes were run against lines built from the mod's own format
strings, and every required one fails when its line is missing; every spec passes `run.py --dry-run`.

Read on the first flights: the dialog's two buttons and the `CAREER.` / `DIFFICULTY.` names in the
carry line; in DIF-1 the split of the 1.5 science between the two recoveries; in DIF-3 whether opening
the Astronaut Complex is where stock asks for the respawn, and the recordings count; in TSD-1 the map
ghost between the recording's end and the terminate; in TSD-2 the recordings count. The `structure`
blocks are report-only.

What the code says about a terminate: stock charges no funds and no reputation, and its kerbals are Missing for
the respawn time, not dead. After a rewind the ship is never real again, not even before
the date it was terminated; its ghost stays on the map until that date. After such
a rewind its kerbals are away for the respawn time again (fixed 2026-12-29, todo
TERMINATED-CREW-BACK-AT-ONCE-AFTER-A-REWIND).

TSD-2 flew on 2026-12-27 (`2026-12-27_0835`) before a waiting ship was handed to the vessel hold; its
two patterns on the rewind now read the hold line, green on that build (`2026-12-27_1033`).

Not covered: the greyed Delete button of a held ship still in the world. A plain rewind takes such a ship
out of the world, so TSD-2 meets the other half of the rule; LS-2 presses the greyed Fly of the same hold.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| DIF-1-sliders-over-a-rewind-and-f9 | operator by the calibration discipline (stock-tree; tag `flown`; about 5 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0800`, 190 s). The sliders are changed in play: a Rewind to Launch keeps them, an F9 brings back its save's, the allow-negative switch refuses. A world-first earned at 50% and a report recovered at 100% keep their value when the clock crosses them at 200%, and an earlier recovery of the report at 50% does not lower its total. | D8 funds / science / milestones / recalc-engine / ksp-state-patcher / ground-truth-harness; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
| DIF-2-sliders-over-a-refly-and-its-discard | operator by the calibration discipline (stock-tree; tag `flown`; about 3 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0808`, 118 s). The sliders are changed after a pad split is committed and again inside its Re-Fly: the Re-Fly's load and Discard Re-Fly both keep the last ones, and no pool moves. | D5 controlled-decoupled-child; D8 funds / reputation / recalc-engine / ksp-state-patcher / ground-truth-harness; D9 rewind-to-separation, revert-during-refly-dialog; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
| DIF-3-death-and-respawn-sliders | operator by the calibration discipline (stock-tree; tag `flown`; about 4 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0810`, 154 s). A death at 200% reputation loss with respawn on, then 50% and respawn off: the kerbal still comes back after two hours, the death crossed after a rewind costs what it cost the first time, and he flies again. | D8 reputation / kerbals / recalc-engine / ksp-state-patcher / ground-truth-harness; D9 rewind-to-launch; D12 crew-death-in-flight; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
| TSD-1-terminate-a-ship-and-rewind-it | operator by the calibration discipline (stock-tree; tag `flown`; about 5 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0803`, 239 s). A crewed recorded ship in orbit is terminated: no pool moves, its kerbal is Missing, it stays gone after a save and load and in the next flight; after a rewind of its own mission only its ghost is there, until the date of the terminate. Added 2026-12-29 and flown green (`2026-12-29_1631`): after that date his kerbal is still lost for the respawn time and refused a seat. | D6 basic-playback; D8 funds / reputation / kerbals / recalc-engine / ground-truth-harness; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-ts, scene-editor, scene-flight |
| TSD-2-no-terminate-before-a-later-flight | operator by the calibration discipline (stock-tree; tag `flown`; about 5 min expected) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_1033`, 192 s). A ship flown twice, rewound to a mission between its two flights: the Tracking Station refuses to terminate it while the second flight is ahead; after that flight it is there once and is terminated like any ship. | D1 switch-segment; D8 funds / reputation / action-blocking / recalc-engine / ground-truth-harness; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-ts, scene-editor, scene-flight |
