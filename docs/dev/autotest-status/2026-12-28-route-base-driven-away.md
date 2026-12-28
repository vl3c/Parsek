# RVR-36: a supply route waits while its base on the ground was driven away

Built with the fix of ROUTE-SERVES-A-BASE-DRIVEN-AWAY. The unit tests hold the rule on every committed
save with a dock on the ground; the lane shows it in the game with a rover that drives away and back.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RVR-36-route-base-driven-away | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`) | **NOT FLOWN YET.** The destination rover drives about 200 m after the first delivery: the route holds with one message and the next run moves nothing; the rover drives back, one message, and the run after that delivers | none new |
