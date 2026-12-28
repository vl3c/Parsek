# RVR-36: a supply route waits while its base on the ground was driven away

Built with the fix of ROUTE-SERVES-A-BASE-DRIVEN-AWAY. The unit tests hold the rule on every committed
save with a dock on the ground; the lane shows it in the game with a rover that drives away and back.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RVR-36-route-base-driven-away | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_2119` PASS** on 8e1ebb7c5c, 153 s. (`_2049` and `_2051_a2` before it failed on the driving alone: at 28 m/s the rover spun round on its brakes; it now keeps to 6 m/s, `DriveVessel maxSpeed=`.) The destination rover drives about 145 m after the first delivery: the route holds with one message and the next run moves nothing; the rover drives back, one message, and the run after that delivers | none new |
