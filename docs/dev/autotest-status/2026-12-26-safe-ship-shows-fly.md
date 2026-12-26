# RF-25: a safely ended ship shows Fly, a Discard keeps it, a merge ends it

Written 2026-12-26 (todo STASH-BUTTON-BECOMES-FLY, owner ruling of the same day). On S1.5's host the orbiting upper stage of
the B9 split has a closed slot, and the crashed booster's open slot keeps the rewind point. The lane opens the Recordings and
Missions tabs, flies the stage again and discards, reads the button again at the Space Center, then flies it once more and merges.
The slot is never opened. `StashSlot` stays a test command: the lanes that use it need it to hold a rewind point.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-25-safe-ship-shows-fly | operator by the calibration discipline (stock-minimal; tag `pending-flight`) | **AUTHORED 2026-12-26, NEVER FLOWN.** Fly + Seal on a closed safe slot, the dialog's `replacesSafeEnding=Orbiting`, the point and the offer after a Discard, no offer after the merge | D9 rewind-to-separation, refly-gate, revert-during-refly-dialog |
