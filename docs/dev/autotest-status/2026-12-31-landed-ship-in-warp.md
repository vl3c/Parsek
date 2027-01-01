# MINE-2, MINE-19 and WSP-1: what a landed ship costs its recording in high warp

Written 2026-12-31, last changed 2027-01-01 (todos WARP-FLICKER-FLOODS-RECORDING and WARP-STANDING-SHIP-POINT-PER-STEP, PR #4228).
MINE-2 (its row is in `../autotest-status.md`) now pins the points and snapshots of its hour at 1000x; it passed on this change
(`2026-12-31_2312`: 22 points, 4 periodic snapshots for the hour). MINE-19 is the owner's own miner, where SystemHeat's coolant
loop makes the radiators swing; its commit cuts a flooded recording (todo WARP-FLICKER-SPLIT-FREEZE). WSP-1 shows the same hold
with stock parts on a stock copy.

MINE-19's first flight (`2027-01-01_0208`, main 15389d6e) was PARSEK-FAIL(expectation) because its premise was not met: both drills
had switched themselves off 0.4 s after the load, and the radiators swing only with the drills and the converter on. The lane now
starts the drills before the warp. What that flight did show:

- the 40,000 s at 1000x took 49 s without one `Frame gap:` and added 23 points and no part event; 4 snapshots, 3 of them
  periodic, 11.5 ms on average;
- the commit cut the recording of 24,684 part events 7 times in 0.1 s; stop and commit together made one gap of 1.22 s;
- saves took 0.46 s and 0.62 s before the warp, 0.25 s after it, and 0.12 to 0.41 s later on;
- the jump to a minute before the load took 41.7 s, with the replay drawn on the way, so old glow events are walked in short
  runs: the one rate-limited line said 144, and the pin of 1,000 or more was wrong.

The second flight (`2027-01-01_0511`) had the drills on and passed. Six radiators swung and were held: 3,186 changes held, 12 written,
settled at Cold. The warp added 25 points and 44 events and had no frame gap; the save after it took 0.24 s. The commit cut 7 times in
0.1 s and made one gap of 1.24 s, with a full garbage collection in it. Both drills stopped after the load and again after the warp, with
`by-itself status='no ground contact'`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MINE-19-hot-radiators-high-warp-steam | operator (calibration discipline; steam-mirror, operator-local fixture `hot-miner-minmus`) | **LIVE-PROVEN 2027-01-01: `2027-01-01_0511` PASS on 466673f6, 552 s, on its second flight** (the first is above). 40,000 s at 1000x while recording with the drills on: the radiators' glow is held (`Part state swings back and forth`) and settles, the save after it adds under 1,000 points and 1,000 part events, at most 19 periodic snapshots; then the recording that was flooded before the fix commits, and a Mission Rewatch jumps back into it and passes over old glow events | none |
| WSP-1-swinging-parts-in-warp | nightly (stock-minimal, `eva3-pad-3crew`) | **LIVE-PROVEN 2027-01-01: `2027-01-01_0506` PASS, attempt 1, 89 s, on 466673f6** (each settled with one written change). A stock lamp and a stock engine glow switched at each of 200 physics steps of 1000x while the pad ship is recorded: both are held, at most 20 events each and 60 points, and each ends in its last state at the time it began. Needs no mod and no Steam copy | D14 kerbin, sandbox, scene-flight, warp-rails |
