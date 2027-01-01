# A shared depot keeps a load for the more important supply route (2027-01-01)

Todo ROUTE-PRIORITY-AT-A-SHARED-DEPOT, logistics design 6.5 rule 9. No new lane: lane H60 gets a seventh cell, `priority-keeps-a-load`,
NEVER FLOWN. Two stored routes start at one unloaded depot with 15 LiquidFuel. The busy one takes 4 and its first ship leaves, because 4 fit
above the 8 that are kept; its second launch finds 11 and is held with `source-kept:`, short of 1; then the important ship leaves and delivers
its 8. Without the rule the busy ship leaves a second time and the important one finds 7.

Owed: the reading run of H60 (predicted `total=7 passed=7 failed=0 skipped=0`), after which the spec pins the tally whole and the id leaves
`INTERIM_PIN_IDS`. The same run is the first one of cells 1 to 5 with both routes at priority 0 (the competitor was at 1, which would now keep
a load for the holder); none of their amounts should move.

Why no lane with two recorded routes under warp: the only committed fixture with two routes (`interbody-route-recorded`) has both start at the
Space Center, which has no depot, and a route's priority comes only from the save or the window, no seam verb sets it. Warp itself is covered
headless: `RouteKeptCargoTests.TheSameShipsLeaveAtAnyWarp` plays 1,300 days tick by tick, in steps of 100 days and in one step.
