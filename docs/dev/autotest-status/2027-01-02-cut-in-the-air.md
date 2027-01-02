# SGH-3 widened: a probe flies on where its recording is cut as it leaves the air

No new lane. Todo SECOND-PIECE-STARTS-BEFORE-ITS-SECTION, found by GS-8 (`2027-01-02_0230`, red in the ghost census alone).

The category `SectionTailHole` has a seventh cell (`InGameTests/CutInTheAirInGameTest.cs`). The real engine and flight positioner play
a made-up probe that came off another ship and whose recording is cut 0.14 s after its last sample in the air, once as the optimizer
cuts it now and once as a save from before the fix holds it. It is drawn once in every frame, within 1 m of its path
(`CutInTheAir: saved=F` and `saved=T`). Before the fix it stood still for the 0.14 s, up to 24 m behind.

The pin is 7 of 7. SGH-3 flew green on 2027-01-02 (`2027-01-02_0530`, 91 s, on 5cf9b894): in both 7 of 63 frames before the cut, none
without the probe or with two, 0.000 m off the path in the new recording and 0.003 m in the saved one. GS-8 is green again on the same
commit (`2027-01-02_0518`), its list of allowed reasons unchanged.
