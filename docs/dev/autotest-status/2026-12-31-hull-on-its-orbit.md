# SGH-4 and CN-2: a coasting ghost keeps its centre of mass on its orbit

Todo HULL-ASIDE-IN-MID-COAST. No lane is added; two cells ask for more.

- `SGH-4-stage-beside-its-probe`, third cell (now `ShipOnACoastNearABody_TurnsAboutItsCentreOfMass`): a ship whose root
  part lies 11 m from its centre of mass flies in points, on an orbit and in points again. The ghost is turned along its
  path on the orbit, and eased back after it. The cell wants the root part on its points before the coast, the centre of
  mass within 1 m of where it was in every frame, and a turn of more than 10 degrees, or it would prove nothing. It used
  to want the root part at one place along the orbit, which was the fault. Its log line is now `CoastAboutItsCentre:`.
- `CN-2-ghost-commnet-live-probe`, category `TargetMarker`: the made-up 23 m station, 1.25 orbits into its coast, must
  have the middle of its hull within 4 m of its orbit. Without this change it was drawn 14.6 m beside it (run 2026-12-31_1349).

Not flown yet.
