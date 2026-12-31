# MINE-20: a launched miner stays one mission and is offered as a route after a look at another ship

todo MINER-ROUTE-NOT-OFFERED, found in the owner's playtest of 2026-12-31. The fault hangs on a fresh
rollout, so the lane launches the miner from the editor: new save `miner-pad-neighbour`. MINE-12 (the
miner in the background) is re-pinned in the main document: its window is now kept, not discarded.
Both are to be flown.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-20-launched-miner-looks-at-another-ship | operator by the calibration discipline (stock-minimal, `miner-pad-neighbour`; tag `pending-flight`) | **AUTHORED 2026-12-31, NEVER FLOWN.** A miner launched on the pad mines, the player switches to a loaded ship of another saved flight for ten minutes and back, then the miner docks, unloads and undocks. Gates: the switch away saves the flight with its harvest window and a complete run manifest, the switch back goes on with the same mission, and the one mission is an eligible route from the space center | D14 kerbin, sandbox, scene-flight, scene-ksc, scene-editor, warp-rails |
