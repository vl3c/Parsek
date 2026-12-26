# RACE-10, RACE-19 and RACE-20 after KSP's cheats went off in a multiplayer game

Changed 2026-12-26 (multiplayer R7-03, todo MP-CHEATS-OFF), none of them flown since; no lane added. The `RaceFacts` category
has one more cell, `CheatsStayOffInARaceOnly`: it switches one cheat on through stock's own debug menu handler and leaves
another one on until the sweep of a scene runs, and finds both off in the race and both on in a single-player save.

- **RACE-10-flight-batch:** the race is made with `teleport=off`; the race half of the new cell (`cheats race=1 pressed=off left=off`),
  and a `CheatTeleport` through the seam that has to be refused. Its tallies went up by one.
- **RACE-20-single-player-hosts:** the single-player half (`cheats race=0 pressed=on left=on`). Its tallies went up by one.
- **RACE-19-setup-screens:** the switch `Allow teleport test mode` on the last page of Create, and `Teleport test mode is allowed.` on
  the second page of Join.
- **RACE-21-start-new-window:** not changed, but its pictures of `New Multiplayer Game (3/3)` have to be looked at again, because the page
  is 72 px taller.

The log patterns were checked against sample lines (`Race10LaneLogTests`, `Race19LaneLogTests`, `Race20LaneLogTests`).
