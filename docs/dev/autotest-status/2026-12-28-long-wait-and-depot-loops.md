# FFL-147 and FFL-148: a wait of 400 laps left out evenly, and a depot drawn on between two recordings

The two changes of PR 3927 that a player sees. No committed save has either case, so both flights are made up
(`Source/Parsek.Tests/LoopRules/RetouchedFlights.cs`): forged ones whose record holds one thing more than the forge writes.
They are not in the tables of `ForgedFlights`, so no matrix has a row for them.

- FFL-147: the wait round Kerbin begins with 0.76 s on an orbit 20 cm higher, which the ship left again at once. Laps counted there
  are 0.8 ms too long, and over the 399 left out the ship jumped by some 750 m.
- FFL-148: a station that is gone from the save, recorded for 10 s after the undock and for 20 s again 1,800 s later. In between its ghost was missing.

`ReplayLaneSpecTests` flies both dry. It switches a loop on with the timing rules of 1.0.7 now, as the game does
(`MissionStore.SetLoopEnabled`); without them it flew every loop as one that ran before the update.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-147-long-wait-round-kerbin-then-jool-loop | operator by the calibration discipline (stock-minimal) | **Comment changed 2027-01-01 for the near camera that ends at 50 km, no flight owed** (a far watch at 154 km, as before; design-far-watch.md 8.4). **LIVE GREEN** (`2026-12-28_1917`). One launch, followed at 1x over the moment the laps are left out, 230 s after launch. The ghost samples have no jump: 2,237.6, 2,243.5 and 2,246.1 m/s before, over and after it | D9 fast-forward |
| FFL-148-depot-gone-and-recorded-again-loop | operator by the calibration discipline (stock-minimal) | **LIVE GREEN** (`2026-12-28_1919`). One launch: a far watch of the station's ghost 25 s after the undock, and over the start of its second recording. It is drawn all the time at 2,170 m/s, with no jump into the second recording. After its last recording nothing is drawn of it (the rule); a camera that follows it holds the last place | D9 fast-forward |
