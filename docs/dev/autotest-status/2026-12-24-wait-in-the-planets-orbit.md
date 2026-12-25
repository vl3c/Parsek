# A ship that circled round a planet before it flew on to its moon waits there for the moon

LP-16 (todo REAIM-LANDING-ARRIVAL-TURN), three launches of a made-up flight, the edges of Kerbin, Duna and Ike, and a far watch beside the ship at both ends of the wait. Green on its first flight, `2026-12-25_0056` (569078826, 766 s, nine edges clean, the largest step 0.0001 of a sphere). Its stops moved after that, because a start from the ground no longer waits at Kerbin's edge (PR 3719), so it owes one more.

LP-9 and V31T loop a recorded flight that went round Duna first: it waits there now, so their stops move and both owe a flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LP-16-kerbin-duna-orbit-ike | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-duna-orbit-ike`; LIVE-PROVEN 2026-12-25; tag `flown`) | **RE-TIMED 2026-12-25, RE-FLIGHT OWED** (no wait at the edge when leaving; the waits are 10,601, 7,715 and 16,388 s now). **LIVE-PROVEN 2026-12-25: `2026-12-25_0056` PASS** (569078826, first flight). A made-up flight that stops in an orbit round Duna and goes on to Ike, looped for three launches: the ship waits for Ike in that orbit, seen from beside it as the wait begins and ends, and the edges of Kerbin, Duna and Ike are clean. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, duna, ike, scene-flight, sandbox |
