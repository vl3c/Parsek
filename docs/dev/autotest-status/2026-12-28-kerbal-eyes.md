# EVA-28: a rewatch through the eyes of a kerbal outside his ship

Todo KERBAL-EYES-OUTSIDE. One lane, two halves: the new in-game category `KerbalEyes` (2 FLIGHT cells) checks on every suit that the
head leaves the picture and comes back, and draws what he sees of himself to `kerbal-eyes.png`; then SEAT-1's flight with a walk after
it is watched in a Mission Rewatch with V on his eyes, on foot, seated and walking. `Rewatch op=probe check=look` now also turns the
head of a kerbal outside. Owed: the first flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-28-rewatch-through-his-eyes | operator by the calibration discipline (stock-minimal) | NOT FLOWN, authored 2026-12-28. V goes from Horizon to the eyes of the watched kerbal and to Free; the view waits under the map, stays his when he takes the outside seat and gives the normal view back when he gets up | D5 eva-branch; D14 kerbin, sandbox, scene-flight |
