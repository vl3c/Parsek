# test-quality-audit-2026-12-26

Question: what do the tests added since the audit of 2026-12-22 cost, and which of them stay green when the
code they name is broken? Scope: the 1,008 test files added or changed since that audit's commit
(`3c7657f5c0`, PR #3415), read against main `67dcf0f`. One row per finding in `findings.csv`, the same
columns as before; a class with nothing to report has no row. The cost side is the todo entry
TEST-SUITE-SLOW-LOOP-TABLES.

## Screened

- Source gates: every class that reads file text, run against scratch copies of `Source/Parsek` with every
  line blank, every line behind `//`, and every file inside one `/* */`. A test red on blank and green on a
  commented copy reads comments as code. 1,293 cases are red on blank.
- "A before B" checks by `IndexOf` whose smaller side was never asserted present, early `return` in a test,
  and tests that assert nothing: found by script, then read.
- The loop and route tables: profiles of the slowest classes, for work done again by each test.

## Result

| copy | green before | green now |
|---|---|---|
| every line behind `//` | 55 | 7 |
| every file inside `/* */` | 71 | 17 |

- The 7 are the ones the audit of 2026-12-22 left on purpose (five `GrepAuditTests`, one that checks that a
  file is found, one with a comment as its subject). The other 10 drop `//` lines themselves and miss only a
  file commented out whole.
- One gate was anchored on a comment, one order check passed with the first call missing, three theories
  returned early and green when a flight was refused, one check ran twice, one test prints a cost and
  asserts nothing (it runs only on request now).
- No test was removed. The three theories over the rows of the matrices moved into the matrix classes
  (`RowChecks`); every case is still its own test.

Not covered: a gate whose text is right but whose rule is wrong, and mutations of the code behind the new
behaviour tests beyond the ones named in the todo entry.
