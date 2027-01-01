# The warp to a supply route's next run (2027-01-01)

Todo ROUTE-WARP-TO-NEXT-RUN, logistics design section 8 "Warp to next...". The button is pressed through the new
seam action `RouteCommand action=warp-next`. Flown green `2027-01-01_1836`, and
`2027-01-01_1915` at 1920x1080 for the pictures: at 1280x720 the window's buttons are reached by scrolling sideways.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RVR-37-route-warp-to-next-run | operator by the calibration discipline (stock-minimal, `rover-relay-c-recorded`, RVR-24's trimmed relay at every tenth run) | **LIVE-PROVEN** `2027-01-01_1836` and `2027-01-01_1915` (PASS). `Warp to next...` greyed on the paused route; on the active one a press starts the warp, the next press stops it at 1x, a third goes all the way: back at 1x 5.2 s before the next ship leaves (up to 100x, 10 real seconds), with the Logistics window open. That ship is watched and delivers: two runs, B 400 -> 91.2 and A 50 -> 358.8 LiquidFuel. | D14 (boot facts) |
