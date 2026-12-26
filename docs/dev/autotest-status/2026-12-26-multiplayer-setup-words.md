# The multiplayer setup pages after the owner's review: RACE-21 and RACE-9 changed

**No lane added; RACE-21 and RACE-9 owe a re-flight** (multiplayer R7-01, branch `mp/r7-01-setup-path-and-words`,
todo MP-CREATE-JOIN-PAGES, `docs/dev/design-competitive-multiplayer.md` 7.2).

- **A pasted folder path corrects itself (R7-01).** RACE-21's cells `CreatePagesOpen` and `JoinPagesOpen` and RACE-9's
  `SettingsPagesOpenAndClose` paste a path in quotes with a separator at its end, press Check and read the field.
  RACE-21 also asks for the line `[StartNew] Shared folder path corrected: characters=.. kept=..`. The numbers of cells are
  unchanged.
