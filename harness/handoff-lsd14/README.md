# LSD-14-route-round-trip-docked-wait: what is ready and what is left

Files here (uncommitted, none is in the worktree):

- `LSD-14-route-round-trip-docked-wait.toml` -> `harness/scenarios/`. Filled with PREDICTED numbers
  (STY-0's log values and one orbit of 699,746 m). Regenerate it from the fixture, step 3.
- `RouteRoundTripStayLaneTests.cs` -> `Source/Parsek.Tests/`
- `make_lane.py` + `lane.toml.in`: fill the spec from the cell's dump and check every pattern. Stay here.
- `drafts/RDK-5-origin-redock-route.toml`, `drafts/RDK-6-station-flown-redock-route.toml`: section 2.
- `dryrun/`: the stand-in (`Lsd14StandIn.cs`) and its dump (`dp/lsd14.txt`). Not for the repo.

What was run: the cell passes on a stand-in built in memory from `bdock-redock-transfer-recorded`
(five laps put into the dock at B, the last dock given to Station A), all but its `AssertFlight`,
which holds STY-0's own UTs. All 28 required and 20 forbidden patterns were checked with
`re.search` against that dump plus the game's lines written after their C# format strings, and
again with the predicted numbers. All three specs pass `hlib.validate_spec`. Nothing has flown.

## Steps

1. Bring `harness/fixtures/saves/station-stay-recorded` into the branch.
2. Copy the cell in, build, run it with a dump folder:
   `PARSEK_LANE_LINE_DUMP=/tmp/lsd14 /tmp/rt.sh <worktree> 1 RouteRoundTripStayLaneTests`.
   It writes `/tmp/lsd14/lsd14.txt` also when an assertion fails.
3. `python3 /tmp/lsd14/make_lane.py /tmp/lsd14/lsd14.txt <worktree>/harness/scenarios/LSD-14-route-round-trip-docked-wait.toml`.
   It must end with `0 bad`.
4. Read the "Look at first" list below, then the table.
5. `python -m unittest` over `harness/lib`: tier note, counts, catalog. Fly it.

## Look at first

- `MoveScan`, entry `0:`. It must read `rung1,DockedLaps-5` (or -4). The stand-in had B 3.5 s off at
  the first launch, of 5.24 s allowed. If the fixture is past that, the entry reads `rung4`, the
  spec's `rung=1` patterns fail, and the wait can be hundreds of laps. Then take the smallest move of
  B whose entry reads `rung1,DockedLaps-5`, set it in `Compute` with `MoveB`, and add LSD-12's
  `SetVesselOrbit op=phase` step before `activate`.
- `RecordedLaps`. The mission warped five laps from the warp's start, so the stretch on rails may
  read just under five. With 4: one lap stays docked (about 1957 s), the return dock is one lap later
  and the second launch one start-station lap later. The generator covers it and adds a 50x warp.
- `coastBack=[..]` in the `station ladder: base=` line. The return coast is about one lap. It read
  `none: UnusableInput` on the stand-in. If it is a real coast and `Waits` holds a `CoastLaps`
  too, the generator pins it as it stands; correct the header's text.
- The docked wait is about 13 s and the save falls 3 s into it. The cell fails under 8 s.

## Values to recompute from the fixture

| Value in the spec | Name in lsd14.txt | Derived now as |
|---|---|---|
| docks and undocks (header, `dockUT=`, `returnDockUT=`) | DockAUT, UndockAUT, DockBUT, UndockBUT, ReturnDockUT | 465.15, 471.50, 647.03, 10445.50, 12638.23, STY-0's log |
| `stay=[..]` | StayStartUT, StayEndUT, StayLapS, RecordedLaps | 653..10440, 1957.06, 5: the start and end are GUESSES |
| `T_S`, `T_D` | PeriodA, PeriodB | 1957.06 both |
| `firstWaits=`, `waits base=` | Waits, NextWaits and the schedule line | `DockedLaps@653.00 -5x1957.06s` |
| `firstLaunch=`, `launchUT=` (2 s either way) | LaunchUT, Rung | 471.50 + 11 x 1957.06 = 21999.19, rung 1 |
| warps 22170 / 22178, `runUT=` of stop 0 | DockBAtUT | launch + 175.53 = 22174.72 |
| save at dock + 3 s, warp 22218 | DockedToUT, SaveUT | dock + 13.2 = 22187.88 |
| warps 24376 / 24385, `runUT=` of stop 1 | ReturnDockAtUT, RunS | launch + 12166.73 - 5 laps = 24380.61 |
| `next cycle=1 .. ut=` (3 s either way) | NextLaunchUT, NextRung | launch 1 + 2 x 1957.06 = 25913.32 |
| warps 26084 / 26093, `runUT=` of cycle 1 | NextDockBAtUT | launch 2 + 175.53 = 26088.85 |
| `carrierId=`, the census row's id | OutLegId, ReturnLegId | open patterns: any id |
| Ore 60/15, 40/30, 45/30, 25/45 | Origin, Stops | 20 out of A, 15 to B, 5 back to A |
| the save and the load | WaitsAfterLoad, LaunchAfterLoadUT, ReturnDockAfterLoadUT | equal to the values before |
| activation at UT 20760 | constant `ActivateUT` (cell), `ACTIVATE` (generator) | save UT 20750 + 10 |

The predicted spec cannot be flown as it is: its census pattern takes any ghost, and `stay=` is a guess.

## Suites to re-pin in the fixture's commit

- `harness/lib/test_saveparse.py` RECORDED_FIXTURES: a row (10 recordings).
- `Source/Parsek.Tests/RecordingLayoutFixtureSweepTests.cs`: the name in the fixture list.
- `Source/Parsek.Tests/SplitRulePins/rows-v1..v4.txt`, `alignment-v4.txt`: `PARSEK_SPLIT_PINS_WRITE=1`
  with `SplitRuleFrozenProofTests` and `SplitRuleV4FixtureAlignmentTests`; new rows only.
- `ReaimLandingCensusTests`: the unit count and digest.
- `MeasuredOrbitTests.FixtureGate_EveryMeasuredCoastAgreesWithTheCheckpointBesideIt`.
- `harness/fixtures/saves/README.md`; the producing lane's harvest note, tag and status row.

Suites that walk every fixture with no row of their own (run, expect green): `OptimizerRepeatPassSweepTests`,
`OptimizerLayoutEquivalenceTests`, `CommittedRowImmutabilityTests`, `OptimizerBurnCutsPhase0Tests`,
`SplitRuleV4Phase0Tests`, `GhostSeamHandoverTests`, `OrbitArrivalTurnFixtureTests`,
`DescentTriggerDirectPathHazardTests`, `ReaimEccentricWindowMeasurementTests`, `TreeClaimsOwnProbeTests`.

In the lane's commit: the tier note in `harness/lib/test_hlib.py`, the row and counts in
`docs/dev/autotest-status.md`, `python harness/tools/lane_catalog.py`, the one-wait plan's 3b row, the todo entry.

# 2. The two smaller lanes

Both are RDK-1's drive (the redock lane built on LSD-5's create and send-once): seal, create, one Send, TimeJump
to 7000, Ore read-back. No cell: they pin no computed UT. Their patterns match lines written after
the C# format strings only; no route was built from such a flight here.

