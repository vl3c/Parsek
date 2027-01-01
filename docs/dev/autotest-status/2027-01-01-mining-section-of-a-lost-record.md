# MINE-23: a miner that lost its mining record starts its route at the mining site

The Create Route window had no mining section for a flight whose mining record the recorder of 1.0.0
to 1.0.6 dropped (todo MINER-ROUTE-HAS-NO-MINING-SECTION). `miner-launch-lost-record` is MINE-17's
flown miner without that record. The lane opens the window, reads its rows and ticks, creates the route
and flies one run. The same rows and the same cargo as with the record are held by
`LostMiningFixtureTests`. Authored and flown 2027-01-01, on commit 88a5bcae01.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-23-mining-site-start-of-a-lost-mining-record | operator by the calibration discipline (stock-minimal, `miner-launch-lost-record`) | **LIVE-PROVEN 2027-01-01: `2027-01-01_1505` PASS** in 64 s, the rebuilt record holds 3.06 Ore. The flight is listed, the window opens with the flight out, the mining, the delivery and the undock, the middle two ticked, and the route brings 3.06 Ore, not 43 | D14 boot facts |
