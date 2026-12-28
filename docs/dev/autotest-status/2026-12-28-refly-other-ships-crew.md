# RF-32: the crew of the ship you do not fly again is alive when it comes back

The proof of REFLY-STRANDED-CREW-CAN-DIE. The host and the hop are RF-27's, with crew respawn switched off and
2100 s spent in the Re-Fly, so that stock's 2000 s for a missing kerbal run out before the merge.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-32-refly-a-part-while-the-crewed-ship-waits | operator by the calibration discipline (stock-tree; tag `flown`) | **LIVE-PROVEN 2026-12-28** (`2026-12-28_1638`, 341 s, on 0832ad0957). Without the fix (`2026-12-28_1627`, 8e326afd4) PARSEK-FAIL as expected: the pilot was set Missing at the start of the Re-Fly and Dead at the merge's load, and the ship's spawn was given up. A CS Flea Probe drops its probe stand on the pad, hops, lands and is recorded for 40 minutes with its pilot aboard; the stand is re-flown for 2100 s and merged. The pilot is never set Missing or Dead, and the ship comes back with the pilot at the end of its recording. | D5 controlled-decoupled-child, D9 rewind-to-separation |
