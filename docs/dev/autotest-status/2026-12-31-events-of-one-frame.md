# DKN-15 and DKN-16: ships that dock, split or let go at an awkward moment

The lanes for todo SHIPS-LOST-UNPROVEN-SHAPES. DKN-15 is a new in-game category, `SplitMoments`, seven
cells on the host `dkn-dead-base-lko`: stock's `Part.Couple` and `Part.Undock` called in one frame on
spawned parts. DKN-16 lets a tug nobody recorded drift into a station nobody recorded
(`dkn-drift-dock-lko`) under 2x physics warp, commits and rewinds. The warp is what makes it a proof: at
1x the pull of the magnets is a change of its own and starts the recording before the dock.
Both passed on 2026-12-31 in an earlier shape (`2026-12-31_1427`, five cells; `2026-12-31_1429`, a dock at
1x that indeed started by OrbitChange 0.33 s early); the shapes here have not flown.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| DKN-15-events-of-one-frame | operator by the calibration discipline (stock-minimal) | **AUTHORED 2026-12-31, this shape not flown.** A dock in the frame of an undock and the mirror, two halves with no command part let go together, an asteroid let go by a claw on a background ship, and a dock of a ship the first-change watch follows, alone, beside an undock and back into the ship that left: every ship gets its recording | D1 auto-record-first-mod-switch; D5 cross-tree-foreign-dock, undock-split, bg-recording |
| DKN-16-two-unrecorded-ships-dock | operator by the calibration discipline (stock-minimal) | **AUTHORED 2026-12-31, this shape not flown.** The dock branch names both ships, the rewind holds the absorbed tug for the replay instead of leaving it as a real ship, and the joined ship comes back once | D1 auto-record-first-mod-switch; D5 cross-tree-foreign-dock; D9 rewind-to-launch |