| | RDK-5-origin-redock-route (T6.1) | RDK-6-station-flown-redock-route (T6.6) |
|---|---|---|
| Fixture, lane | `bdock-origin-redock-recorded`, RDK-3 | `bdock-station-flown-recorded`, RDK-4 |
| Must show | two docks at the start depot are one visit; the run starts at the LAST undock; one stop at B | the dock the station flew is read from the ship's side and is the same stop at B |
| Cargo windows | A 50 loaded, A 25 loaded, B 75 delivered | A 25 loaded, B 25 delivered, B 10 back |
| `Route visits:` | `windows=3 visits=2 folded=1`, netLoad 75 | the same, `sides swapped`, netDelivery 15 |
| Ore A, B, tug at the save | 150, 75, 0 | 50, 15, 10 |
| After one run | A 75, B 150 | A 35, B 30 |
| Save UT, recordings | 3900, 10 | 3960, 10 to 12 |

These are the producing lanes' header numbers; those headers call them derived, not measured. To finish:
bring the fixture in, compare the Ore, the save UT and the recording count with the green run's
result, copy the draft to `harness/scenarios/`, and make the same re-pins and lane-commit edits as above.
TimeJump 7000 needs the first dock at B before it: the first launch is at most one lap (1957 s) after the
send, plus the hop. If the hop is over about 1,000 s, raise it.
