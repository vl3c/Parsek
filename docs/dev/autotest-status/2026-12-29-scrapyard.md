# PP-170: ScrapYard's used parts and build counts across a rewind

Support for ScrapYard (todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND, game actions design 3.16). The lane needs an install of its own,
`modded-scrapyard` (stock-tree plus ScrapYard, port 50880). The tries before it were INVALID:
ProbesBeforeCrew, in the install's first base and then left over in its copy, locks the Flea's pod in a career, and stock's
pre-flight dialog stopped the second launch.
The three cells of the in-game category `ScrapYard` run at its end, at the Space Center.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-170-scrapyard-parts-across-rewind | operator by the calibration discipline (modded-scrapyard) | **LIVE-PROVEN 2026-12-29: `2026-12-29_2358` PASS**, 236 s. A probe is recovered, then a Flea is built from used parts, flown and recovered. After a Rewind to Launch before both, the Flea's eight parts are held back from a ship built meanwhile, the probe and the Flea return to the store on their dates, and the build counts add up | boot facts only |
