# Stand-ins only for a kerbal who is at home and booked: one new lane, five older ones changed

The rule is the owner's of 2026-12-29 (game actions design 9.4.1): after a rewind a free stand-in comes for a kerbal who is
at home but booked for a later saved flight, and stays until that kerbal is real again. Nobody comes for one who is away.

- New: RF-41. Its log patterns pass a made-up log of the new rule and red on two made-up logs of the old one.
- Pinned again and flown green (`2026-12-29_2019`, `_2023`, `_2033`, `_2035`): RW-2 (the stand-in now comes at the rewind, not at the commit), KD-1 (he covers the
  kerbal who will die until the death), CL-4 (its stand-in is kept over the Re-Fly's load). EVA-19 (below).
- KD-2 is changed too, flown green (`2026-12-29_2030`): the seat of the dead pilot goes to the next free one now, so the lane no longer
  seats Valentina itself and asks for the line that says so.
- RF-41 does not show rule 4 (a stand-in who was used up is not replaced) while the kerbal is still at home: its check runs
  just after his launch. A unit test has that case.
- EVA-19 asks for less than before: nobody stands in for the kerbal outside any more, so the crew swap does not look for her
  and its two lines about her (`Kept reserved EVA vessel`, `Orphan placement: ... is outside on EVA`) cannot print. What stays
  is the outcome: never removed, never Missing, nobody in her seat. The two branches are covered by unit tests only
  (`ReservedEvaLiveContinuationTests`).
- Flown green for regressions, unchanged: RW-29 (`2026-12-29_2038`), EVA-24 (`_2042`), EVA-21 (`_2045`), RW-7 (`_2048`),
  GS-9 (`_2056`). All eleven flights ran on the build of 39311c05, each on its first attempt.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-41-stand-in-only-at-home | operator by the calibration discipline (stock-tree) | **LIVE-PROVEN 2026-12-29: `2026-12-29_2015` PASS** on its first flight (213 s, 37 recordings, build of 39311c05). On `cs-career-mun4` Jebediah stays in orbit on a saved flight and nobody stands in for him; a rewind to the next ship's launch gives a stand-in to Valentina only; a rewind to his own launch gives him one, who is left on a ship of his own and is not replaced, and whose part is over when Jebediah's ship is there | D8 kerbals / recalc-engine, D9 rewind-to-launch, D12 stand-ins, D14 kerbin / career / scene-ksc / scene-ts / scene-editor / scene-flight |
