# Fourteen older lanes say what the game does now: SRV-1, SRV-2, SRV-3, RF-5, RF-22, CI-12, LFH-1, LX-1, LAB-10, RF-L1, SAVE-IDX-2, FAR-4, SUB-1, BOAT-1

2026-12-27, branch `old-lane-patterns`. No lane added; only expectations and one wait. Eleven of them were red in a sweep of
older lanes on 09c260a2c7 (SRV-1 and SRV-2 carry the same log pattern as SRV-3, BOAT-1 the same as SUB-1; those three were not in the sweep); each cause was read in
the flight's own log. All fourteen flew green with the corrections
on 2026-12-27 (runs `2026-12-27_0426` to `2026-12-27_0457`).

- **SRV-1, SRV-2, SRV-3:** the `Servo follower plan` line has a `carriedJoints=` field now.
- **RF-5, RF-22, CI-12, LFH-1, LAB-10, RF-L1:** a ship committed under an older version of the split rules, or resumed after a load,
  continues in a new segment, so one more recording file lies in the save. The refusal in LAB-10 and RF-L1
  may also name a `MilestoneKindAchieved` row.
- **LX-1:** the segment that the discard dropped keeps its file until the next cold load.
- **SAVE-IDX-2:** stock refuses a far switch while the active vessel moves, and the kerbal still sways when the plant answers;
  the lane waits at 1x until UT 422.
- **FAR-4:** the push of the exit differs from run to run. It starts the kerbal's recording at once when it turns his orbit far
  enough (`count=1`); otherwise he is still a background member before the switch (`count=2`). Both are right.
- **SUB-1, BOAT-1:** a Space Center ghost on the real clock carries no loop cycle and logs `cycle=-1`.
