# Priority of supply routes: the rule and the plan

Status: DECIDED 2027-01-01. The owner picked "Always" (21:48 his time): the depot keeps one load for the more important route all the time, with the exceptions in points 5 to 7.
Simulator tab "Shared depot" built (step B), the game too (step C), both 2027-01-01. Where the build differs from step C as planned: section 8.
Settled already: Priority is shown in Basic mode too (owner, 2027-01-01 21:27 his time).

## 1. What the owner asked for

2027-01-01 21:27 his time: "so basically if we have a high cadence route which takes all the fuel from a depot.. and a low
cadence but important route that never gets to run.. i think priority is needed; we should probably show it also in Basic UI mode".
21:27: "ok, have an agent think about its mechanics and plan accordingly".

## 2. What happens today

- Runs are checked one by one in time order. A ship leaves when its depot holds its whole load, less what ships that left
  before it still have to take (design 6.5 rules 5 and 7, `RouteOrchestrator.JudgeLaunch`).
- `DispatchPriority` decides only between two runs due at the same instant (`CompareRoutesForTick`, design 10.12). 0 is the
  default and the highest, so nobody can mark one route as important without raising the number of all the others.
- So the frequent route takes each 300 as soon as it is there, the depot never collects 2,000, and the rare ship finds too little
  at every launch. A held run is used up: for a route to Duna the next chance is a window later.

## 3. The rule, as the player meets it

1. Every route starts at 0. `+` makes a route more important, `-` less. The higher number is the more important one.
2. **One full load of the more important route stays in the depot.** A less important ship leaves only when its own load
   fits in what is above that. Each resource and each kind of stored part counts on its own; the fuel for circling is part of the load.
3. Routes with the same number are treated as today: first come, first served.
4. A ship that has left keeps its cargo, whatever its number (as built since 2026-12-24). A ship that loads at a
   depot on its way is asked when it first docks, as today, so until then it holds nothing there against a more important route.
5. **Not needed yet, so free:** in the first half of the wait for the next important ship the less important routes may use the whole depot when its tanks cannot
   hold everything at once (the cargo promised to ships on their way, every load kept there and the load that asks), or when the important route's stations
   are full. In the second half the load is kept. When the last important ship had to stay home because this depot had too little of something, that, and whatever there is still too little of, is kept all the time until one
   has left. The wait runs from that route's last launch, or from its last loading when that came later, to its next launch.
6. Nothing is kept for a route that will not fly: paused, broken, an end lost, a station moved, or no further launch after "Send once" or "Pause after this run".
   When the full load is larger than the tanks, what its stations have room for now is kept instead, and nothing when that does not fit either.
7. Nothing is kept from a route that brings the depot more of that resource than it takes: it is the one that fills it.
8. Priority works only where cargo is loaded. Who delivers first to a station stays as it is. The Space Center and mining
   starts have no depot, so nothing is kept there.
9. The waiting route says why, in its Status cell and the hover: "Depot keeps one load of LiquidFuel for 'Duna supply', the more important route".

Numbers in old saves keep their order: a route with 1 behind one with 0 shows as -1 and still comes after it. Until now that decided only a tie;
with this rule it also leaves one load of the other alone. 0 everywhere, the default, changes nothing.

### Why always, and not only shortly before the launch

Where the tanks have room, the important ship takes its 2,000 in any case, so the frequent route loses the same number of trips whether the depot saves early
or late. Saving early cannot miss the launch; saving late can, and then costs a whole window. Played through 2,500 made-up depots of each kind
(share of the flights each route makes when it has the depot for itself, important / frequent):

| Rule | Depot filled by a route | Filled by hand now and then |
| --- | --- | --- |
| Today | 34% / 98%, in half the depots the important one never flies | 42% / 92%, never in 23% |
| **Decided: always** | 97% / 54% | 91% / 50% |
| Kept only from half-way to the launch on | 86% / 66% | 80% / 60% |

In these depots, one cargo and a frequent and a rare route, the rule shuts no important route out for good (two set-ups outside them that do: section 5); the frequent one never flies in about 1%, where the tanks or the refill are too small.
The price: when the depot is nearly empty and the important launch is far off, the frequent route waits until the depot has filled up once. Then it runs as before.

## 4. Examples, played step by step

Hop: every day, 300 of fuel. Duna: every 400 days, 2,000, 300 days under way, at +1. 4,000 days, 10 Duna windows. A tanker brings 500 every 3 days where nothing else is said.

