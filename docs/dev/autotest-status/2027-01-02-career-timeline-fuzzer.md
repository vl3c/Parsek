# Career timeline fuzzer: random play with time travel, checked against the owner's money rules

Unit tests only, no lane. `ReFlyValueFuzzerTests.Timeline.cs` plays random careers one step at a time:
launches, purchases, contracts (complete, fail, cancel, expire), strategies with their conversion
legs, science sent and recovered, several rewinds in a row, quicksave and quickload before and after a
rewind, and a Re-Fly followed by a rewind. After every step:

- a purchase or launch the click allows never takes funds below 0, and no step leaves funds or science
  below 0 (one shape left out: todo STRATEGY-SHARE-LEAVES-A-COMMITTED-COST-SHORT);
- nothing already earned gets smaller, and each reward and each record step pays once;
- the same timeline replayed twice, after a save and load, or up to a moment gives the same career;
- a quickload gives back the career of the quicksave.

`RouteTimelineFuzzerTests` checks after every step that a supply route leaves the ledger untouched.

Deep run: `PARSEK_FUZZ_ITERATIONS=10000`, other cases with `PARSEK_FUZZ_SEED=<first seed>`; a failure
prints its career, which `PARSEK_FUZZ_SEED=<career>` with 1 iteration replays. Unset, the timeline
test plays 60 careers in about 3 seconds.

Found and fixed with it: REFLY-MERGE-HIDES-A-LOST-CONTRACT, PARAMETER-REWARD-LOST-BY-AN-EARLIER-END,
DEBT-TAKEN-BEFORE-A-PURCHASE.

Not covered: the live patch of the stock pools (the model takes the pool Parsek would write), reward
settings that differ between timelines, contract packs and mod income, facility repairs, science labs,
reputation costs, and the recorder that captures the rows. Those need the game or their own tests.