# SGH-3 widened: a ship past its last sample beside another one, and one on the ground between two pieces of its flight

No new lane. SGH-3 flew green on 2026-12-31 (`2026-12-31_1547`, 6 of 6). The category `SectionTailHole` has a fifth and a sixth cell (`InGameTests/ShipOverGapsInGameTest.cs`).

- Todo LOOP-SHIP-FLASHES-AT-A-SECTION-EDGE: a made-up ship recorded beside a ship no recording holds, 4 s and 1.3 s past its last
  samples there. Its ghost is drawn in every frame and its map icon is on it (`LongerHoles:`).
- Todo SHIP-GONE-IN-A-CHAIN-PAUSE: two pieces of one flight put into the scene's own list, 20 s after the first ended on the
  ground and 6 s before the second begins. The scene's own engine and policy stand the ship there and hand it over (`GroundPause:`).

Read from the flight: 53 of 168 frames in the holes, none without the ghost or the icon, 0.000 m off the path; the ship stood in
349 frames of the pause and the next piece took over. `worstOffPlaceM=2.000` is the made-up recording's: its samples are 2 m above
the terrain and carry no ground clearance, and a landed ghost without one is drawn at least 4 m above it
(`VesselSpawner.LandedGhostClearanceMeters`). A recorded flight carries its clearance and stands at that.

The pin is 6 of 6.
