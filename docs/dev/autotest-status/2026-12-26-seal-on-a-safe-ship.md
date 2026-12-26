# RF-24: Seal on a ship that ended safely stays pressed

Authored 2026-12-26 (todo SEAL-ON-A-LANDED-SHIP-DOES-NOTHING). The host is RF-25's: the orbiting upper stage of the injected B9
split, whose crashed booster keeps the rewind point. The lane reads the Recordings tab before the seal, after it, after a save
and a cold load, from the save before the seal, and after `StashSlot` and a second seal. PASS on `2026-12-26_1813` (88 s): two
`Fly` and two `Seal` with the offer, one of each (the booster's) without it. The counts are pinned from that flight.

Its first form flew twice on `minmus-dock-ship-recorded` (`2026-12-26_1758`, `2026-12-26_1801_a2`, both INVALID seam-timeout:
`ExitToMainMenu` works only from flight). That host proves nothing about the main ship anyway: it earned milestones after the
separation, so it is offered nothing. No committed save has a safely ended launch in several pieces that earned nothing after
the split and was not docked with later, so that shape is held by `UnfinishedFlightStashHandlerTests` alone, and two rewind
points for one ship and a Re-Fly sealed by its merge by those and `SupersedeCommitTests`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-24-seal-on-a-safe-ship | operator by the calibration discipline (stock-minimal; `gloops-airshow` + `rewind-b9`) | **PASS `2026-12-26_1813`** (todo SEAL-ON-A-LANDED-SHIP-DOES-NOTHING). Seal takes Fly and Seal off a safely ended ship's row and the save keeps it; the save before the seal offers them again; Seal closes a stashed slot | D9 seal-stash-fly, unfinished-flights-stash; D14 sandbox, scene-flight |
