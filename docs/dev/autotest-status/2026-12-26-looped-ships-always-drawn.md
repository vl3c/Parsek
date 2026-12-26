# Looped and route ships are always drawn: two lanes read the stretches nobody recorded

Todo LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS. No new lane; two older ones got checks on launch 0, their flights are owed:

- LP-17-ike-station-three-launches: a far watch stays with the ship through 188 s nobody recorded and goes on to its next recording.
- FFL-97-four-probes-jool-moons-loop: the same for the Vall probe on its way to Jool, and at the end of the launch the Laythe
  probe and the carrier are still there while the last probe flies.

`ReplayLaneSpecTests` flies both dry with the drawn-on rows. `AlwaysDrawnTests` reads every flight of the matrices: no ship is
hidden before its launch is over, and past the end of a recording the map uses the orbit the flight view uses.
