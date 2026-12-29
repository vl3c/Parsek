# PP-151: Losket's scorch, soot and dust on replays

Todo LOSKET-MARKS-ON-REPLAYS. Losket 1.2.4 is a new pinned optional mod of `modded-realchute`, so that install
must be provisioned again before the lane flies. The category `ReplayMarks` has 3 FLIGHT cells: a marked ship
beside its ghost (shader values, then a picture sheet), marks along an entry, and the frame cost.

First flight 2026-12-29_1121: RED, 2 of 3 cells. A ghost's marks had the right strength and the wrong direction
and spot: the game saves a part module's vectors as `(x, y, z)`, the reader took only `x,y,z`. Fixed; the picture
sheet is now written before anything is judged (that run left none). Frame cost of five ghosts with 300 marks:
16.86 ms without, 16.82 still, 16.95 growing; the marks' own share 0.007 and 0.361 ms.

Second flight 2026-12-29_1142: RED on one number, 2 of 3 cells. The pictures of ship and ghost are the same
(0, 1 and 0 differing pixels of 27,000 to 39,000 marked ones). An engine's soot did not get the seed of the
mod's tiles pattern, which soot never draws with; it gets the part's whole style now. Third flight owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-151-replay-marks-losket | operator by the calibration discipline (modded-realchute) | Authored 2026-12-28, two red flights 2026-12-29 (fixed), third owed. The marks of a ghost against the real part's own, from the same saved totals; growth, restart and stage drop; five ghosts of 20 parts with 300 marks timed without, with still and with growing marks | D14 kerbin / sandbox / scene-flight |
