# EVA-29: the view through a kerbal's eyes stays with him

Todo KERBAL-EYES-OUTSIDE, step 2, design `docs/dev/design-far-watch.md` 7.12. One new lane, and four older ones with new presses, since V now
has one stop for each kerbal in a cabin and the view goes with him. The in-game category `CabinView` keeps its 2 cells; the first also looks from
the second seat of every cabin with two kerbals.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-29-rewatch-stays-with-the-kerbal | operator by the calibration discipline (stock-minimal) | NOT FLOWN, authored 2026-12-28. In a Mission Rewatch and in a near watch V goes from Valentina's eyes to Bob's in one cabin; the view goes out of the hatch with Bob to his own ghost and back to his seat when he boards | D5 eva-branch; D14 kerbin, sandbox, scene-flight |

Changed, not flown since: EVA-28 (the view follows him when he leaves the outside seat, was: the normal view), IVA-1 (four presses, was three),
IVA-2 (the view goes with Valentina to the lab and with Bob to the pod, was: the normal view), HUL-1 (five presses, was four).
Not covered by a flight: a watched loop whose kerbal climbs out, and a separation with him aboard (unit tests only).
