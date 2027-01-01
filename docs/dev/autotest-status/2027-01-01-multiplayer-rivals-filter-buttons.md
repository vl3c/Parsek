# RACE-65: a filter button for each rival (multiplayer R7-18)

Stock's filter bar has one more button per rival, in map view and in the Tracking Station. The lane joins the game of RACE-45, so three rivals have ships on the map at once, and runs the two new cells `RaceRivalFilter` (map view) and `RaceRivalFilterTrackingStation` over the running game's own rivals.
Each cell checks where the buttons stand, what they say and count, and what a click, a right click, stock's type button and the switch of the Space Race window take off the map and bring back: icons, orbit lines and Tracking Station rows. Three pictures per scene show the open bar.

`Race65LaneLogTests` plays the lane on the disk before a flight; the cells' and the bar's own lines are typed there.
Not seen by the lane: the mouse itself (the cells call what stock's button calls), and a game without CommNet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-65-rivals-filter-buttons | operator by the calibration discipline (stock-tree) | Authored 2027-01-01, not flown yet (multiplayer R7-18). One filter button per rival behind the CommNet button, in map view and in the Tracking Station, and the type filters over rivals' ships | D19 join, rival-filters, ingame |
