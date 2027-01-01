# RACE-65: a filter button for each rival (multiplayer R7-18)

Stock's filter bar has one more button per rival, in map view and in the Tracking Station. The lane joins the new game `three-fleets`, in which three rivals have six ships in orbit and there is a communication network, and runs the two new cells `RaceRivalFilter` (map view) and `RaceRivalFilterTrackingStation` over the running game's own rivals.
Each cell checks where the buttons stand, what they say and count, and what a click, a right click, stock's type button and the switch of the Space Race window take off the map and bring back: icons, orbit lines and Tracking Station rows. Both are checked with and without the CommNet button and at two window sizes. Four pictures per scene show the open bar.

`Race65LaneLogTests` plays the lane on the disk before a flight; the cells' and the bar's own lines are typed there.
Not seen by the lane: the mouse itself (the cells call what stock's button calls).

First flight 2027-01-01_1928 on f83b8a0e0c: PARSEK-FAIL, a product defect. The bar was measured before KSP had laid it out, so the three buttons lay on each other without a width. It is measured again at every tick since.

Second flight 2027-01-01_2004 on 114b840ec6: PARSEK-FAIL. Places, clicks and type filters were right at both window sizes. A button showed KSP's own picture until its first click (product defect, fixed), and the cell asked too much of the top edge and left the map's bar folded up (mended).

Third flight 2027-01-01_2019 on 562e071ad7: both cells passed and the eight pictures are right; PARSEK-FAIL(expectation) on the lane's own pattern, which asked for the CommNet button in map view's bar, where it is not. The pattern was mended and reads that run's log.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-65-rivals-filter-buttons | operator by the calibration discipline (stock-tree) | Authored 2027-01-01, its first flight found the buttons without a width, its second without their colors before a click; in its third (2027-01-01_2019) both cells passed and only a pattern of the lane was wrong (multiplayer R7-18). One filter button per rival behind the CommNet button, in map view and in the Tracking Station, and the type filters over rivals' ships | D19 join, rival-filters, ingame |