| Depot | Today: Hop / Duna | With the rule: Hop / Duna | Longest stop of Hop |
| --- | --- | --- | --- |
| **The owner's case**, tanks for 6,000 | 2,221 / 0 | 2,155 / 10 | 15 days |
| Tanks for 4,000 | 2,221 / 0 | 1,706 / 10 | 105 days |
| Tanks for 2,000 | 2,221 / 0 | 347 / 10 | 503 days: for 300 days the tanks hold what the Duna ship on its way was promised |
| Filled by hand, 2,500 every 400 days | 83 / 0 | 16 / 10 | 400 days |
| Too little comes in, 1,500 in 400 days | 50 / 0 | 16 / 5 | 620 days |
| Never filled again, 2,800 in it | 9 / 0 | 2 / 1 | then it is empty |
| A load of 7,000, tanks for 6,000 | 2,221 / 0 | 2,221 / 0 | nothing is kept |
| The same, but its station only needs 1,500 each time | 2,221 / 0 | 2,171 / 10 | 12 days |
| Duna's station is always full | 2,221 / 0 | 2,216 / 0 | 15 days, once |
| Mun every 10 days with 900, 300 a day come in | 400 / 0 of 40 | 279 / 40 | 4 days |
| A third route at +1, every 30 days with 1,000, Duna at +2 | 2,221 / 0 and 0 of 133 | 1,718 / 10 and 130 | 20 days |
| Two routes to planets, same window, 2,000 each, tanks for 5,000 | 9 of 9 / 10 | 9 of 9 / 10 | - |
| The less important route takes 100 to a mine and brings 3,000 back | 400 of 400 / 10 | 400 of 400 / 10 | - |

**The owner's case, day by day.** Day 1 to 13: Hop waits while the depot fills. Day 14: 2,500 in it, Hop leaves, 2,200 stay. From then on Hop flies as often as the
tanker allows. Day 400: Duna leaves. The depot pays when the ship docks (day 700), so until then its 2,000 stay promised in the tanks and the next 2,000 are saved on top;
Hop waits up to 15 days for that. The 66 trips Hop loses are the 20,000 that Duna took.

## 5. Other cases

| Case | What happens |
| --- | --- |
| The important route is paused, then activated | Free while it is paused, kept from then on. Ships that have left keep theirs |
| It was just created, its first launch is far off | Kept from the start; the wait of rule 5 runs from the activation |
| Cargo the player left out | Not part of the load |
| It waits for another depot of its route that is dry | This depot still keeps its load: the ship needs both. Lower its number or pause it |
| Every 2nd window | The next launch that is really flown counts |
| Warp over many runs | Every launch is checked at its own moment in time order, as today: the same result at any warp |
| Priority is changed | Counts from the next launch or loading on |
| The player takes fuel out himself | Allowed, as today |
| The frequent route is the important one | It keeps its 300; the rare one leaves when there is room for both loads. With a tight depot it may never fly, and its row says why |
| A less important route fills a second depot of the important one out of this one | It may wait for the kept load. With tanks for both it goes on once the depot holds both |
| The important ship lacks Oxidizer, the depot is full of LiquidFuel | The LiquidFuel is free in the first half of the wait, so the ship that fetches the Oxidizer can leave |
| Both routes have the same interval, in tanks too small for both | The less important ship always leaves in the same half of the wait. In the second half it never leaves, also when the other one's station is always full. Its row says why; todo ROUTE-PRIORITY-SAME-INTERVAL-STANDSTILL |
| The same, and the less important route fills a second depot of the important one | Both stop for good, until the player gives them the same number. Same todo |
| Two depots docked together | Each route counts only its own depot's tanks |

## 6. Plan

Order: the simulator first, then the game.

Step A, settled and on its own: Priority shown in Basic. The thread that moves "Every" out of the Advanced gate changes the same gate. Design-ui-basic-advanced 4.6, GUI inventory, user guide, CHANGELOG.

Step B, simulator, built 2027-01-01: the tab "Shared depot" (`tools/route-simulator/src/depot.js`, `#depot`), today and the rule side by side. `check/depot.js` holds it to the rows of section 4 and to the
made-up depots of section 3.

Step C, the game:

1. **Number.** `Route.DispatchPriority` stays the saved key `dispatchPriority`, lower first, and may now be negative; the window shows it with the sign turned. No new key and no format
   step. Clamped to 0 until now in `Route.ClampPriority` (gone: only the stepper has an end, at 99), `RouteCodec` (write and read), `RoutePriority.Step` / `Apply` and the window. An older build reads a negative number as 0 and saves it so.
2. **What is kept.** New `Logistics/RouteKeptCargo.cs`, pure: the load per source with the next launch's circling fuel, the test of the tanks over the sum, the first half of the wait, the
   route that fills the depot. Tank size for stored parts = stored plus what still fits. New partial `RouteOrchestrator.Kept.cs` reads it from ALL committed running routes, not
   from `loopRunPool`: a route before its first launch, or whose launches are still searched, is not in the pool. Next launch still searched = kept; none to come = nothing kept.
