# ASR-13 and PRB-2: a doomed kerbal boards in a dropped flight, and a standing rover is put into orbit

Also 2026-12-31 (**ASR-13 AND PRB-2 AUTHORED, NEVER FLOWN; NEW SEAM OP `SetVesselOrbit op=lift`**, the two
"Left" items of todo DOCKED-PARTNER-OF-A-DROPPED-FLIGHT-READS-DELETED and
UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT). ASR-13 commits a kerbal on a falling ship's ladder as a predicted
crash, lets him board in a flight that is discarded and reads his crew row Aboard; the save from before the
board puts the crash back, the save from after it, loaded cold, keeps it called off. PRB-2 leaves a recorded
rover standing, puts it onto a 100 km orbit the way a teleport mod does, and reads that its recording and,
after a rewind, the real rover are in orbit. A dock in the dropped flight and a ship put from an orbit onto the
ground are held by xUnit (`MergedAwayCrashTests`, `BackgroundGroundOrbitMoveTests`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| ASR-13-falling-kerbal-boards-in-dropped-flight | operator by the calibration discipline (stock-minimal, `graze-low-probe-stack`) | **AUTHORED 2026-12-31, NEVER FLOWN.** A committed predicted crash called off by a board in a dropped flight: the merged-away stamp, the crew row Aboard, Dead again after a load from before it, called off again after a cold load | D5 eva-branch |
| PRB-2-standing-ship-put-into-orbit-by-a-mod | operator by the calibration discipline (stock-minimal, `miner-rover-watched`) | **AUTHORED 2026-12-31, NEVER FLOWN.** A standing background ship put into orbit on rails is followed: the ground stay ends, the orbit is recorded, it ends Orbiting and spawns in orbit after a rewind | D1 switch-backgrounds-recording, D5 bg-recording, bg-on-rails, D9 rewind-to-launch |
