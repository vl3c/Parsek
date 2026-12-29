# FFL-163: a depot the player moved is drawn at its old place between two visits of a loop

LOOP-MOVED-DEPOT-HIDES-ITS-GHOST. No committed save has a flight that records a depot twice, so this one is made up
(`mun-depot-moved-recorded-again` in `Source/Parsek.Tests/LoopRules/RetouchedFlights.cs`): from the pad to a depot on the ground
of the Mun, docked, undocked, three laps round the Mun, and the depot once more for 20 s. The save has the real depot 1.7 km from
where the flight docked with it. FFL-148 is the same with a station that is gone. It is not in the tables of `ForgedFlights`, so
no matrix has a row for it.

`ReplayLaneSpecTests` flies the lane dry. `RetouchedFlightsTests` also puts the depot back in its place: then its ghost is
drawn only where it was recorded. The dry replay (`ReplayProbe`) asks for that stretch now, as the scenes do.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-163-depot-moved-and-recorded-again-loop | operator by the calibration discipline (stock-minimal) | FLOWN GREEN 2026-12-29: `2026-12-29_1952` PASS (174 s, lane of 313398eb32; the depot stood 1,745 m from its recorded place). The first flight, `2026-12-29_1922`, was INVALID at the first watch, 0.4 s after a jump, while the ship on the pad still settled (`NOT_WHILE_MOVING_OVER_SURFACE`); each jump now lands 5 s before its watch. One launch: the log names the moved depot, a far watch of its ghost starts 98 s after the undock, 61 s after its own recording ended, and another goes over the start of its second recording with no jump | D9 fast-forward |
