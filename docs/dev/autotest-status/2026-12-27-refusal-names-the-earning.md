# LAB-10 and RF-L1: the refusal names the lab earning again

2026-12-27, branch `refusal-names-lab-earning`. No lane added. Both lanes were red in the sweep of older lanes on 09c260a2c7:

- The refusal named a `MilestoneKindAchieved` row. That was a small Parsek fault (todo REFUSAL-NAMES-THE-CREW-KIND-ROW), fixed on this
  branch; the patterns accept only `ScienceLabEarning` now.
- One more recording file lies in the save, because the lab goes on in a new segment after the load at the gate: count 3.

Both flew green on the first attempt with the fix: `2026-12-27_0509_LAB-10-lab-refly-supersede`, `2026-12-27_0511_RF-L1-bank-then-retire-refused`.
