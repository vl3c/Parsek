# PP-173: the flame of a replay fades after an engine or a thruster stops

Todo GHOST-FLAME-GONE-AT-ENGINE-STOP, found in the log of lane GEN-5. The cells hold a real part and
its ghost side by side in orbit, let the recorder's own reads write the events, and count the particles
of both after the stop. PP-119's host, on the stock install.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-173-stopped-flame-fades | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed`; tag `flown`) | LIVE-PROVEN `2026-12-29_1812` at e2f40e6d1, 2 of 2, 201 s (todo GHOST-FLAME-GONE-AT-ENGINE-STOP). Fade, real / ghost: ion engine 0.17 / 0.19 s, Skipper 0.42 / 0.44 s, Mainsail 0.20 / 0.29 s, thruster block 0.25 / 0.27 s. The first flight `2026-12-29_1703` at 5dcce45b2 was red on the test's own count: it took particles Unity still held but nobody saw for a burning flame. Three stock engines and an RCS block are stopped beside their ghosts: the ghost holds about as many particles as the real part and loses them in the same time, a start in the middle of the fade burns on, and a jump of the clock clears the rest | D14 kerbin, sandbox, scene-flight |
