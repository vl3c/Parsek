# A ship at every transfer window

Step 7 of `plan-one-launch-planner.md` (section 4.4). Rules: `docs/dev/route-and-loop-rules.md`, "How often
a route sends a ship" and G6 (owner, 2026-12-24): only trips from one planet to another overlap, one ship per
window, at most 20 of one flight at once; everything round one planet stays one ship at a time.

State: loops and supply routes BUILT 2026-12-24 (todo LOOPS-SHIP-AT-EVERY-WINDOW). Lanes owed: FFL-28 to FFL-30
for loops, FFL-50 and up for routes. Open: a route whose stops lie far apart still leaves windows out (todo
ROUTE-STOPS-FAR-APART-SKIP-WINDOWS), see "Next" below.

## What the game did without it

A flight longer than the time between two windows left at every k-th window (`ReaimWindowPlanner.Plan`:
cadence = k windows, k = whole windows that hold the flight and its wait). Dres was every 2nd, Jool every 3rd,
Eeloo every 5th, a long flight to Moho every 18th.

## The idea: k ships

One unit that launches every k windows becomes k units, the ships of the flight, each launching every k
windows, each one window after the one before. The unit of a ship is an ordinary loop unit with one ship at a
time, so every hold, turn, aim and landing wait works in it unchanged (`MissionLoopUnitBuilder.Ships.cs`).

- Ship 0 is the recorded flight's own unit, as built before. A run under way when the game is updated keeps its
  clock.
- Ship j is the same build once more, from a time half a window before its own first window
  (`UnitTiming.From(..).AsTrial()`). It is not a shifted copy of ship 0's result: aims, holds and the pad day are
  worked out for its own windows.
- Launch number of the whole flight: `g = n * ships + j` for launch n of ship j (`FlightShips`). It is unique
  and grows with time. A route counts by it (part 2).
- k above 20: every m-th window is flown, m = ceil(k / 20), with ceil(k / m) ships.
- Ships beside the first exist only on today's rules, only for a unit aimed anew between planets with a fixed
  window spacing (`WindowsPerLaunch`), and for a route only once it has said from when they count (part 2). A
  flight past several planets draws each launch anew and a faithful one has no windows: both keep one ship.
- A ship whose build fails or disagrees with ship 0 on cadence, members or window leaves the flight with ONE
  ship, and one log line says why. Fewer ships would leave at uneven distances and count wrong.
- A loop that ran before today's timing began had one ship. Its further ships leave from the change of timing
  on, so none is found in the middle of a flight that nobody saw start.

## The ships on screen: rows of their own

Every consumer finds a ghost by its row in the committed list, and much state is kept per recording id or chain
id. So a further ship gets rows of its own: shallow clones of the flight's recordings, chain, branch points and
tree with the suffix `#ship<j>` on their ids, placed after the last committed row (`Recording/PlaybackRows.cs`).
The clones share the recorded data and are never saved, listed, spawned, scored or recorded into.

- `PlaybackRows.All` is the committed list itself while no flight has several ships, so every other save runs
  the same code on the same object.
- Positional readers (ghost engine, map, Tracking Station, Space Center, watch) read `All`. Everything that asks
  what happened in the career, searches an id or writes, keeps the committed list. `ShipRowId.Recorded` gives
  the recorded id behind a row's id.
- The row of a ship that has not left yet is not drawn; it never plays as a first run.
- A commit appends a real row and so moves the ships' rows up by one. Rows that move, come or go are announced
  through the committed list's own notifications, so the state a scene keeps by row index moves with them or ends.
- One owner builds ships and rows together (`MissionLoopUnitBuilder.Build`), so flight, map, Tracking Station
  and Space Center agree.

What it costs: the 18 ships of the Moho flight are 216 rows; the loop clock answers them in about 0.5 ms for a
whole pass (one answer kept per unit), and a rebuild of the units takes about 0.4 s, which happens when a loop
is switched on or changed and after a commit.

## Routes (part 2, built)

Which routes: `RouteBackingMission.MayHaveFurtherShips`. The trip has to go round the Sun, from one planet or one of
its moons to another. Everything round one planet keeps one ship, a trip between two of its moons too, although that
one is aimed anew at windows as well (owner, 2026-12-24).

**From when.** The further ships of a route wait for a word from the one who counts the launches
(`LaunchSettings.ShipsFollowTheFirst`): `Route.ShipsFromUT`, saved as `shipsFromUT`, set by
`RouteOrchestrator.CountFurtherShips` once the unit runs today's timing.

- A route that starts: its loop anchor, so the ships follow the first launch.
- A route that ran with one ship until now, or is loaded from an older save: from the change or the load on. Its ship
  under way finishes first. The cursors are settled on the clock of the one ship before they count in `g`
  (`ReconcileCursorClock`), so no window is paid twice.
- A launch number from before that has no ship (`RouteLoopClock.HasShip`). Its windows pass and bring nothing.

**The clock.** The unit that a route counts by is that of the whole flight (`LoopUnit.OfFlight`, built by
`TryBuildFlightForSelection`); the scenes draw the units of the single ships.

- The last dock reached is the highest g such that every earlier g has docked there too
  (`RouteLoopClock.NewestDockedShipLaunch`). A ship that docks before an earlier one waits for it.
- A window's launch, hold, descent and dock are asked of the ship that flies it (`UnitOfLaunch`).
- Docks and launches of all ships and routes are taken in time order in one queue, at any warp.
- "Every N" counts the windows of all ships together: N = 2 delivers at every second window. The ships between fly
  empty, as on a route with one ship.

**Who leaves** (`RouteOrchestrator.Launches.cs`). Each launch is checked at its own time: some stop has to have room
that the cargo of every ship under way will not fill, and the start station has to have the cargo.

- A ship that stays home is remembered by its launch time (`HeldLaunch`) until its own next launch, k windows later.
  Until then the scenes leave out that ship's unit alone (`RouteLaunchGate.HoldsBack`, `Mission.StayedHome`,
  `MissionLoopUnitBuilder.WaitingOwners`); the others stay drawn.
- "Send once" and a pause after this run end with the first ship to dock. While it flies, a launch that comes up is
  not sent (`HeldLaunch.NotSent`): its window counts neither as held nor as delivered, also when the player takes the
  pause back.
- A changed "every N" owes the windows after the change, at any warp, also with a run under way
  (`Route.CursorSeedFromUT`). A run that was not flown counts as done at all its stops, so none starts at a later stop.

**Limit: stops far apart.** A run is known by one id, `cycle-(completed + skipped)`, so the docks of two runs must not
come in turns. A route with several stops therefore keeps its ships apart by the time from its first to its last
recorded dock, rounded up to whole windows with a quarter of one to spare for docks that move a little
(`PlannedShips`, `Mission.RouteStopsApartSeconds`). With all stops within about three quarters of a window a ship leaves
at every window; else at every 2nd or 3rd, or the route keeps one ship.

## Next: a list of runs under way

The route keeps a list of its runs under way, each with its cycle number and its run id, instead of one run id from
Completed + Skipped. The docks of several runs may then come in any order, and `PlannedShips` needs no limit for the
stops (todo ROUTE-STOPS-FAR-APART-SKIP-WINDOWS).

## Order of the work

1. The ships in the builder, their rows, all scenes: loops between planets. BUILT.
2. Routes: the clock in g, deliveries, hold, countdown. BUILT.
3. The list of runs under way.
