# Loops land on Gilly and Minmus; every launch of a re-aimed loop has room

FFL-21 (todo REAIM-LANDING-ARRIVAL-TURN, PR 3682) loops a made-up flight straight down to Gilly, a moon that turns by itself, for three launches: both edges and the landing place. Green on its first flight, `2026-12-24_1419`, and again on the version joined with main and PR 3677, `2026-12-24_1533` (39d41c5aa, 332 s; the largest step at an edge 0.0031 of the 0.0050 allowed).

LP-10 (Gilly) and LP-5 (Bop) move their stops: launch 0 of LP-10 no longer jumps at Eve's edge and arrives 79 hours later, its edge there is read too, launch 1 comes 90 s earlier; launch 1 of LP-5 comes 633 s later at Jool and launch 2 27 s earlier. Both flew green on it: LP-10 `2026-12-24_1426`, LP-5 `2026-12-24_1433`. LP-13 (PR 3677) stays green on the joined version, `2026-12-24_1539`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-21-kerbin-gilly-landing | operator (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-gilly-direct-landing`; LIVE-PROVEN 2026-12-24; tag `flown`) | **RE-TIMED 2026-12-24 AND GREEN AGAIN: `2026-12-25_0009` PASS** (8ddf9e6fc, 305 s; the largest step at an edge 0.0044 of the 0.0050 allowed, 372 km at Eve on launch 3) (rule G7, each window flies its own path: all three launches now arrive later and none waits at Eve's edge). **LIVE-PROVEN 2026-12-24: `2026-12-24_1419` PASS** (9185b752a, first flight, 333 s, six edges clean). A made-up flight from the pad straight down to Gilly, looped for three launches: the edges of Kerbin and Eve clean, and a far watch beside the ship onto its landing place on a moon that turns by itself. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, eve, gilly, scene-flight, sandbox |
