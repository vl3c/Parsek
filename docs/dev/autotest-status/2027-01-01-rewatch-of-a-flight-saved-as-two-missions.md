# MRW-35: a Mission Rewatch of a flight saved as two missions goes on to its docking

Authored with the one row for such a flight (todo REWATCH-STOPS-BEFORE-THE-LATER-MISSIONS, rewatch design 17).
No committed fixture with such a flight keeps a launch save, and a rewatch needs one, so the lane flies the shape on
MRW-31's host: the tug recorded and committed, 16 s unrecorded, recorded again into the docking. The patterns are written
from the mod's own format strings and were run against lines built from them; a log of the old behaviour (no coast at the
first mission's end, the end countdown there) fails them. Run 2027-01-01_1909 was red on a fault of the mod, fixed in the
same PR: the tug carries nothing, and two missions of such a ship were not joined. The flight has 3 recordings.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-35-rewatch-a-flight-saved-as-two-missions | operator by the calibration discipline (stock-minimal, `dkn-drift-dock-lko`) | **PASS 2027-01-01_1942** (206 s; `flights=1 missions=2`, hand-over at UT 387.9). A flight saved as two missions is one row in the Missions window; the rewatch of its launch stays on the coasting tug over the unrecorded seconds, goes on with the second mission and through the docking with the held-back station, with no end countdown before the flight's end; the return leaves the docked ship once, careerCompare clean | D14 kerbin, sandbox, scene-flight, scene-ksc |
