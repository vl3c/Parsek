# MINE-9: a jump right after a miner has become real

MINE-9 jumps an hour with a miner that Real Spawn Control has just put into the world. It was green on
`2026-12-31_1418` and red on `2026-12-31_1558` with the same code for this: stock switches the drills off
for want of ground contact in some flights and not in others (todo
JUMP-RIGHT-AFTER-A-SPAWN-LOSES-THE-MINING). With the fix it was green on `2026-12-31_1635` (d77b15e5), but
the drills were still on at the jump, so that flight proves nothing about it. The lane now presses Stop on
the drills right before the jump and requires that the jump starts all four again
(`restored=4 alreadyOn=0 ... when=time jump`). No new lane.

With the press it is green on `2026-12-31_1654` (19d81a44): `restored=4 alreadyOn=0 missing=0 when=time jump`,
and LiquidFuel 0.2180 before the jump and 0.6728 after it, where the red run stayed at 0.2180.

MINE-7 and MINE-8, which read the same restart, are green on d77b15e5: `2026-12-31_1639` and
`2026-12-31_1644`. PP-155 (a mod's drills) flies last; its run is named in PR 4217.
