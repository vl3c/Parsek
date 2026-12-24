# Lane status, one file per line of work

These files are part of `../autotest-status.md`, which stays the entry point and holds every older row.
A branch that adds or flies lanes writes one new file here and nothing at the top of that one, so two
branches never write the same line and merge without a conflict.

- Name: `<YYYY-MM-DD>-<topic>.md`. Another branch's file is not edited, except the row of a lane you flew.
- First line `# <what was done>`, then a short text in the style of the old entries. No lane totals.
- No `## ` heading (`scripts/ci_docs_merge.py` compares those over a merge).
- One row for each new lane, under the header below. Its row stays here for good: when the lane goes
  green, edit the row.
- A lane of tier `operator` or `longhaul` that owes no work only a human can do says so in its Tier cell
  with the words `calibration discipline`; then it needs no entry in `REVIEWED_UNTAGGED` of `test_hlib.py`.

```
# FFL-19 and FFL-20: a base on the ground of Minmus, as a loop and as a supply route

What the lanes prove, on which commit they flew, what is still owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-19-kerbin-ground-minmus-base | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-24: `2026-12-24_1404` PASS** ... | D9 fast-forward |
```

Checked by `AutotestStatusLaneRowTests` in `harness/lib/test_hlib.py`: every committed lane has exactly
one row in `../autotest-status.md` or here, and no row names a lane that is gone.
