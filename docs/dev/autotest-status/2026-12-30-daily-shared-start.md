# The daily tier starts the game once for up to eight lanes

No new lane. `tier_runner.py --tier daily` now passes `--shared-boot` (rules:
`../plans/plan-harness-shared-boot.md`); no other tier does.

- **The trial, 2026-12-30** at `90d65de380` on a leased `stock-minimal` copy: the 23 daily lanes that may
  share (of 41) in three game starts of eight at most, once in id order and once reversed. 23 PASS both
  times, no `LEAK SUSPECT`. Every lane's checks read as in its last flight alone.
- **Time.** 8 min 43 s and 10 min 20 s, against 23 min 37 s for the same lanes' last flights alone.
- **Three lanes flew again alone by rule**, `S0.12`, `S0.14` and `ASR-3`, each because an earlier lane had
  already printed a line it forbids. All three PASS alone.
- **One difference, inside its lane's window:** `ASR-9` saved 3 recordings in the reversed order (2 or 3
  allowed).
- **Memory.** The six KSP processes peaked at 4.1 to 4.4 GB of working set, eighth lane included.
- **A planted defect** (the timeline opens at its top, not at now) in a boot of six lanes: `TL-2`, lane 5,
  read red there, flew again alone and was red again (`shared=PARSEK-FAIL alone=PARSEK-FAIL`). The four
  lanes before it and `TL-3` after it PASS.
- **The tally.** The first flight of a lane that flies again alone writes a `summary.txt` line that ends
  with `mode=shared-boot-provisional`; the runner counts the lane once, by its flight alone.
