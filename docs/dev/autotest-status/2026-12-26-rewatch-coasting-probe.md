# MRW-24: in a rewatch, the step to a coasting probe, and the pieces of a break-up burn

Written 2026-12-26 (todos REWATCH-SWITCH-TO-COASTING-PROBE-FAILS and REWATCH-BREAKUP-PIECES-DO-NOT-BURN). Both were found
in the log of the owner's rewatch of his Jool mission, and the lane plays the same two stretches of that mission. Its log
patterns were tried on that log: the ones for the two faults do not match it, and its three forbidden lines are in it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-24-rewatch-coasting-probe-and-breakup | operator by the calibration discipline (steam-mirror, operator-local fixture `jool-probes`) | **LIVE-PROVEN 2026-12-26: `2026-12-26_1942` PASS** (488 s, attempt 1, commit 8c609224b with this lane). Its picture shows the flames on the second piece; for the ship, the third piece and the debris the log has them. The two flights before were not green because of the lane: `2026-12-26_1747` wanted the second key 0.1 s later than the warp stopped, `2026-12-26_1838` jumped to a Profile row that the new `Breakup` row had replaced. `]` steps from the ship to the Poll probe and then to the Laythe probe, which coasts between two of its recordings; ten seconds later the watch is still on it. Later the Poll probe breaks up in Jool's air, and the reentry effects of each piece and of the debris are built and lit. The return restores the save folder. | - |
