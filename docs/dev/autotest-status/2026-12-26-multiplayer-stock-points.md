# The multiplayer points follow stock: 24 lanes with other pins, none flown yet

Branch `mp/r7-04-stock-points` (multiplayer R7-04). The ladder has new points and four new rows near Kerbin. No lane is new
and no step changed; these patterns did, and each needs its next flight:

- `Kerbin/ReturnFromOrbit` is a row now, so every board of a career that came back from orbit has one row more:
  RCA-1 to RCA-5, RCB-1 to RCB-5, RCI-1 to RCI-8, RACE-12 and RACE-25. In RACE-26 it is Bob's, and he keeps it: Ana's flight
  of the folder never came back.
- The points of RACE-7, RACE-12 and RACE-14. In RACE-14 Ada's orbit (24) beats Cora's first to space (16), so there is one winner.
- RACE-9: `LadderMembersExistInStock` also compares every row's points with what the running game pays, and its line says
  `otherPay=0 stockPay=true`.

Checked before a flight: the lane log tests play the RACE and RC lanes over the committed folders with the game's own board and match
every pattern, and `raceboard.py` has the same table as the game. No lane docks two ships in a multiplayer game,
so the `inOrbit` key of a docking has no flight; `RealLedgerBoardTests.AFlownDocking_IsSharedAsWhereItWas` reads it from
six saves that were flown, three in orbit and three on the ground.

Fly first: RACE-9, RACE-14 and RACE-7 (short), then RCA-1 with RCB-1 through the campaign runner, and RACE-26.
