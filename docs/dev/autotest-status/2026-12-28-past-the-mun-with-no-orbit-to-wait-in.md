# FFL-144: a looped flight that climbs straight past the Mun to Duna meets the Mun

A made-up flight from the pad past the Mun to Duna, whose orbit before the burn dips into the air, so it has no orbit to wait in
(part of todo LOOP-MINMUS-MISSED-BY-A-TILTED-ORBIT, "46 missed the Mun"). The lane loops it for two launches, reads that the coasts
to and from the Mun are aimed (`moonPastTheLaunchSite=aimed`) and that nothing steps at the edges of the Mun, Kerbin and Duna.
Flown green at the first attempt, 2026-12-28, 258 s: 187 s of it are the sixteen stops of 12 s (`flight_efficiency.py`). The landing past Ike with a probe or a stage let go (todo LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET) has
unit tests only; V3S flies the landing past Ike without them.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-144-kerbin-climb-past-mun-duna | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1356` PASS**, first attempt, 6a8785a73b. A looped flight past the Mun to Duna with no orbit to wait in: the Mun met on both launches, no step at any edge | D9 fast-forward; D11 reaim-lambert |
