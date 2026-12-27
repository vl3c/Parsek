# Eleven older lanes say what the game does now: SRV-1, SRV-2, SRV-3, RF-5, RF-22, CI-12, LFH-1, LX-1, LAB-10, SAVE-IDX-2, FAR-4

2026-12-27, branch `old-lane-patterns`. No lane added; only expectations and one wait. Nine of them were red in a sweep of
older lanes on 09c260a2c7 (SRV-1 and SRV-2 carry the same log pattern as SRV-3 and were not flown); each cause was read in
the flight's own log.

- **SRV-1, SRV-2, SRV-3:** the `Servo follower plan` line has a `carriedJoints=` field now.
- **RF-5, RF-22, CI-12, LFH-1, LAB-10:** a ship committed under an older version of the split rules, or resumed after a load,
  continues in a new segment, so one more recording file lies in the save. LAB-10's refusal may also name a
  `MilestoneKindAchieved` row.
- **LX-1:** the segment that the discard dropped keeps its file until the next cold load.
- **SAVE-IDX-2:** stock refuses a far switch while the active vessel moves, and the kerbal still sways when the plant answers;
  the lane waits at 1x until UT 422.
- **FAR-4:** a coasting vessel starts no recording by itself since #3656, so the drifting kerbal is still a background member
  before the switch (`count=2`).
