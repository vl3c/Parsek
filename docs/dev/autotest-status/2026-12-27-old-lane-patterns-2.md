# Three older lanes say what the game does now: RF-19, SD-1, LAB-4

2026-12-27, branch `old-lane-patterns-2`. No lane added; only expectations and one wait. All three failed in a sweep of
older lanes on 09c260a2c7; each cause was read in the flight's own log.

- **RF-19** (`2026-12-27_0721`): the merge sealed the flight as before, but the first sealing row is now the crew kind of
  the milestone (`recordingAction:MilestoneKindAchieved:`, REPLAY-MANNED-UPGRADE-LOST), so the pattern takes either row.
- **SD-1** (`2026-12-27_0503`): the resumed ship continues in a new segment, so the save holds 35 recordings, not 34.
- **LAB-4** (`2026-12-27_0619`, INVALID twice): the lane asked for a rails warp about a second after a load, while the ship
  still settled. Stock then gives physics warp, the warp stays at 4x and runs out of its budget. The lane waits at 1x
  until UT 404 first.

All three flew green with the corrections on 2026-12-27, first attempt each: `2026-12-27_0735_SD-1`,
`2026-12-27_0737_LAB-4`, `2026-12-27_0740_RF-19`.
