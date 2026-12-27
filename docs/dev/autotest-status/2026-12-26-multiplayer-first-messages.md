# A message for each first of a friend: RACE-7 has a third folder and colors, not flown yet

Branch `mp/r7-10-first-messages` (multiplayer R7-10). No lane is new; RACE-7 has new steps and pins (its row is in
`../autotest-status.md`).

- After the takeover and the second look the harness lays `holder-gen3` over Bela's part: Bela has landed on the Mun, where Ada never
  was. One message, `Bela: Mun Landing, day 4 (1st) color=#4FA83A`, and one line
  `[RaceBoard] First reached: milestone=Mun/Landing player=.. ut=70200 place=1`.
- The takeover's message ends with the color too, and nothing says beside it that the orbit was Bela's first.
- Ada has 18 points after the takeover, as the 2nd (R7-13); the lane still had 0 from before that task and would have been red.
- RACE-31a, RACE-14 and RACE-6 keep their patterns: a color behind the words does not touch them, and no message is added there.

Checked before a flight: `Race7LaneLogTests` plays the lane over the committed folders with the game's own exchange and turns it red by
a defect in every line; the other race lane log tests are green without a change.

Fly first: RACE-7 (about 80 s, needs a DLL of this branch). Look at `race7-first`: is the green easy to read over the Space Center?
