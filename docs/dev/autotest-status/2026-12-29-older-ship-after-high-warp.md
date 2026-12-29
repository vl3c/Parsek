# FFL-153: the older of two looped ships under way is there again after a jump, a high warp and a load

Two launches of a made-up flight are on their way round the Sun after Moho. Until this branch a time jump, a warp above 50x, a load
and the Tracking Station each left only the newest of them (todo LOOP-OLDER-SHIP-GONE-AFTER-HIGH-WARP). The lane does all four and
asks each time for the older one. First flight `2026-12-29_0823`: red on two false alarms of the map tracer, which held one launch to
the other (repaired in the same branch), and on patterns written for a warp with the map open, where no ghost is hidden.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-153-older-ship-after-high-warp-and-load | operator by the calibration discipline (stock-minimal) | PASS `2026-12-29_0927`, 154 s. The older launch of a looped ship gets its ghost and its map icon back after a time jump, 1,000,000 s of high warp, a load in flight and in the Tracking Station | D9 fast-forward, D11 reaim-lambert, D14 kerbin, eve, moho, scene-flight, scene-map, scene-ts, sandbox |
