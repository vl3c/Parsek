# PP-173: the flame of a replay fades after an engine or a thruster stops

Todo GHOST-FLAME-GONE-AT-ENGINE-STOP, found in the log of lane GEN-5. The cells hold a real part and
its ghost side by side in orbit, let the recorder's own reads write the events, and count the particles
of both after the stop. PP-119's host, on the stock install.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-173-stopped-flame-fades | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed`; tag `pending-flight`) | NOT FLOWN, authored 2026-12-29 (todo GHOST-FLAME-GONE-AT-ENGINE-STOP). Three stock engines and an RCS block are stopped beside their ghosts: the ghost holds about as many particles as the real part and loses them in the same time, a start in the middle of the fade burns on, and a jump of the clock clears the rest | D14 kerbin, sandbox, scene-flight |
