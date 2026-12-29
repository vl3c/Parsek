# 2026-12-29: a PC clock set back after the end of a multiplayer game

One new lane for the rule of design 7.10 "A clock set back" (todo MP-CLOCK-SET-BACK-AFTER-END, PR 4053). `RaceCommand action=clock` takes a date now as well as seconds, so that a lane can set the
clock of the game back. The cases with wrong clocks of two and three players are xUnit (`RaceStagesTwoPcTests.Clock.cs`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RACE-61-clock-set-back | operator by the calibration discipline (stock-tree, one copy; tag `race`) | AUTHORED 2026-12-29. First flight `2026-12-29_0707_RACE-61-clock-set-back` on a2f12dd4ab: PASS. After the end the clock goes back to before it: the shares made then are dated after the end (`clockSlow=true`), one after a load waits for the look at the rivals (`clock-unsure`), the window says that the game is over, and the winner stays the same, also once the clock is right again | D14 career, scene-ksc; D19 clock-set-back |

The picture `race61-back` of that flight, taken with the clock set back: the Space Race window with the final board, "Bob wins with 24 points." and "Final", and no time left.
`2026-12-29_0709_RACE-57-two-stages` on the same commit: PASS, the first green run of RACE-57 of its own.
