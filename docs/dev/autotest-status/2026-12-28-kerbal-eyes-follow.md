# EVA-30: the view through a kerbal's eyes stays with him

Todo KERBAL-EYES-OUTSIDE, step 2, design `docs/dev/design-far-watch.md` 7.12. One new lane, and four older ones with new presses, since V now
has one stop for each kerbal in a cabin and the view goes with him. The in-game category `CabinView` keeps its 2 cells; the first also looks from
the second seat of every cabin with two kerbals.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| EVA-30-rewatch-stays-with-the-kerbal | operator by the calibration discipline (stock-minimal) | LIVE-PROVEN 2026-12-29 on its third flight (`2026-12-29_1046`, 249 s). In a Mission Rewatch and in a near watch V goes from Valentina's eyes to Bob's in one cabin; the view goes out of the hatch with Bob to his own ghost and back to his seat when he boards | D5 eva-branch; D14 kerbin, sandbox, scene-flight |

EVA-30's first flight: every step of the Mission Rewatch right. In the near watch the view was gone when Bob boarded, PARSEK-FAIL(expectation), two
faults of the mod. The first frame of his own ghost has no distance yet, which counted as far, so the far watch took over 25 m from the ship. When it
handed back, the near watch started without the view chosen with V, a hull camera or a cabin too. Both are fixed; the lane now forbids a takeover.
Its second flight (`2026-12-29_0940`) had the view right everywhere and was red on that one line: as Bob boards, his ghost has no distance for about ten
frames, and the first fix gave up after three. Now the near watch waits up to 5 s for a reading. Green on the third flight, no takeover in its log; FW-9, an ordinary
takeover at 190 km, green on the same build (`2026-12-29_1100`).

Changed and LIVE-PROVEN 2026-12-29: EVA-29 (`2026-12-29_0833`; the view follows him when he leaves the outside seat, was: the normal view), IVA-1
(`2026-12-29_0836`; four presses, was three), IVA-2 (`2026-12-29_0841`; the view goes with Valentina to the lab and with Bob to the pod, was: the
normal view), HUL-1 (`2026-12-29_0846`; five presses, was four).

Changed and LIVE-PROVEN 2026-12-29: FW-2 (`2026-12-29_0944`), whose far watch now looks through Jebediah's eyes as it hands back at 150 km; the near
watch shows the same view.
Not covered by a flight: a watched loop whose kerbal climbs out, a separation with him aboard, and the view kept when a far-watched loop starts its
next lap (unit tests only).
