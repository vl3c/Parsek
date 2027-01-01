# MINE-20: a launched miner stays one mission and is offered as a route after a look at another ship

todo MINER-ROUTE-NOT-OFFERED, found in the owner's playtest of 2026-12-31. The fault hangs on a fresh
rollout, so the lane launches the miner from the editor: new save `miner-pad-neighbour`. MINE-12 (the
miner in the background) is re-pinned in the main document: its window is now kept, not discarded.
MINE-21 is the other half: the flights an older version already saved as two missions. Its host
`depot-route-two-missions` is the flown `depot-route-recorded` with its one flight cut in two. All three
are to be flown on the fixed build.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-20-launched-miner-looks-at-another-ship | operator by the calibration discipline (stock-minimal, `miner-pad-neighbour`; tag `pending-flight`) | **FLOWN ONCE 2027-01-01 (build 612759238), red on 4 of 15 patterns:** two pins 0.02 s too late, the launched miner's radiators off (0.07 Ore instead of about 3), and a real fault, fixed since: no run manifest after the switch back, so the ore had no witness. To be flown again. A miner launched on the pad mines, the player switches to a loaded ship of another saved flight for ten minutes and back, then the miner docks, unloads and undocks. Gates: the switch away saves the flight with its harvest window and a complete run manifest, the switch back goes on with the same mission, and the one mission is an eligible route from the space center | D14 kerbin, sandbox, scene-flight, scene-ksc, scene-editor, warp-rails |
| MINE-21-route-of-a-flight-saved-as-two-missions | operator by the calibration discipline (stock-minimal, `depot-route-two-missions`; tag `pending-flight`) | **FLOWN ONCE 2027-01-01 (run `2027-01-01_0019`): launch, dock and delivery right, red on a wrong pin** (its reload stayed within the session, which never reads routes from the save). The reload now goes through the main menu; to be flown again. A save whose launch is in one mission and whose dock is in the next. Gates: the later mission makes a route from the space center out of both, the route stands after a reload, launches and docks at the times LSD-19 flew for the uncut flight, and delivers the same fuel | D14 kerbin, sandbox, scene-flight, warp-rails |