3. **Where it is asked.** Held in the cargo escrow for the length of one check and dropped after it. For the start depot in `JudgeLaunch` only, never again at the dock. For a depot on the way at the
   run's first dock, and in `WillFly` for such depots only: a ship that left from its start depot must stay reserved, or the important ship leaves with cargo that is already promised. Never on a vessel that
   is also the ship's start depot. Added after `ClaimsUnderWay` and `ReserveForEarlierShips`, or it would count against the important route's own ships. At a depot on the way an important ship under way counts also when it
   left later. Kept loads carry the part scope, because the escrow is per vessel id and docked depots share one.
4. **The reason.** A token `source-kept:<pid>:<depot>:<resource or part>:<route>` without amounts (a changing amount would write a new history row each time), with its texts in `LogisticsHoldClauses`: full, compact and
   Route History, and a form for stored parts, which today never name the other route. The stepper's hovers say what the number does.
5. **Tests.** `RouteKeptCargoTests` (every row of sections 4 and 5), random numbers in `RouteTimelineFuzzerTests` (no less important launch leaves less than the kept load; equal numbers give exactly
   today's rows; the same result at any warp), codec, texts, tooltip budget. One in-game test in `RouteEscrowContention` with lane H60, and one flown lane with a frequent and a rare route from one depot under warp.
6. **Docs.** Design 6.5, 10.12, 15; rules file "When a route ship leaves"; index 5.4; user guide; CHANGELOG; todo.

With all numbers equal the new code returns at once, so nothing changes for games that never touch Priority.

## 7. Checked by

A separate agent tried to break the first draft (2027-01-01): 16 findings, all in the rule and plan above except one. Not taken: in a depot too small for both, a rarer less important route would get
no free half at all. That would shut it out for good, while today's wording lets it fly when its launch falls in the first half.

## 8. As built, where it differs from step C

- **Nothing is held in the escrow.** The kept load is worked out, compared with what is free and forgotten (`RouteOrchestrator.AskKeptCargo`), so nothing has to be dropped after a check that fails half-way.
  The part scopes are compared directly (`RouteRoomClaims.Overlap`).
- **It is the last question of a check**, after every check of today has passed. A route whose depot is empty anyway says so, and names the other route only when the kept load is the cause.
- **What is kept is read before the earlier ships are reserved**, and compared after it. Otherwise the cargo promised to the important route's own ship would make that ship fail its own check.
- **The made-up depots are in `RouteKeptCargoTests`**, not in `RouteTimelineFuzzerTests`, whose world has one route. They compare with the ship counts of `depot.js`, without priority and with it: 150 depots agreed on
  2027-01-01, 30 of them are kept as tests.
- **The simulator was corrected by one launch:** at the moment the important ship was checked it still counted that launch as the next one. "Duna's station is always full" went from 2,215 to 2,216 flights of Hop.
- **No lane of its own.** No fixture has a depot with two routes, and only a save can set up the numbers of a real one; the cell in lane H60 makes its own depot and routes.
- **A linked pair of an older save keeps nothing for each other.** They take turns, so in small tanks one would wait for its partner's run and the partner for the load kept for the first.

A second agent reviewed the code: two faults, both repaired with a test that failed before (the promised cargo of a ship whose later depot keeps a load; the asking ship counted as filling the important station).
It also named a case that follows the rule as written: a mining route that takes some fuel at the depot and brings ore, which the depot turns into fuel, is held like any other. The player gives it the same or a higher number.

Three more agents reviewed it from other sides (2027-01-01: routes that block each other for good; saves, rewinds, warp and older careers; depots as the game has them). Six faults, each repaired with a test that failed before:

- After an F9 or a rewind the depot forgot that the important ship had stayed home for want of cargo, so it lost its next window too. A cold load of the same save did not.
- That shortage counted for every cargo of the depot, not only for the one that was short.
- It was also forgotten when a larger ship docked at the depot and gave it another vessel id.
- A container with no free slot counted as having room by its volume, so the free first half never came, and a load that can never fit was kept.
- The fuel for circling was given away in the first half when the route brings none of it as cargo.
- Thirty routes with different numbers that load at one depot on their way: one check took half a second, now about 25 ms.

Held: 1,100 random depots with equal numbers play exactly as before the change; 1,100 with mixed numbers play as before these repairs, but for 7 where a shortage of one cargo no longer holds the other; 400 with an F9 at a random moment, 60 with cold loads and 120 in steps of 30 days send the same ships as played through; a career's old numbers
keep their order. Left for the owner: the two standstills of section 5, which follow the rule as written.
