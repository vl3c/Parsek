# The multiplayer setup pages after the owner's review: RACE-21, RACE-9 and RACE-19

**No lane added; RACE-21, RACE-9 and RACE-19 owe a re-flight** (multiplayer R7-01 and R7-02, branch `mp/r7-01-setup-path-and-words`,
todo MP-CREATE-JOIN-PAGES, `docs/dev/design-competitive-multiplayer.md` 7.2).

- **A pasted folder path corrects itself (R7-01).** RACE-21's cells `CreatePagesOpen` and `JoinPagesOpen` and RACE-9's
  `SettingsPagesOpenAndClose` paste a path in quotes with a separator at its end, press Check and read the field.
  RACE-21 also asks for the line `[StartNew] Shared folder path corrected: characters=.. kept=..`. The numbers of cells are
  unchanged.
- **How to connect, said first (R7-02).** The first page of Create and of Join has four lines more. RACE-21 finds both
  texts, logs how many lines each takes (at most three and one at UI Scale 1) and checks that the pages fit at 1, 1.5 and 2; in
  its 1280x720 window the Create page scrolls at 1.5 now. At 1 the page has to be 540 units high at most, so that it fits a
  1080p screen at UI Scale 2. RACE-19 is unchanged and gives the pages as a player walks them.
- **To look at:** `r115-create-1`, `r117-join-1` and their `-scale-1-5` and `-scale-2` pictures, `r19-create-1`, `r19-join-1`.
