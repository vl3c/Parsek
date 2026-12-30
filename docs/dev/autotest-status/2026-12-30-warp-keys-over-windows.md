# KEY-3, KEY-4 and KEY-5: the time warp keys while a Parsek window has the mouse

Todo WARP-KEYS-OVER-PARSEK-WINDOWS. KEY-4 and KEY-5 set a window's click block themselves, under the name
ClickThroughBlocker keeps for the open main window, and fly on an ordinary lease. KEY-3 puts the real
pointer on a real window, so it moves the mouse and flies alone; it flies at a UI scale of 0.8, where
Parsek's own lock follows the pointer (at scale 1 ClickThroughBlocker waits for a click, which no seam op
makes). All three post real keys to KSP's window (`MenusKey op=press` takes Comma, Period and Slash since
this change).

First flights of KEY-4 (`2026-12-30_1757`) and KEY-5 (`2026-12-30_1759`), both red on the lanes' own
assertions before any key was pressed: stock never stops the Space Center clock for a lock
(`SpaceCenterMain.onInputLockModified` is never subscribed), and FLIGHT had no active warp gauge to find.
The clock part was taken out of the change and the test brings its own gauge. Owed: the flights of the
corrected lanes.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| KEY-4-warp-keys-window-block-ksc | operator by the calibration discipline (stock-minimal; tag `pending-flight`) | Not green yet. In-game `WarpKeys` category at the Space Center: under a window's click block `.` `,` `/` step and stop the warp, the stock warp gauge stays blocked, a text field and another lock keep the keys | D14 sandbox / scene-ksc / warp-rails |
| KEY-5-warp-keys-window-block-flight | operator by the calibration discipline (stock-minimal; tag `pending-flight`) | Not green yet. The same category in flight, on a ship in orbit | D14 sandbox / scene-flight / warp-rails |
| KEY-3-warp-keys-over-parsek-windows | operator by the calibration discipline (stock-minimal; tag `pending-flight`; moves the mouse, flies alone) | Not flown. The same keys with the real pointer on the main window at the Space Center and in flight; a key typed into a mission name box changes no warp | D14 sandbox / scene-flight / scene-ksc / warp-rails |
