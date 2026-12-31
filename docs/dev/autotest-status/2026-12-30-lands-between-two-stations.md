# FFL-174: a supply route that lands between two of its stations

A made-up flight for todo LOOP-STATIONS-GROUND-STATION: docked at a station 200 km over Kerbin, on to one at 350 km, down to the sea at 173.6 degrees east
and up to a third one at 600 km, with 10 LiquidFuel for each of the last two. The lane makes a supply route of it and stays for two runs, with the player on the
third station: the ship docks far away, circles for 907 and 1,225 s until its landing place is under it, lands with the camera on it, stands there 197 and
393 s longer than it did, goes up and docks beside the player. Every place it was drawn at is compared with the calculated flight afterwards. Before the change
such a route missed the third station by up to 1,590 km.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-174-lands-between-two-stations-route | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-two-stations-ground-station`) | GREEN on its first flight, 2026-12-30_2352, 704 s. Launch plan `ground-on-the-way`, the waits in orbit and on the ground, the dock with the real third station, one delivery at each stop; two runs | D10 delivery, resource-cargo, dispatch-cadence |
