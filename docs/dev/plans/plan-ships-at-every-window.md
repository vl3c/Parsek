# A ship at every transfer window

Step 7 of `plan-one-launch-planner.md` (section 4.4). Rules: `docs/dev/route-and-loop-rules.md`, "How often
a route sends a ship" and G6 (owner, 2026-12-24): only trips from one planet to another overlap, one ship per
window, at most 20 of one flight at once; everything round one planet stays one ship at a time.

## What the game does without it

A flight longer than the time between two windows leaves at every k-th window (`ReaimWindowPlanner.Plan`:
cadence = k windows, k = whole windows that hold the flight and its wait). Dres is every 2nd, Jool every 3rd,
Eeloo every 5th.

## The idea: k lanes

One unit that launches every k windows becomes k units ("lanes"), each launching every k windows, each one
window after the one before. A lane is an ordinary loop unit with one ship at a time, so every hold, turn, aim
and landing wait works in it unchanged.

- Lane 0 is the unit as built today. A run under way when the game is updated keeps its clock.
- Lane j is the same build with its first window moved j windows on (`UnitTiming.OnLane`). It is not a shifted
  copy of lane 0's result: aims, holds and the pad day are worked out for its own windows.
- Launch number of the whole flight: `g = n * lanes + j` for launch n of lane j. It is unique, grows with time
  and names the run in a route's cursors, cycle ids and cargo under way.
- k above 20: every m-th window flies, m = ceil(k / 20), with ceil(k / m) lanes.
- Lanes exist only on today's rules (`LaunchSettings.FollowsEarlierRules` off) and only for a unit re-aimed
  between planets with a fixed window spacing. A flight past several planets draws each launch anew and a
  faithful one has no windows: both keep one ship.
- A lane whose build disagrees with lane 0 on cadence or members is dropped with all lanes above it and one log
  line; lane 0 always flies.

## The ships on screen: copy rows

Every consumer finds a ghost by its row in the committed list, and much state is kept per recording id or chain
id. So a lane gets rows of its own: shallow clones of the flight's recordings, chain, branch points and tree
with the suffix `#ship<j>` on their ids, placed after the last committed row (`PlaybackCopies`). The clones share the
recorded data and are never saved, listed, spawned, scored or recorded into.

- `PlaybackCopies.Rows` is the committed list itself while no flight has lanes, so every other save runs the
  same code on the same object.
- Positional readers (ghost engine, map, Tracking Station, Space Center, watch) read `Rows`. Everything that asks what
  happened in the career, searches an id or writes, keeps the committed list.
- A copy's row whose lane has no ship under way is not drawn; it never plays as a first run.
- A commit appends a real row and so moves the copies' rows: the rows are taken down and built again at the
  new place (`PlaybackCopies` raises the change, each scene drops the ghosts of the old rows).
- One owner builds lanes and rows together (`MissionLoopUnitBuilder.Build` with `PlaybackCopies`), so flight,
  map, Tracking Station, Space Center and the route clock agree.

## Routes

The route clock reads all lanes of its unit and counts launches by `g`:

- the last dock reached = the highest g such that every earlier g has docked too;
- a window's dock, launch, undock and end come from lane `g mod lanes`, launch `g div lanes`;
- crossings of several ships in one tick are taken in time order;
- cycle ids use `g`; a saved cursor counted in lane 0's launches is multiplied by the lane count at the
  hand-over, as the reserve change did it before (`RouteOrchestrator.ReconcileCursorClock`);
- "every N" counts windows, so N = 2 on a flight of 3 windows has two ships under way;
- a launch is checked for room at its own launch time, with every ship under way counted
  (the full destination rule).

Until the clock does this a route keeps one ship (`LaunchSettings.LaunchesFromEveryWindow`).

## Order of the work

1. Lanes in the builder, copy rows, all scenes: loops between planets.
2. Routes: the clock in g, deliveries, hold, countdown.
