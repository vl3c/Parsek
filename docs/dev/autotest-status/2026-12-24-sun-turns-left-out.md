# Loops leave out whole turns round the Sun

**LP-15 authored and live-proven: a looped slow trip to Duna leaves its whole turn round the Sun out** (PR 3678, todo REAIM-SUN-STAY-CUT, `docs/dev/plans/plan-reaim-two-arc-trips.md` step 6). `duna-slow-trip-recorded` was refused by the re-aim and stepped 322 spheres; its row in `SituationMatrixTests` meets every rule now.

**LH-1, LH-3, LP-6, FFL-3 and FFL-13 re-authored and green** (step 5 of the same plan). Every loop aimed from a burn round the Sun has new launches, so every stop moved; LH-3 and LP-6 also stop over the instant the turns are left out, where nothing may move. The stops are computed from the real unit (`ReplayLaneSpecTests`, `ReaimKeptFirstLegLaneSpecTests`, `LoopHandOverLaneSpecTests`).

- LP-15 `2026-12-24_1456`, LH-1 `2026-12-24_1503`, FFL-3 `2026-12-24_1505`, FFL-13 `2026-12-24_1509` and LP-6 `2026-12-24_1516` PASS at 2eaee987c; LH-3 `2026-12-24_2201` PASS at 528604e93.
- Red before that: LP-6 `2026-12-24_1325` on the last digit of its own `leftOut=` pattern. LH-3 `2026-12-24_1336` and `2026-12-24_1448` on two real faults, both fixed: a probe left round Kerbin moved 2,554 km on the map at that instant, and then its icon stood 1,066 km off its orbit for that one frame.
- LH-3 has one stop more since, over the instant laps round Duna are left out (todo LEFT-BEHIND-SHIPS-MOVE-AT-A-LAP-CUT): PASS `2026-12-24_2309` attempt 1 (471 s, e70329b4e), both launches clean.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LP-15-slow-duna-trip-three-launches | operator by the calibration discipline (stock-minimal, `duna-slow-trip-recorded`; LIVE-PROVEN 2026-12-24; tag `flown`) | **LIVE-PROVEN on its first flight 2026-12-24: `2026-12-24_1456` PASS attempt 1** (249 s, 2eaee987c): on every launch Kerbin's edge 8 m off, Duna's at most 0.0015 of a sphere (71 km). Authored the same day (todo REAIM-SUN-STAY-CUT). Loops TOF-1's slow trip to Duna, 1.6 turns round the Sun with no burn on the way, for three launches one window apart: the whole turn is left out, both edges on each launch, and on the first one a stop over the instant where the turn is left out. Flown headless in `ReplayLaneSpecTests`. | D9 fast-forward; D11 reaim-lambert; D14 kerbin, duna |
