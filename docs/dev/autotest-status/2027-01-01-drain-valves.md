# DRV-1: fuel let out through a drain valve stays out after a rewind

Todo DRAINED-FUEL-BACK-AFTER-A-REWIND and DRAIN-VALVE-VENTS-NOTHING-ON-A-REPLAY, flight recorder design 4.19. New seam
button `PartAction button=drainvalve` and the craft `Drain Tank` in `fresh-sandbox`. Two valves on opposite sides of the
tank push the ship nowhere, so the recorded valves, and not a changed orbit, are what keeps the visit.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| DRV-1-fuel-let-out-through-a-drain-valve | operator by the calibration discipline (stock-minimal, `fresh-sandbox`) | **NO RESULT YET (flown 2027-01-01_1934: INVALID, the lane never recorded the visit; repaired).** A visit to a ship in orbit that only empties its tank is kept for the valve; after a Rewind to Launch both valves vent on the replay at the recorded moments, and the ship that comes back after the last one shut has an empty tank | D6 basic-playback, D9 rewind-to-launch |
