# LF-2: the first run after a rewind is proven by either of two engine lines

Test only, no C# change. `LF-2-loop-armed-rewind-first-run-real` was PARSEK-FAIL on
`2026-12-27_1946`: after rewind #1 it wants the loop's first run built as an ordinary ghost and read that
from `phase=MeshSpawned ... reason=ghost-created`. The engine writes that line only when all 27 parts fit
into one frame's build budget. In that run 24 of 27 did, so the next frame found the ghost placed, hid it
by distance (584 km from the active vessel) and wrote
`phase=GuardSkip ... ghostIndex=0 ... reason=hidden-by-zone_distance=584350m` instead. Parsek did the same
as in every green run.

The two first-run patterns now take either line, between the first rewind's mark and the first run's
completion. The second line is written on the ordinary in-range path only
(`GhostPlaybackEngine.RenderInRangeGhost`); a loop copy's reads `loop-hidden-by-zone`, so a first run that
the engine skips still fails the lane. Checked on archived logs: `2026-12-23_0707`, `2026-12-25_2352` and
`2026-12-27_1946` match every required pattern, and with both lines taken out of the log the two patterns
fail.

Flown: `2026-12-28_0105` PASS, attempt 1, 144 s, build b9494249c2 (main 2970a8f1bd plus this change), DLL
sha256 prefix f153dbae1749f811. That run took the second line too (584283 m), so the new branch of the
pattern is proven live. The lane's row is in `../autotest-status.md`. Nothing is owed.
