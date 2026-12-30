# LS-4: the purchase button on stock's missing-parts launch window

The owner asked for it on 2026-12-30 (todo LAUNCH-BUY-MISSING-PARTS). The verb `LaunchSiteProbe` gained
`probe=parts` (stock's "Unavailable Experimental Parts" window instead of the launch-site one, in both
scenes) and `shot=<label>` (a picture of the window before the press); `outcome=reopened` says a window
was up again after the press.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LS-4-launch-buy-missing-parts | operator by the calibration discipline (stock-minimal) | AUTHORED 2026-12-30; first flight `2026-12-30_2156` INVALID (the tech nodes the ship needs on this install were not researched, and the second part had no money), steps corrected, not flown since. On `career-pad-craft-purchase`: from the VAB with 1,000 funds the button is greyed and a press buys nothing; with enough funds the unlocked parts are bought and the window comes back with the locked ones; after a Rewind-to-Launch, two parts bought later on the timeline are bought from the Space Center's launch pad list and the ship flies, the later purchases not charged | D8 funds / recalc-engine / ksp-state-patcher / ground-truth-harness; D9 rewind-to-launch; D14 kerbin / career / scene-ksc / scene-editor / scene-flight |
