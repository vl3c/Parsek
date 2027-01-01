# RSC-21 and RSC-22: Warp to Real beside a ship that is hit later, and with an alarm during a docking

Todo WARP-TO-REAL-LEFTOVERS (design 14.6, 14.6.1, 12.9.6). Two of its four gaps show in a flight and have a lane.
The other two are unit-tested only: the target marker beside a second launch of one craft
(`TwoLaunchesOfOneCraftWaitTests`) and the blocked last ship of a chain with no ghost (`DeferredSpawnTests`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-21-warp-to-a-ship-hit-later | operator by the calibration discipline (stock-tree, `cs-career-mun4`) | **SECOND HALF NOT YET FLOWN.** Run 2027-01-01_0408 (d454bc9f): INVALID, a fault of the lane; the held half matched, the second rewind was refused while the player's ship was recorded (fixed). A ship in orbit that another ship's flight damages after its own has ended: once held by a rewind and once with its own end spawn waiting, the row's Warp goes to the hit, the player stays beside it, and it is real without the lost part | D9 rewind-to-launch, D13 real-spawn-control |
| RSC-22-alarm-during-a-docking | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` plus `spawn-room`) | **NOT YET FLOWN.** In-game cell `JumpAlarmDocking`: a Warp that an alarm ends while the replay ship uses its RCS keeps the player beside it | D13 real-spawn-control |
