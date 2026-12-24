# Routes and loops: edge cases that are weird or need a rule (12-23)

Asked by the owner, 12-23 22:25 UTC: "check more edge cases and combinations of paths, stops etc. write down what you find weird
or requires new rules". Lines marked DECIDED are his, the rest are proposals. A line he decides moves to `docs/dev/route-and-loop-rules.md`.

How it was checked: 628 random routes of 2 to 4 stops, some with the way back, through the simulator's ideal view (`runsNew` in
`tools/route-simulator/src/route.js`, round and flat orbits), and separate searches for the slingshot tours. The lines marked
"by thought" were reasoned through and not run.

## A. Found by running it

1. **Windows rarer than 10 years.** Only one pair of planets has them: Jool and Eeloo, one window in 34 years. Dres and Jool have one in 9.6 years,
   Dres and Eeloo one in 7.5. A route KSC, Jool, Eeloo waits up to 34 years at a stop.
   DECIDED 12-23 23:20 and 23:21: the limit is 20 years ("use 20 years max then") and holds for every trip, but 30 years for Eeloo
   ("you can push it up to 25 or 30"). Between Jool and Eeloo the best path of any 30 years costs at most about 40 m/s more than the window (190
   with 25 years, 360 with 20, 780 with 10). The page does this for trips between the two planets (example 42), not yet between their moons.
2. **A small corner is not enough to call a launch clean.** For Eve then Duna, launches with a corner under 10 degrees come every 2 years on
   average, but in most of them the speeds at the edges differ by 1,000 to 4,000 m/s and an arc may take nearly twice as long. The launches that
   really look like the recording come every 6.4 years.
   DECIDED 12-23 23:15 ("ok, reasonable"): clean means a corner of at most 10 degrees, and speeds that differ by at most 1,000 m/s in all. The page uses this (examples 39 to 41).
3. **Waiting in orbit for a landing place that turns slowly.** After a trip from another planet the page circles until the
   place has turned to one fixed spot: up to 56 days at Moho. A ship in a level, round orbit passes over the place on every lap.
   DECIDED 12-23 23:15 ("okay"): from a level orbit it lands within one lap. The page does this now. Only a tilted orbit has to wait for the ground to turn.
   DECIDED 12-24 11:14: it waits until the place is right within a margin, without a limit in days (the proposal said 10 days, then turn the way in).
4. **Slow moons cost fuel or time.** Between a moon of one planet and a moon of another, both have to be in place. Minmus (50 days round),
   Pol (42) and Bop (25) are seldom right at the window: up to about 420 m/s more than the cheapest path. Mun, Laythe, Vall and Tylo are quick.
   Proposal: accept it, no fuel is counted for a loop. A route shows the time between deliveries, as already ruled.
5. **Years of waiting at a stop in the middle.** Dres or Eeloo as a stop, with another planet after it, means waits of 3 to 34 years. With one ship at a
   time such a route delivers once in 7 to 35 years.
   Proposal: a route whose trip is longer than its window starts a ship at every window (his ruling of 12-20, not built), also when the
   time is spent waiting at a stop.
6. **Trips of very different length.** In routes with two or more far planets one replay may take three times as long as the next
   (13 to 48 years). Nothing to decide, but the time between deliveries is then an average.

## B. By thought: these need a rule

1. **Laps with the engine on** (ion ships that spiral out, or a departure in several burns). They look like waiting laps and must not be trimmed.
   Proposal: only laps without a burn or braking count as waiting.
2. **Several passes through the air** to slow down. Each lap is lower than the one before. Proposal: all passes stay as flown; laps are added
   after the last one only.
3. **A turned or new path that runs into a moon** that was elsewhere in the recording. Proposal: its pull is ignored, but a path through
   the moon itself is not flown: the ship takes the next lap or launch.
4. **The recording starts on the way** (the player switched to a ship that was already between two planets). There is no
   start to put in place. Proposal: it is timed from its end, and appears where the recording begins.
5. **The recording stops on the way** (left between two planets). Proposal: only its start is put in place, and it ends where it ended.
6. **A station in a tilted or polar orbit, reached from another planet.** The side the ship comes from changes with every window (35 degrees
   at Jool), the plane of the station does not. Proposal: the way in is turned into the station's plane and the
   corner is hidden at the edge, as at Moho (12-24: never larger than the tilt, so no jump). From the ground: launch when the plane passes over the
   launch site, once a day: a turned launch keeps its direction, so of the two passes a day only one fits.
7. **A station in a stretched orbit.** The same: its lowest point stays where it is while the ship comes from another side. Same proposal. 12-24: with a round orbit
   flown at the target there is no corner, the way in and the way up to the station are turned separately there.
8. **Two ships that meet on the way round the Sun.** Of one mission: they stay together. A ship of another mission counts as a
   station round the Sun.
