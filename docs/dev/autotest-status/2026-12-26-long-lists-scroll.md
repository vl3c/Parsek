# LLS-1: what the Timeline, the Kerbals flights and the Recordings tab cost a frame in a big career

Written 2026-12-26 (todo LONG-LISTS-DRAW-EVERY-ROW). MWS-1's sibling on the same save: it times the three lists at the top,
then scrolls each to the middle and to the end with a picture. It gates that at most 99 rows of each are drawn; the frame times
are read by hand against the same flight on main, which times all three at the top and stops at the first Kerbals `scrollY`
step. The list lines also carry `passKbAvg` / `passGcs`, for LIST-WINDOW-HITCH-EVERY-5-S. `op=state key=scrollY` works on the
Kerbals window and on the Recordings tab for it.

Readings, average ms a frame (longest), 551 recordings:

- `2026-12-26_2251`, PASS, build 1d086da74e: no window 16.8; Timeline top 17.0 (61.6), middle 16.8, end 16.8; Recordings top
  17.3 (63.8), middle 17.5 (57.4), end 16.8; Kerbals (37 rows) 16.9.
- `2026-12-26_2256`, main 67dcf0f, before the change: Timeline top 49.1 (297.1), Recordings top 58.1 (131.1).
- Memory a pass, from `passKbAvg` of the first run: Recordings about 970 KB with 2 clean-ups inside its passes, Timeline 33 KB,
  Kerbals 5 KB. The kept tree and row texts of 2026-12-27 are to be read on the next flight.
- MWS-1 with them: `passMsMax` still 154 to 160 in each 5 s, `passGcs=0`. The cause was the Rewatch buttons' disk check
  (todo LIST-WINDOW-HITCH-EVERY-5-S); its fix is to be read on the next flight, with the new `rowMsMax`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LLS-1-long-lists-scroll-steam-career | operator (calibration discipline; steam-mirror, operator-local fixture `steam-c1-save42`; LIVE-PROVEN 2026-12-26; tag `flown`) | **LIVE-PROVEN 2026-12-26: `2026-12-26_1938`, `2026-12-26_2011` and `2026-12-26_2251` PASS.** The Timeline, the Kerbals flights and the Recordings tab draw only the rows in view and still scroll to their last row; the frame time with each open is read against the one with no window. | - |
