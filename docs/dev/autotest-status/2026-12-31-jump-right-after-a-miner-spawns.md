# MINE-9: a jump right after a miner has become real

MINE-9 jumps an hour with a miner that Real Spawn Control has just put into the world. It was green on
`2026-12-31_1418` and red on `2026-12-31_1558` with the same code for this: stock switches the drills off
for want of ground contact in some flights and not in others (todo
JUMP-RIGHT-AFTER-A-SPAWN-LOSES-THE-MINING). With the fix it was green on `2026-12-31_1635` (d77b15e5), but
the drills were still on at the jump, so that flight proves nothing about it. The lane now presses Stop on
the drills right before the jump and requires that the jump starts all four again
(`restored=4 alreadyOn=0 ... when=time jump`). No new lane.

MINE-7, which reads the same restart, is green on d77b15e5: `2026-12-31_1639`.

Owed: MINE-9 with the Stop press; MINE-8 and PP-155 once each.
