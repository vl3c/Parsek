# RF-33: a part let go on the pad, flown again; RVT-1 now demands the kept first half second

RF-33 is a reading lane for the todo REFLY-PAD-PART-SINKS-DURING-THE-HOLD: nobody had seen the fault,
and its flight shows that a part standing on the pad does not sink, so nothing was built. RVT-1 asks for 38 rows after the merge instead of 37 or 38, since the cut just after the
separation always works now (todo REFLY-CUT-REFUSED-JUST-AFTER-THE-SEPARATION). RVT-1 (`2026-12-29_1601`) and RW-11
(`2026-12-29_1605`, unchanged contracts) are green with the fixes. In RW-11 the two fins are debris that no recording covers, so their refunds carry the part's id
(todo REFLY-PAYS-CLEANED-UP-DEBRIS-TWICE).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-33-refly-a-part-let-go-on-the-pad | operator by the calibration discipline (stock-tree) | **LIVE-PROVEN 2026-12-29** (`2026-12-29_1628`, 128 s). A CS Flea Probe stands on the pad for 15 s, lets go of its probe stand without starting and is saved; the stand is re-flown from the split and must come through the load in one piece where it was let go. It is stored LANDED, loads at exactly the stored height and settles 1.4 cm | D5 controlled-decoupled-child; D9 rewind-to-separation |
