# FFL-200: a looped ship that left before the update keeps its place over a push, a save and a load

Todo TOUR-SHIP-FORGETS-A-PUSH-AFTER-A-LOAD. The save is written as 1.0.6 wrote it, with the loop running (preset family
`forged-old-loop-<flight>`). `OldLoopLaneTests` flies it dry, with nothing left in memory at the load.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-200-loop-of-1-0-6-station-pushed-save-and-load | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-old-loop-kerbin-mun-station-duna-orbit`) | NOT GREEN YET, flown dry. The first flight (2027-01-01_0329) was driver-INVALID: the load took the launch of 1.0.6 up, then the watch was asked for while the ship on the pad still settled; the lane now waits 20 s there. The ship of 1.0.6 is on its way to Duna when its Mun station is pushed by about 4 m/s; the save names its launch, the load takes it up, the ship is drawn on and comes to Duna at its own time with no step at the edge; the next launch follows the pushed station | D9 fast-forward; D11 reaim-lambert |
