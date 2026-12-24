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
   DECIDED 12-23 23:15 ("okay"): from a level orbit it lands within one lap. The page does this now. Still a proposal: Only a tilted orbit has to wait for the ground to turn, and where that takes
   longer than 24 hours (only Moho), the way in is turned instead, as for a direct landing.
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
   corner is hidden at the edge, as at Moho. From the ground: launch when the plane passes over the
   launch site, once a day: a turned launch keeps its direction, so of the two passes a day only one fits.
7. **A station in a stretched orbit.** The same: its lowest point stays where it is while the ship comes from another side. Same proposal.
8. **Two ships that meet on the way round the Sun.** Of one mission: they stay together. A ship of another mission counts as a
   station round the Sun.
9. **A target that has moved to another planet since.** The rule for a station that is gone should hold: no new flight is invented.
10. **There and back past a moon without a stop** (KSC, round the Mun, land at KSC). Nothing to add: it fits whenever KSC stands to the Mun as in the
    recording, about every 7.1 hours (Minmus: 6.1), and then the landing fits too.
11. **Past the Mun and Minmus in one flight.** The two stand to each other as before every 7.4 days. KSC then has to fit as
    well: laps before leaving, or up to half a turn earlier or later.

## B2. Found by the review of 12-23 23:35: open questions

Two reviewers checked the page and all rules on the owner's request. These cases have no rule, or two rules that say different
things. All are proposals.

1. **Station A and Station B never line up within 20 years** (almost equal heights). A loop times only B today, so it leaves where A is
   not. Proposal: as for rare windows, the closest launch of the 20 years.
2. **The icon jump.** It is allowed on arrival (12-23 21:22) and forbidden when leaving the launch planet (12-22 18:03). Proposal: keep both, also
   for slingshots: jump only where a ship comes in.
3. **Waiting docked or circling, which comes first** for a route. Proposal: wait docked, and circle only when that arrives sooner.
4. **A station in a tilted orbit round the Mun**, from Kerbin. Its plane fits once per lap of the Mun, about every 6.4 days. Proposal: accept that.
5. **Less than one lap left to wait** at a station that a loop leaves for another planet. Proposal: aim the new path, no wait at the edge.
6. **Taking off straight from Moho to another planet**, without an orbit. Moho turns too slowly to aim. Proposal: turn the way out, as for its landing.
7. **A launch to a level orbit without a station.** Proposal: any time, there is nothing to meet.
8. **A loop to a station round the Mun.** Without circling, the Mun and the station line up seldom, about every 70 days for a low station. Proposal:
   turn the last part near the Mun, and hide the corner at the edge of its space.
9. **A crew transfer beside a station, without docking.** Proposal: it counts as a dock.
10. **Between two moons when one is tilted** (Mun to Minmus, Tylo to Bop). Proposal: one burn on the way, as in section 16.
11. **Fuel when a far moon must be in place.** Aiming for a landing place may cost 100 m/s; for a moon there is no limit. Proposal: up to 500 m/s,
    above that the next window.
12. **Where the 20 years start.** Proposal: for each trip, from the moment the ship is ready to leave.
13. **A station in a stretched orbit, from the ground.** Its lowest point has to fit as well as its place. Proposal: launch when the ship meets it
    anywhere on its orbit, and turn the approach.
14. **A weak pass** ("Rare alignments", line 5). Proposal: the launch is free, but the ship still has to pass that planet on the way.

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
| Moho base after an orbit | 43 | Aimed for every window. It waits at the edge until the landing place fits. | Lands within one lap, see A3. |
| Moon of one planet to a moon of another | 44 | The path is aimed at the planet, and the second moon is waited for at the edge. A station that orbits the second moon is not matched. | Both moons in place, on an aimed path. |
| Recording starts or ends on the way round the Sun | | As recorded. | B4 and B5. |
| Trip longer than its window | | Launches at every 2nd, 3rd or 5th window (Jool 3rd, Eeloo 5th). There is no limit of years. | A ship at every window (ruling of 12-20). |
