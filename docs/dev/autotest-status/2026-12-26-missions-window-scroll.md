# MWS-1: what the open Missions window costs a frame in a career of 551 recordings

Written 2026-12-26 (todo MISSIONS-WINDOW-SCROLL-SLOW). The lane opens the Missions window at the Space Center, shows the top,
the middle and the end of the list, and opens every folded row. It gates that at most 99 rows are drawn; the frame times are
read by hand and compared with the same flight on a build without the change, which stops at the first `scrollY` step after it
has timed the window. `op=state key=scrollY` works on the Missions window for it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MWS-1-missions-window-scroll-steam-career | operator (calibration discipline; steam-mirror, operator-local fixture `steam-c1-save42`) | **PASS 2026-12-26 (202 s).** 24 of 173 rows drawn; 16.8 ms a frame with the window open and closed, 35.4 ms open on main, whose run stops at `scrollY` as planned. Only the rows in view are drawn, the list still scrolls to its last row, and the frame time with the window open is read against the one with it closed. | - |
