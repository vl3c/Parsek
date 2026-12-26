# RF-24: Seal and Stash on a ship that ended safely, whose launch is several recordings

Authored 2026-12-26 (todo SEAL-ON-A-LANDED-SHIP-DOES-NOTHING), not flown yet. The host is MDK-0's save: one launch in five
chained recordings that ended in orbit round Minmus, with its probe's slot open. The lane counts the Fly and Seal
buttons of the Missions window at the Space Center before the seal, after it, after a save and a cold load, after `StashSlot` from
the save before the seal, and after sealing that. The rules themselves are held by `UnfinishedFlightStashHandlerTests` and
`SupersedeCommitTests`; two rewind points for one ship and a Re-Fly sealed by its merge are held by those alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-24-seal-and-stash-on-a-cut-launch | operator by the calibration discipline (stock-minimal; `minmus-dock-ship-recorded`) | **NEVER FLOWN** (todo SEAL-ON-A-LANDED-SHIP-DOES-NOTHING). Seal takes both buttons off a safely ended ship's row and the save keeps it; a launch recorded in several pieces shows Fly and Seal on its row, before and after `StashSlot`, and Seal closes it again | D9 seal-stash-fly, unfinished-flights-stash; D14 sandbox, scene-ksc |
