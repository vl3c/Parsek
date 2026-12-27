# RF-25: a safely ended ship shows Fly, a Discard keeps it, a merge ends it

Written 2026-12-26 (todo STASH-BUTTON-BECOMES-FLY, owner ruling of the same day). On S1.5's host the orbiting upper stage of
the B9 split has a closed slot, and the crashed booster's open slot keeps the rewind point. The lane opens the Recordings and
Missions tabs, flies the stage again and discards, reads the button again at the Space Center, then starts it once more and merges
at once, which must keep the button, and at last flies it for 20 s and merges.
The slot is never opened. `StashSlot` stays a test command: the lanes that use it need it to hold a rewind point.

Flown once in its three-act form (`2026-12-26_1757`, PASS, 75 s): the merged attempt had recorded nothing (0 supersede rows), and
`Fly` was gone all the same. That fault is fixed in the same PR, and the fourth act, a flown merge, was added after it. The four-act
form flew on `2026-12-26_1810`: the mod did what every act asks, and two checks of the lane were wrong. The empty attempt stays as
a recording (todo EMPTY-REFLY-LEAVES-A-ROW), so there are five, and it puts the ship's row in a closed block, so the button is not
read after that merge. PASS on `2026-12-26_1830` (98 s) with both corrected. In the Missions tab the one `Fly` is the crashed
booster's (todo MISSIONS-ROW-OF-A-MAIN-SHIP-HAS-NO-FLY).

Changed 2026-12-27, not flown since: an attempt that recorded nothing leaves no recording any more, so the lane expects four and
reads the button again after act 3. The same merge ends S4.1, RFQ-1, RFQ-2, RF-16, MC-7 and S4.4, whose recording counts went from
4 to 3; the first five no longer claim D9 `merge-journal`, because that merge opens no journal.
The same day the upper stage's own row in the Missions tab, `B9 Stack`, got its `Fly` and `Seal` too: look at the lane's
`rf25-before-missions` picture. The log line names each button once for both tabs, so no log contract can tell them apart.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-25-safe-ship-shows-fly | operator by the calibration discipline (stock-minimal; tag `pending-flight`) | **PASS `2026-12-26_1830`** (three acts PASS `2026-12-26_1757`; `2026-12-26_1810` red on two checks of the lane). Fly + Seal on a closed safe slot, the point and the offer after a Discard, no seal by the merge of an attempt that recorded nothing, no offer after a flown merge | D9 rewind-to-separation, refly-gate, revert-during-refly-dialog |
