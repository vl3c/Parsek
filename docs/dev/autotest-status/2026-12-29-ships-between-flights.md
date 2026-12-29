# Ghost comparison: a replayed ship that vanishes between two of its flights is a fault

The comparison of drawn ghosts with a calculated flight (`harness/tools/compare_ghost_samples.py`) called a replay ok in
which a landed ship had vanished until its next flight (todo LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT, fixed by PR 4050; the
flight was made with a build from before). Where nothing recorded the ship, nothing was asked of it.

- The calculated flight now names every place of a waiting ship (`rest` lines): where its recording ended on the ground, or
  on the orbit stored at its end, until the next recording of the same ship begins.
- Not drawn there within the range of a mesh from the scene: `not drawn, between two of its recordings`, a fault. Farther
  away, or above 50x warp: not measured. Drawn off that place: a fault as before.
- This replaces the two rules for a watched ship only (it stands, it coasts).
- Left out: a ship with two recordings of one time (one of them was flown again), and debris.

Checked on the samples of the flight that showed the gap, with the lines put in by hand: the ship was missing for 47.8 s.
No lane is new.
