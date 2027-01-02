# SPO-1: a ship that comes back onto wreckage, and a kerbal on the pad at the next launch

Written with the fix for SHIPS-PUT-BACK-INTO-WRECKAGE-AND-KERBALS (2027-01-02), NEVER FLOWN. One lane
at the Space Center on the committed host `root-autostrut-stack` with the new injected preset
`return-to-taken-place`; no seam verb was added. Its first flight pins what it reads (the host is a
made-up EVA snapshot), and the structure block stays report-only until then.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SPO-1-ship-returns-onto-wreckage | nightly (stock-minimal; **NEVER FLOWN**) | A landed end in the place of Debris goes beside it, a standing kerbal's place is asked for at the Space Center, and stock's launch-site clear counts and recovers a kerbal on the pad with a blank `landedAt` | none new (D6 spawn at end, D14 Space Center) |
