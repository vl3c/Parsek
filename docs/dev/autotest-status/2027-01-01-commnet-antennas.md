# PP-187: CommNet Antennas Extension beside its replays

Branch `agent/project-thread-9s72lr`, todo COMMNET-ANTENNAS-EXTENSION. Host `eva2-lko-crewed` on `modded-parts`,
which gains the pins `commnetantennasextension` (2.1.9) and `remotetechredevantennas` (0.1.1). The pictures
compare the six antennas as built, the three that fold in their end state and on the way. The in-game cell
`ModAntennas` compares the signal stock gives each real antenna with its replay's, and the dish of a recording
with the real one, as it starts, out and folded in again (place, turn and size).

First flight `2027-01-01_2131` (commit 99fea15f): FAIL on `RTGigaDish1` alone, by a rule of this branch that showed a
folded dish open; the real one stands folded. The rule is taken back. All ranges were right, and the pictures of the
other five antennas match, as built, out and in motion. Second flight
`2027-01-01_2218` (commit 1760b781): PASS, 359 s, 12 of 12 picture cases match, `wrong=0` in the cell.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-187-part-parity-commnet-antennas | operator by the calibration discipline (modded-parts) | **LIVE-PROVEN 2027-01-01** (`2027-01-01_2218` PASS attempt 1). Pictures report-only; the batch gates (1 cell) | D14 kerbin, sandbox, scene-flight |
