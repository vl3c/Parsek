# RF-33: a part let go on the pad, flown again; RVT-1 now demands the kept first half second

RF-33 is a reading lane for the todo REFLY-PAD-PART-SINKS-DURING-THE-HOLD: nobody has seen the fault, so it
flies before any fix. RVT-1 asks for 38 rows after the merge instead of 37 or 38, since the cut just after the
separation always works now (todo REFLY-CUT-REFUSED-JUST-AFTER-THE-SEPARATION). RW-11 is owed a flight with
unchanged contracts: its two fins are debris that no recording covers, so their refunds now carry the part's id
(todo REFLY-PAYS-CLEANED-UP-DEBRIS-TWICE).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-33-refly-a-part-let-go-on-the-pad | operator by the calibration discipline (stock-tree) | **AUTHORED 2026-12-29, never flown.** A CS Flea Probe stands on the pad for 15 s, lets go of its probe stand without starting and is saved; the stand is re-flown from the split and must come through the load in one piece where it was let go. The saves `rf33-01-loaded` and `rf33-02-settled` show how far it sank | D5 controlled-decoupled-child; D9 rewind-to-separation |
