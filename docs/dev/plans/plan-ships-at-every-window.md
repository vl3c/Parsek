# A ship at every transfer window

Step 7 of `plan-one-launch-planner.md` (section 4.4). Rules: `docs/dev/route-and-loop-rules.md`, "How often
a route sends a ship" and G6 (owner, 2026-12-24): only trips from one planet to another overlap, one ship per
window, at most 20 of one flight at once; everything round one planet stays one ship at a time.

State: loops BUILT 2026-12-24 (todo LOOPS-SHIP-AT-EVERY-WINDOW), lanes FFL-28 and FFL-30 green, all three to fly again on new stops. Routes
keep one ship at a time until the second part below is built.

## What the game did without it

A flight longer than the time between two windows left at every k-th window (`ReaimWindowPlanner.Plan`:
cadence = k windows, k = whole windows that hold the flight and its wait). Dres was every 2nd, Jool every 3rd,
Eeloo every 5th, a long flight to Moho every 3rd.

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
  and grows with time. A route needs it for its cursors, cycle ids and cargo under way (part 2).
- k above 20: every m-th window is flown, m = ceil(k / 20), with ceil(k / m) ships.
- Ships beside the first exist only on today's rules (`LaunchSettings.LaunchesFromEveryWindow`), only for a
  flight that may have several at once (`OneShipAtATime` off: every loop, no route yet) and only for a unit
  aimed anew between planets with a fixed window spacing. A flight past several planets draws each launch anew
  and a faithful one has no windows: both keep one ship.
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

What it costs, measured with 18 ships of 12 rows each (the recorded Moho flight, before the whole turns it waited
round the Sun were left out): the loop clock answers the 216 rows in about 0.5 ms for a whole pass (one answer kept
per unit), and a rebuild of the units takes about 0.4 s, which happens when a loop is switched on or changed and after
a commit.

## Routes (part 2, not built)

The route clock reads all ships of its unit and counts launches by `g`:

- the last dock reached = the highest g such that every earlier g has docked too;
- a window's dock, launch, undock and end come from ship `g mod ships`, launch `g div ships`;
- crossings of several ships in one tick are taken in time order;
- cycle ids use `g`; a saved cursor counted in ship 0's launches is multiplied by the number of ships at the
  hand-over, as the reserve change did it before (`RouteOrchestrator.ReconcileCursorClock`);
- "every N" counts windows, so N = 2 on a flight of 3 windows has two ships under way;
- a launch is checked for room at its own launch time, with every ship under way counted
  (the full destination rule).

Until the clock does this a route keeps one ship (`LaunchSettings.OneShipAtATime`).

## Order of the work

1. The ships in the builder, their rows, all scenes: loops between planets. BUILT.
2. Routes: the clock in g, deliveries, hold, countdown.
