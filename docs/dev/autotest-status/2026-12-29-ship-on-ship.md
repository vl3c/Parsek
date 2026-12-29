# SOS-1: a ship that stood on another ship stands on it again after a rewind

Todo SHIP-STANDING-ON-A-SHIP-MOVED-OFF, owner ruling 2026-12-28. The new in-game category `ShipOnShip` (two FLIGHT cells)
stands a small probe on a flat tank on the grass, takes the end of its flight with the production code, removes it as a
rewind does, and lets the end-of-recording spawn put it back. The decision, the note and what carries it are xUnit
(`StandingShipTests`); only a live game has the colliders and the physics. A ship on a floating ship (a Splashed end that keeps its height) is
xUnit only.

Owed: the first flight, then the pin of the tally whole. Fly with it, since they spawn landed ships beside others: SB-1,
SB-2 and TSS-3 (two deliveries to one spot stay apart).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SOS-1-ship-stands-on-a-ship-again | operator by the calibration discipline (stock-minimal, `miner-rover-landed`; AUTHORED 2026-12-29, NEVER FLOWN) | The note at the end of a flight names the ship stood on; the end-of-recording spawn puts a two-part and a one-part probe back on it, within 0.3 m of the recorded place after 10 s, and the lower ship stays; a lower ship noted 1 m away or 1 m lower, or another ship in its place, still blocks | D14 kerbin, sandbox, scene-flight |
