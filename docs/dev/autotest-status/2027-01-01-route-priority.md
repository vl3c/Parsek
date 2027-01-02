# A shared depot keeps a load for the more important supply route (2027-01-01)

Todo ROUTE-PRIORITY-AT-A-SHARED-DEPOT, logistics design 6.5 rule 9. No new lane: lane H60 gets a seventh cell, `priority-keeps-a-load`,
flown green `2027-01-01_2254` (PASS attempt 1, 85 s, DLL d7f348460140) and again on the code the reviews changed, `2027-01-01_2342` (DLL e62154d86112). Two stored routes start at one unloaded depot with 15 LiquidFuel. The busy one takes 4 and its first ship leaves, because 4 fit
above the 8 that are kept; its second launch finds 11 and is held with `source-kept:`, short of 1; then the important ship leaves and delivers
its 8. Without the rule the busy ship leaves a second time and the important one finds 7.

The run measured the predicted `total=7 passed=7 failed=0 skipped=0`; the spec pins it whole and the id left `INTERIM_PIN_IDS`. It was also the
first run of cells 1 to 5 with both routes at priority 0 (the competitor was at 1, which would now keep a load for the holder): none of their amounts moved.

Why no lane with two recorded routes under warp: the only committed fixture with two routes (`interbody-route-recorded`) has both start at the
Space Center, which has no depot, and a route's priority comes only from the save or the window, no seam verb sets it. Warp itself is covered
headless: `RouteKeptCargoTests.TheSameShipsLeaveAtAnyWarp` plays 1,300 days tick by tick, in steps of 100 days and in one step.
