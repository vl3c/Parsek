# SPO-1 and eleven older lanes: a ship that comes back must never be put into another one

The flights of the fix for SHIPS-PUT-BACK-INTO-WRECKAGE-AND-KERBALS and
HELD-SHIPS-AND-CHAIN-TIPS-SPAWN-UNCHECKED (PR 4310), on commit 7fea24440a, two again on aab2c5a4b9. SPO-1 is new: one lane at
the Space Center on the committed host `root-autostrut-stack` with the injected preset
`return-to-taken-place`. The other eleven pass the places the fix changed.

Ten PASS: RLH-10 (`2027-01-02_0626`), RLH-8 (`_0630`), KSS-2 (`_0632`), RSC-3 (`_0635`), RSC-5
(`_0636`), RSC-23 (`_0637`), CI-19 (`_0639`), RSQ-5 (`_0642`), OSC-1 (`_0645`), SB-1 (`_0647`).

Two PARSEK-FAIL(expectation) by the lane, not by the game; both repaired:

- SPO-1 (`2027-01-02_0619`). The ship went 30 m beside the wreckage, the kerbal's place was asked for and
  the pad counted four. Two pins were guesses, and `LaunchSiteProbe` left the recovery's summary window
  open, behind which stock waits with the launch. The verb closes it through its own button now (only
  behind the Space Center's proceed button; the lines of LS-1, LS-2 and LS-4 are as before), and the
  lane also reads the launched ship in flight with no Bill on its pad. It launches the one-part Settings Probe
  instead of the Jumping Flea, because no kerbal is free to fly a pod there.
  Flown again (`2027-01-02_0802`): every step as designed, red only by the order of two log lines in one pattern, which
  is corrected and read over that log.
- EX-2 (`2027-01-02_0624`). Its ship spawned at once, rightly: since PR 4252 an end is asked for part by
  part, and the preset held the two ships only in the box around three far-apart parts. The new preset
  `single-point-hold-columns` has a part in the Kerbal X Probe at every spot of the search, proven by a
  unit test over the host's own ships. No other lane waits on such a box: SPW-11 shares the old shape
  and reads a spawn, and the arms of RSC-23 and RSC-24 are real parts where they say.
  PASS on it (`2027-01-02_0804`, 83 s): blocked at all 30 spots by the Kerbal X Probe, the ship waits with its ghost.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SPO-1-ship-returns-onto-wreckage | nightly (stock-minimal; `2027-01-02_0802` as designed, red by the order of two log lines in the lane, corrected) | A landed end in the place of Debris goes beside it, a standing kerbal's place is asked for at the Space Center, and stock's launch-site clear counts and recovers a kerbal on the pad with a blank `landedAt` before the next ship is built there | none new (D6 spawn at end, D14 Space Center) |
