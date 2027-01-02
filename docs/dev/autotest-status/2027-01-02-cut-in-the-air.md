# SGH-3 widened: a probe flies on where its recording is cut as it leaves the air

No new lane. Todo SECOND-PIECE-STARTS-BEFORE-ITS-SECTION, found by GS-8 (`2027-01-02_0230`, red in the ghost census alone).

The category `SectionTailHole` has a seventh cell (`InGameTests/CutInTheAirInGameTest.cs`). The real engine and flight positioner play
a made-up probe that came off another ship and whose recording is cut 0.14 s after its last sample in the air, once as the optimizer
cuts it now and once as a save from before the fix holds it. It is drawn once in every frame, within 1 m of its path
(`CutInTheAir: saved=F` and `saved=T`). Before the fix it stood still for the 0.14 s, up to 24 m behind.

The pin is 7 of 7. Owed: SGH-3, and GS-8 on a build with the fix, its list of allowed reasons unchanged.
