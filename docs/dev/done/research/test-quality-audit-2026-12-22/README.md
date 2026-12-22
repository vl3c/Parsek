# test-quality-audit-2026-12-22

Question: which xUnit tests in `Source/Parsek.Tests` stay green when the code they name is broken?
Scope: the 1,201 test files written since the audit of 2026-09-14, split over three readers
(`findings-0.csv` to `findings-2.csv`), then their leftovers and the older files
(`findings-3.csv`). One row per finding, all four with the same columns; class-level work and tests
with nothing to report have no row.

## Screened

- The new files: read, with mutations in scratch copies of the source (a guarded line commented out,
  a method emptied). A row says whether it was mutated or only read.
- Source gates, new and old: the 539 classes (13,746 cases) that read any file text, run against three
  scratch copies of `Source/Parsek`: every line blank, every line behind `//`, every file inside one
  `/* */`. A test red on blank and green on a commented copy reads comments as code.
- "A before B" checks: every `IndexOf` comparison in the project whose smaller side was never
  asserted present (IndexOf -1 passes).
- Negative log checks: every `DoesNotContain(logLines, ...)` literal that is nowhere in the mod.
- Early `return` in a test: missing fixtures, opt-in probes, platform guards.

## Result

| file | rows | fixed, added or removed | kept or left | reported on |
|---|---|---|---|---|
| findings-0.csv | 109 | 100 | 9 | |
| findings-1.csv | 167 | 161 | 6 | |
| findings-2.csv | 148 | 103 | 8 | 37 |
| findings-3.csv | 312 | 304 | 8 | |

The 37 rows reported by findings-2 and the two dead log checks left by findings-0 are closed by
findings-3 or were already fixed on the branch.

findings-3 in numbers:

- Source gates blind to commented-out code after the first three lists: 151 tests on `//`, 269 on
  `/* */` (the 151 among them). Now 7 and 8. They read through `SourceTextCache` and the cached strip
  in `SourceScanText`.
- Missing fixture passes as SKIP: 14 tests fail now (6 `ReflyARecordedFixtureCodecTests`, 8
  `LoopedDockFlightFixTests`); four more were already fixed.
- Order checks: 8 tests fixed; the other reported ones already assert the first call.
- Negative log checks on dead text: 15 rows, five moved to the live wording, the rest removed
  beside a positive check that stays.
- Two duplicates deleted: `SettingsWindowPresentationTests.DefaultsButtonTooltip...` (survivor in `SettingsWindowTextTests`) and `MapLineGhostVisibilityTests.WalkInclusion_VisibleGhost...` (survivor `GhostTrajectoryPolylineBuildTests.WalkInclusion_PrimaryHiddenSecondaryLive_WalkSecondaryOnly`, same inputs and asserts).

## Left

- 8 gates stay green on commented source on purpose: five `GrepAuditTests` count raw lines as their
  `.ps1` does, one checks that a file is found, one has a comment as its subject, one pins a hash of
  stripped text.
- Tests that only prove "does not throw", and manual probes behind an environment variable.

Not covered: a gate whose text is right but whose rule is wrong, the older non-gate tests
(audited 2026-09-14), and gates that are red on the commented copy for one check while another
check in the same test is still blind.
