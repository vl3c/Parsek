# A crash closes for Re-Fly once its crew has flown again: two new lanes

The rule is the owner's of 2026-12-29 (rewind design 1.8, rule 10): a kerbal who was aboard at the separation and has been on
a saved flight since closes that flight for good, and the crew list says so before he is seated. Neither lane has flown; both
run on `cs-career-mun4` with the committed crafts `CS Flea Probe` and `Jumping Flea`.

- The log patterns of RF-46 pass a made-up log of the new rule and red on one of the old rule. Those of RF-47 red on a
  made-up log of a rule that reads the names in the saved ship instead of who sat there.
- Counts of saved recordings are windows, to be read on the first flight.
- Not flown: a kerbal who left the ship alive (a crew mod), and the seat a crew mod gives. Unit tests only
  (`SlotInteractionSealTests`, `CrewModPatchTests`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-46-crash-closes-when-its-pilot-flies-again | operator by the calibration discipline (stock-tree) | **NEVER FLOWN**, authored 2026-12-29. Jebediah dies after a separation and comes back; the editor seats Valentina, his row carries the note, the player seats him, his new flight is saved, and the Re-Fly of the crash is refused with his name | D5 controlled-decoupled-child, D8 kerbals, D9 refly-gate, D12 crew-death-in-flight, D14 kerbin / career / scene-ksc / scene-editor / scene-flight |
| RF-47-a-stand-in-flying-does-not-close-the-crash | operator by the calibration discipline (stock-tree) | **NEVER FLOWN**, authored 2026-12-29. The same crash, then a rewind to its launch; his stand-in flies another ship to orbit past the separation and is saved, and the Re-Fly of the crash still starts, then is discarded | D5 controlled-decoupled-child, D8 kerbals, D9 rewind-to-launch / rewind-to-separation, D12 crew-death-in-flight / stand-ins, D14 kerbin / career / scene-ksc / scene-editor / scene-flight |
