# test-quality-audit-2026-09-14 - research directory layout

Baseline `4aedb0a1a`. Headline document: `docs/dev/test-quality-audit-2026-09-14.md` (its appendix
carries the full file map). Plan and phase status line: `docs/dev/done/plans/test-quality-audit.md`.

Committed, top level:

- `rubric.md` (frozen review rubric), `calibration-2026-09-14.md` (pilot agreement),
  `phase1-summary.md`, `phase2-summary.md`, `coverage-opportunities.md` (D3 narrative).
- `test-inventory.csv` (D1, one row per test method, written only by `tools/merge_fragments.py`),
  `findings.csv` and `issue-register.csv` (D2; the register is the same rows sorted by severity),
  `coverage-opportunities.csv` (D3 with triage columns), `phase2-verdicts.csv`,
  `july-crosswalk.csv`, `file-summary.csv`, `file-batches.csv`, `coverage-by-class.csv`.
- `findings/` - one linted JSONL fragment per batch (426 manifest batches + `supplement-001`);
  `findings/pilot/` holds the calibration runs and is NOT merged.
- `mutations/` - Phase 2 patches and `mutations.csv` (one row per mutation run).
- `tools/` - stdlib Python: `inventory_scan.py`, `parse_results.py`, `build_batches.py`,
  `make_workorders.py`, `lint_fragments.py`, `merge_fragments.py`, and the agent protocol
  `agent-protocol.md`.

Committed, under `work/` (small, needed to re-run or trace):

- `work/manifests/<batch>.json` - the per-batch method lists the linter checks fragments against.
- `work/workorders.txt`, `work/dispatch-prompt.md` - the Phase 1 dispatch order and the prompt
  every review agent received (with `tools/agent-protocol.md`).
- `work/phase2/` - the High set, the seeded Medium sample (three files), and the per-agent verdicts.
- `work/phase3/` - the candidate partitions, `README-agent.md` (triage instructions) and the
  per-partition ranked outputs (`ranked-*.jsonl` / `.md`).
- `work/phase4/july-refs.jsonl` - the finding/candidate -> July ID pairs folded into the CSVs.
- `work/supervisor-notes.md`, `work/metrics.md`, `work/inventory-completeness.txt`,
  `work/trx-summary.txt`, `work/non-test-files.txt`.

Ignored (large, regenerable): `work/baseline.trx`, `work/coverage.cobertura.xml`,
`work/durations.csv`, `work/batches.json`, `work/test-inventory-seed.csv`.

Regenerate:

    python tools/lint_fragments.py --manifests work/manifests --fragments findings --all
    python tools/merge_fragments.py --inventory test-inventory.csv --fragments findings --out .

(`merge_fragments.py` rewrites only the `verdict` / `register_id` columns, so the committed
`test-inventory.csv` is a valid input to itself; the seed CSV is not required.)

## Cleanup of the duplicate and vacuous rows (2026-12)

`cleanup-2026-12.csv` reconciles every test the audit marked `duplicate` (348) or `vacuous`
(258) against main `d1e14ec95`, one row per audited row: file, class, method, verdict, action,
surviving_test, note. Owner decision of 2026-12-16 (todo TEST-SUITE-SLOW-FIXTURE-SWEEPS): a
duplicate is deleted only when its twin is still on main and asserts the same or more; a vacuous
test is fixed when the fix is small and clear, else deleted when the behaviour is pinned
elsewhere; every deleted row names the test that covers it; no production code changed.

| action | duplicate | vacuous | total |
|---|---:|---:|---:|
| `gone-before` (removed by Phase B or earlier) | 198 | 109 | 307 |
| `kept-already-fixed` (Phase B or a later commit points it at production) | 2 | 116 | 118 |
| `deleted` (this pass) | 80 | 23 | 103 |
| `kept-other` (Phase B adjudication kept, folded into a Theory, or unsure) | 37 | 1 | 38 |
| `kept-not-duplicate` (pins a case its twin does not) | 31 | 0 | 31 |
| `fixed` (this pass, each with a planted mutation that turns it red) | 0 | 9 | 9 |
| total | 348 | 258 | 606 |

On the 48 test files touched, the `[Fact]` / `[Theory]` declarations went from 2,071 to 1,961
(103 deleted, 7 Facts folded into one Theory in `DiscardFateTests`, 2 into one in
`DebrisParentSamplingCeilingTests`), and the xUnit cases of their 68 classes from 2,225 to 2,122.
