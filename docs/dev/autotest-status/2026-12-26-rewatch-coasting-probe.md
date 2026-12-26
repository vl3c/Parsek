# MRW-24: in a rewatch, the step to a coasting probe, and the pieces of a break-up burn

Written 2026-12-26 (todos REWATCH-SWITCH-TO-COASTING-PROBE-FAILS and REWATCH-BREAKUP-PIECES-DO-NOT-BURN). Both were found
in the log of the owner's rewatch of his Jool mission, and the lane plays the same two stretches of that mission. Its log
patterns were tried on that log: the ones for the two faults do not match it, and its three forbidden lines are in it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-24-rewatch-coasting-probe-and-breakup | operator by the calibration discipline (steam-mirror, operator-local fixture `jool-probes`) | **FLOWN TWICE 2026-12-26. First (`2026-12-26_1747`, 504 s, commit d723beb20): both fixes worked, the run was red on one log pattern of the lane.** The pattern wanted the second key at ut 034 or later and the warp before it had stopped at 033.9. It is widened, and the lane matches that log now; the picture of the piece is taken 0.4 s later, when its flames are lit. The second flight (`2026-12-26_1838`, 396 s, commit d591f19bb) passed the first part, then INVALID: the Profile now draws a break-up as one row, so the row of the old jump was gone. The jump goes to the `Breakup` row; its key was read from the owner's save with the profile builder. NOT GREEN YET, next flight with the final set of 1.0.6. `]` steps from the ship to the Poll probe and then to the Laythe probe, which coasts between two of its recordings; ten seconds later the watch is still on it. Later the Poll probe breaks up in Jool's air, and the reentry effects of each piece and of the debris are built and lit. The return restores the save folder. | - |
