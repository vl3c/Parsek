# H31's sixteenth cell: a mod's cockpit hatch and a held kerbal

Branch `claude/project-thread-l6dh7y`, todo COCKPIT-HATCH-SKIPS-THE-KERBAL-HOLD. No new lane: the
`CrewReservation` batch of H31-crew-reservation gains `CockpitHatchEva_OfAHeldKerbal_IsRefused`, so its
pin moves to `total=16 passed=12 failed=0 skipped=4`. The cell does what the hatches of FreeIva and
RasterPropMonitor do (clear `overrideEVA`, fire `onAttemptEva`, read the flag) for a free kerbal and for
one held through a test seam, then a stock EVA of the held one. Neither mod is installed. That a kerbal
is really held after a rewind is KB-5's proof. Flown `2026-12-28_1353`: PASS on attempt 1, 64 s, the tally as pinned.
