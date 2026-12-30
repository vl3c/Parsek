# Multiplayer: the color and the suit are picked separately (branch `mp/suit-and-color`, 2026-12-29)

No new lane. RACE-39 gives Ana the third color and the fourth suit on the page behind `Change player` (the suits are the tiles
after the four colors, so `#3` and `#8`), and Bob must see her in color 2 with a kerbal in suit 3: `Look changed: ... look=0 to 2 suit=0 to 3`,
`Ghost kerbal: look=3`. RACE-19 reads the greyed color of the first player on Join. RACE-21's cells count eight tiles, four colors
and four suits, and check that a color changes without the suit.

Not flown yet: owed are RACE-19, RACE-21 and RACE-39.
