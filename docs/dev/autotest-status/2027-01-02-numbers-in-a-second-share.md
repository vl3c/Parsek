# RACE-13 and the share with a flight's numbers (multiplayer R9-02, PR #4301)

**No lane added.** A flight is shared at once, and its numbers (Statistics and Records) follow in one more share when they are counted.

- RACE-10 PASS `2027-01-02_0223` on ef088f974c.
- RACE-13a PASS and RACE-13b PARSEK-FAIL(expectation) `2027-01-02_0325` on ef088f974c: Bob's `met` named Ana's share 3 and his `quiet` her share 4,
  which held only the numbers. It could come up to a minute after the flight, and `RaceCommand action=sync` did not wait for it. Nothing was lost.
- Since then the numbers go out within a second of the count's end, a save without a flight has them in its first share, and `sync` ends
  after this player's last share. Both halves pin that share before the barrier `out` (`own numbers: ... notAsked=none`, copied out, named by `sync`).
- The lane log tests (`RaceLaneRig`, `RaceLaneStage`) count flights with KSP's planets now, as the game does. They showed one more pattern that
  did not allow for it (RACE-6: both shares made before the first is copied out), mended before a flight.
- RACE-61 pinned share 1, 2 and 3 of a save with seven flights, whose numbers make a share more: it holds the stop against the date of the last
  share before it now, whatever its number (`Race61LaneLogTests` counts the save's flights).

Owed: the pair RACE-13a / RACE-13b again, RACE-6 and RACE-61.