9. **A target that has moved to another planet since.** The rule for a station that is gone should hold: no new flight is invented.
10. **There and back past a moon without a stop** (KSC, round the Mun, land at KSC). Nothing to add: it fits whenever KSC stands to the Mun as in the
    recording, about every 7.1 hours (Minmus: 6.1), and then the landing fits too.
11. **Past the Mun and Minmus in one flight.** The two stand to each other as before every 7.4 days. KSC then has to fit as
    well: laps before leaving, or up to half a turn earlier or later. 12-24: Minmus is tilted, so a turned path misses it by 3,700 km in the median;
    the arc after the Mun has to be aimed at it.

## B2. The 14 open cases, worked out (12-24)

Found by two reviewers on 12-23 23:35. On 12-24 each was calculated on the real, tilted and stretched orbits. Decided since: 8, 13 and 14. G1 to G8
are the lines of "One general rule" in `docs/dev/route-and-loop-rules.md`. Where the first proposal of 12-23 was wrong it says so. "Follows"
means that a decided line already gives the answer, so a yes is enough.

| No | Case | Recommended | Numbers | Needs |
|---|---|---|---|---|
| 1 | Stations A and B never line up within 20 years | Turn the path so that the real A fits, wait docked for B. When that never comes, the closest launch of 20 years, with A exact. Laps in a catch-up orbit that was flown, when they come sooner. | Level stations at least 50 km apart line up every 46 min to 5.5 h. "Never" needs heights within 5 m of each other at 100 km; about 1 random pair in 2,000. | Yes (12-24 11:15) |
| 2 | The icon jump at the edge | Keep both: only where a ship comes in. | The tilt alone never gives a corner above 82 degrees, so nothing else needs it. | Follows |
| 3 | A route: wait docked or circle | Whichever docks first, then the least fuel. Turning the path counts as one of the ways. | 100 to 500 km every 1.1 h instead of 1.7. | Follows |
| 4 | A tilted station round the Mun, from Kerbin | Once per lap of the Mun, the path aimed so that the station is there. | Every 5.2 to 6.4 days; a tilt below 1 degree needs no wait. | Follows |
| 5 | Less than one lap left at a station that is left for another planet | Aim the path for that moment, never the edge. | Low station 0 m/s, a lap of a day at most 34 from Kerbin. | Follows (20:21) |
| 6 | Straight up from Moho to another planet | Turn the recorded way out to its ground, corner at the edge at most 90 degrees; about half of the launches move by 7 to 16 days for that. | 140 to 190 m/s on average, of about 5,000 (real orbits; the page's round ones say 405). Example 54. | Follows (21:15 and 12-22 18:03) |
| 7 | Launch to a level orbit without a station | Any time, also when the orbit is tilted. | Today it waits for whole days. | Follows (17:10) |
| 8 | A loop to a station round the Mun | **The first proposal was wrong**: a corner near the Mun would be of any size, half of them above 90 degrees. Instead the ship leaves its flown low orbit when the station will be in place; without such an orbit the path is flown up to 5% faster or slower. | Every 47 min to 2 h, or every 1.6 to 3.8 days, instead of 71 days. Example 58. | Yes (12-24) |
| 9 | Crew transfer beside a station, without docking | **Refused.** Only a dock with a transfer of resources or stored parts, then an undock, is a stop; kerbals are never cargo. | The game does it so. | No (12-24 11:10) |
| 10 | Between two moons when one is tilted | Aim at where the moon really is; a burn on the way only where that is cheaper. | Mun and Minmus 3 to 22 m/s, Jool's outer moons up to 264. | Follows (21:05, 21:52) |
| 11 | Fuel when a far moon must be in place | No limit (the first proposal said 500 m/s). | At most 432 m/s, 514 from Tylo to Dres. "The next window" would mean 10 years of waiting there for 14 m/s. | Follows (20:36) |
| 12 | Where the 20 years start | For each trip, when the ship is ready to leave. | | Follows (23:20) |
| 13 | A stretched station, from the ground | **The first proposal was wrong**: the ship cannot meet it "anywhere", the station can be 400 km higher or lower there. Instead it meets it at the recorded place of its orbit, and waits for that in the flown low orbit. | 100 x 500 km: every lap instead of every 5 days. | Yes (12-24) |
| 14 | A weak pass | **The first proposal contradicts itself**: a ship that launches freely passes that planet 500 times the size of its space away. Leave the pass out below 5 degrees. | Waiting for the planet: a launch every 10 years (Duna, then Jool) or 21 (then Dres). | Yes (12-24) |

### The questions that were his, answered 12-24

1. **May the replay leave a round, low orbit at any point of a lap?** Yes, at any point (10:57). Launch and landing stay on their ground and nothing stands still at an
   edge. It solves cases 8 and 13, high stations (every 1.5 h instead of 16 years) and the wait before a flight to another planet (at most one lap
   instead of up to a day). For a tilted station it is up to 8 laps, once a day. This replaces "whole laps, the rest at the edge" for loops (12-23 20:21), and "no
   circling" for a ground launch (17:13) only where the station is stretched, tilted, round a moon or hardly moves over the launch site. See it: examples 58
   and 3 as loops (every 47 minutes against 4 h 14), example 45.
2. **A pass that hardly bent the path?** Left out below 5 degrees (10:58), so every window is flown. The one exception to "Parsek never leaves a part out". Example 40.
3. **Ships at the same time.** One ship at a time for the Mun (11:03, it replaces his tap on "every line-up" of 10:59), and no ship while the destination is full
   (11:02). Worked out trip by trip in "How often a route sends a ship" in `docs/dev/route-and-loop-rules.md`: only trips from one planet to another overlap.
   The limit of 20 ships for very far planets is on the list below.
4. **Flight time.** Within 20% of the time that was flown (11:04). A flight may cost as much more than the cheapest path as the recorded one did, and always
   10%. This narrows "the cheapest path of each window" (12-23 20:36). The cheapest path to Plock takes 22 years in one window and 77 in another.

The small rules, asked as one list and answered one by one (11:08 to 11:16):

| Rule | His answer |
|---|---|
| At most 20 ships of one flight at once | Yes |
| Aiming at a landing place, a launch site or a fixed direction may cost 100 m/s | Yes |
| The best path of 30 years for every pair of planets with a window less often than every 20 | Yes |
| From a tilted orbit at most 10 Kerbin days of waiting for the landing place | **No limit**: "wait until we have correct alignment within a margin of error, don't set a "10 day" hard limit". Longest: 56 days, at Moho |
| Case 1, two stations that never line up | Yes |
| A flight past the Mun leaves up to 3.3 days earlier or later (replaces 12-23 12:09) | Yes |
| No waiting at the edge when leaving either | Yes, "ideally waiting should be calculated before (launch window, loiter orbit)" |
| A big burn round the Sun stays, its place and size are worked out anew | Yes, and wider: "placement of recordings on on-rails trajectories can be dynamic to generate the correct loop / route" |
| Case 9, a crew transfer beside a station counts as a dock | **No**: "a route is defined by docking, transferring resources (not kerbals) and undocking" |
| A start station without a tank gives nothing | **By the cargo**: "it depends on what resource we took or delivered; without a tank, we can take inventory parts" |
| A loop whose station is moved holds like a route | **No**: a loop goes on with a ghost of the station, see "Ghosts for loops, real ships for routes" in the rules file |

Not asked one by one, and still marked "proposed" where they stand: the 2% measured on the speed of the station's orbit; a tilted station may move the ship sideways by 2% of its speed,
as today; a landing on Bop or Pol turns its way in by the few degrees the moon swings; and the case table above where it says "Follows".

## C. Mistakes of the page, not of the rules

1. Some routes with two rare windows show several launches in one long window, then nothing for 30 years (Jool, then Eeloo). The page shows
   the shortest and the longest time beside the average.
2. The slingshot tours (examples 39 to 41) fly fixed lists of launches from `tools/route-simulator/check/tours.js`. Their loiter orbits cannot be
   switched, and another body or a freely chosen tour is not possible.

## D. What the game does today in these cases

Read in the code (`Source/Parsek/Reaim`, `Missions/MissionLoopUnitBuilder.cs`), not flown. "As recorded" means: replayed on the recorded path at
the plain interval, so a target that has moved is missed.

| Case | Page | Today's game | Ideal |
|---|---|---|---|
| Slingshot past a planet, then another planet | 39, 40 | As recorded: the classifier refuses a second leg round the Sun. | Clean launches, or the best one in 20 years. |
| Past several moons of Jool | 41 | Waits at Jool's edge until Laythe, Vall and Tylo stand as recorded, at most 9.8 days. With Bop or Pol nothing is found, and it is flown as recorded. | Arrives when they are in place, without a wait at the edge. |
| Way back in the same recording | | As recorded, for the same reason as a slingshot. | Each trip aimed by itself. |
| Jool, then Eeloo | 42 | The way to Jool is aimed, the second trip is not. | A new path for every window; at most 30 years of waiting (A1). |
| Moho base after an orbit | 43 | Aimed for every window. The recorded way in is turned to the landing place, without a wait (since 12-24). | Lands within one lap, see A3. |
| Moon of one planet to a moon of another | 44 | The path is aimed at the planet, and the second moon is waited for at the edge. A station that orbits the second moon is not matched. | Both moons in place, on an aimed path. |
| Recording starts or ends on the way round the Sun | | As recorded. | B4 and B5. |
| Trip longer than its window | | Launches at every 2nd, 3rd or 5th window (Jool 3rd, Eeloo 5th). There is no limit of years. | A ship at every window (ruling of 12-20). |
