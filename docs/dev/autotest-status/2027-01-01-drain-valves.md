# DRV-1 and DRV-2: fuel let out through a drain valve stays out after a rewind

Todo DRAINED-FUEL-BACK-AFTER-A-REWIND and DRAIN-VALVE-VENTS-NOTHING-ON-A-REPLAY, flight recorder design 4.19. New seam
button `PartAction button=drainvalve` and the craft `Drain Tank` in `fresh-sandbox`. Two valves on opposite sides of the
tank push the ship nowhere, so the recorded valves, and not a changed orbit, are what keeps the visit.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| DRV-1-fuel-let-out-through-a-drain-valve | operator by the calibration discipline (stock-minimal, `fresh-sandbox`) | **READ, REPEAT OWED (2027-01-01_1954: every step right in the game, red only on a lane pattern that refused an id with dashes; repaired, camera moved closer).** A visit to a ship in orbit that only empties its tank is kept for the valve; after a Rewind to Launch both valves vent on the replay at the recorded moments, and the ship that comes back after the last one shut has an empty tank | D6 basic-playback, D9 rewind-to-launch |
| DRV-2-valve-is-the-only-thing-used-on-a-parked-ship | operator by the calibration discipline (stock-minimal, `fresh-sandbox`) | **PASS on its first flight (2027-01-01_2002).** A ship no saved flight owns, switched to in flight, whose tank is only emptied: the recording that starts at that change says the player opened the valves, and the flight is kept | D1 auto-record-first-mod-switch |
