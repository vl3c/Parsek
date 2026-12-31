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
The clock part was taken out of the change and the test brings its own gauge.

Second flights, both red: KEY-4 (`2026-12-30_1812`) passed every key at the Space Center, then stopped at
the text field because Unity hides a key from Input while a field has the keyboard. KEY-5
(`2026-12-30_1814`): the first `.` reached stock and stock kept 1x, about 1 s after the ship came off
rails; it refuses warp above 0.1 g. The test now waits for a calm ship and first steps the warp once
without the block.

Third flights, both green on the PC at `db016f68a5`: KEY-4 (`2026-12-30_1827`) and KEY-5
(`2026-12-30_1829`). In flight the ship read 0.0003 to 0.0012 g. Open: why stock kept 1x at that first key
of `2026-12-30_1814`, which logged no g force. The key had reached stock's own `TimeWarp.Update`, and all
that decides from there is stock's, with or without a window.

KEY-3's first flight was green on main `a1bed5a2` (`2026-12-31_0145`), alone on the PC with the real mouse.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| KEY-4-warp-keys-window-block-ksc | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-30: `2026-12-30_1827` PASS attempt 1** (61 s). In-game `WarpKeys` category at the Space Center: under a window's click block `.` `,` `/` step and stop the warp, the stock warp gauge stays blocked, a text field and another lock keep the keys | D14 sandbox / scene-ksc / warp-rails |
| KEY-5-warp-keys-window-block-flight | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-30: `2026-12-30_1829` PASS attempt 1** (59 s). The same category in flight, on a ship in orbit | D14 sandbox / scene-flight / warp-rails |
| KEY-3-warp-keys-over-parsek-windows | operator by the calibration discipline (stock-minimal; tag `flown`; moves the mouse, flies alone) | **LIVE-PROVEN 2026-12-31: `2026-12-31_0145` PASS attempt 1** (66 s). The same keys with the real pointer on the main window at the Space Center and in flight | D14 sandbox / scene-flight / scene-ksc / warp-rails |
