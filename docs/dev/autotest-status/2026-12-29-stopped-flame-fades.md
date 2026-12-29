# PP-173: the flame of a replay fades after an engine or a thruster stops

Todo GHOST-FLAME-GONE-AT-ENGINE-STOP, found in the log of lane GEN-5. The cells hold a real part and
its ghost side by side in orbit, let the recorder's own reads write the events, and count the particles
of both after the stop. PP-119's host, on the stock install.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-173-stopped-flame-fades | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed`; tag `pending-flight`) | NOT GREEN YET (todo GHOST-FLAME-GONE-AT-ENGINE-STOP). First flight `2026-12-29_1703` at 5dcce45b2: PARSEK-FAIL, 1 of 2. The ion engine (0.19 s real, 0.20 s ghost) and the thruster block (0.27 s and 0.29 s) agree; the real Skipper still counted particles 12 s after its stop, its ghost faded in 0.44 s. The cells now count what is on the screen and write what still hangs. Three stock engines and an RCS block are stopped beside their ghosts: the ghost holds about as many particles as the real part and loses them in the same time, a start in the middle of the fade burns on, and a jump of the clock clears the rest | D14 kerbin, sandbox, scene-flight |
