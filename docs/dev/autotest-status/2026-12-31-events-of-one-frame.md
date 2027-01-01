# DKN-15 and DKN-16: ships that dock, split or let go at an awkward moment

The lanes for todo SHIPS-LOST-UNPROVEN-SHAPES. DKN-15 is a new in-game category, `SplitMoments`, seven
cells on the host `dkn-dead-base-lko`: stock's `Part.Couple` and `Part.Undock` called in one frame on
spawned parts. DKN-16 lets a tug nobody recorded drift into a station nobody recorded
(`dkn-drift-dock-lko`), commits and rewinds. Both are green.

DKN-15's cell `watched-dock` is the proof that a dock starts the recording by itself (`trigger=Dock`).
DKN-16 is not: at 1x the pull of the magnets starts it 0.33 s before the dock. A shape with the dock under
2x physics warp, where the watch waits, flew once (`2026-12-31_1619`, INVALID): the ships met and never
docked, so the lane is back at 1x. That flight is evidence for todo MAGNET-PULL-KEEPS-A-VISIT.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| DKN-15-events-of-one-frame | operator by the calibration discipline (stock-minimal) | **GREEN `2027-01-01_1008`** (14 of 14; `2027-01-01_0434` with the first nine). Five cells of kerbals who leave a seat of a ship nothing records or nobody flies (todo SEAT-LEFT-UNRECORDED-KERBAL-TWICE). A piece decoupled in the frame of a dock and two kerbals leaving their seats on one key. A dock in the frame of an undock and the mirror, two halves with no command part let go together, an asteroid let go by a claw on a background ship, and a dock of a ship the first-change watch follows, alone, beside an undock and back into the ship that left: every ship gets its recording | D1 auto-record-first-mod-switch; D5 cross-tree-foreign-dock, undock-split, bg-recording |
| DKN-16-two-unrecorded-ships-dock | operator by the calibration discipline (stock-minimal) | **GREEN `2027-01-01_0436`**, where only the dock may start the recording (`2026-12-31_1429` with the magnets' pull starting it). The dock branch names both ships, the rewind holds the absorbed tug for the replay instead of leaving it as a real ship, and the joined ship comes back once | D1 auto-record-first-mod-switch; D5 cross-tree-foreign-dock; D9 rewind-to-launch |
