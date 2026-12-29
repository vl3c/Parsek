# EVA-29: a rewatch through the eyes of a kerbal outside his ship

Todo KERBAL-EYES-OUTSIDE. One lane, two halves: the new in-game category `KerbalEyes` (2 FLIGHT cells) checks on every suit that the
head leaves the picture and comes back, and draws what he sees of himself to `kerbal-eyes.png`; then SEAT-1's flight with a walk after
it is watched in a Mission Rewatch with V on his eyes, on foot, seated and walking. `Rewatch op=probe check=look` now also turns the
head of a kerbal outside.

Flown once, green, 194 s, under the number EVA-28 (another branch had it too, so this lane took the next free one; only the name
changed). Pictures looked at: ahead, down and left on foot, seated and walking are what he sees, with his own arms and legs and no
helmet; the two views from outside show him whole beside the pod, small, because the watch stands 30 m off before and after his eyes.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-29-rewatch-through-his-eyes | operator by the calibration discipline (stock-minimal) | LIVE-PROVEN `2026-12-28_1716` before step 2, its new end not flown yet. V goes from Horizon to the eyes of the watched kerbal and to Free; the view waits under the map, stays his when he takes the outside seat and goes with him when he gets up (step 2) | D5 eva-branch; D14 kerbin, sandbox, scene-flight |
