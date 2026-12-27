# Every mission of a career is looped and checked without the game

No new lane. `CareerLoopSweepTests` (`Source/Parsek.Tests/LoopRules`) builds the loop of every mission of a save with
the product's own builder and reads what the flight view and the map would draw: 3 launches, every ship and kerbal, many
moments each and both sides of every joint. `LoopCheck` holds that to the ten checks of
`docs/dev/plans/plan-career-loop-check.md` section 2. Each answer is ok, fault, accepted with the rule named, or not
measured with the reason.

It does nothing without a save folder, so CI never needs one. From `Source/Parsek.Tests` after a build:

```
PARSEK_LOOP_SWEEP_SAVE=<save folder, or a folder of saves> PARSEK_LOOP_SWEEP_OUT=<output folder> \
PARSEK_LOOP_SWEEP_PART=0/8 dotnet test --no-build --filter "FullyQualifiedName~CareerLoopSweepTests"
```

One part of eight takes about half a minute; four can run side by side. `PARSEK_LOOP_SWEEP_ONLY=47,53` runs some
missions only. Each part writes a table with the findings (`.txt`) and JSON lines (`.jsonl`) with the event table of
each launch, recorded and live time and the ids of the ship, which the game lanes take their stop times from.

`LoopCheckTests` runs in CI on committed fixtures: a clean Mun landing passes all ten checks, and each check catches a
fault planted in the drawing (`LoopFlight.Planted`): a stretch turned by one degree, a part left out, a kerbal missing,
a launch too early, a jump of 1 km, a missed moon, a corner at an edge, a flight in half its time, a path through a
planet, a dock on the wrong side of the station.

What it cannot see: how high the ground is, how a live station is turned while the ship flies its own path beside it,
dropped stages of a loop with several copies under way, and anything only the running game does. The faults it found in
the owner's career are the entries LOOP-OWN-SHIP-TAKEN-FOR-A-LIVE-STATION to LOOP-MINMUS-MISSED-BY-A-TILTED-ORBIT in
`docs/dev/todo-and-known-bugs.md`.
