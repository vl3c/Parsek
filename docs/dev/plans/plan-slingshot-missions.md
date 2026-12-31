# Slingshot missions: the design

Step 6 of `plan-one-launch-planner.md`. The rules are `../route-and-loop-rules.md`, section 14 and
"Rare alignments"; coverage cases 2 and 4 are read here too. Loops and routes alike.

**Who gets it.** A flight with more than one arc round the Sun (a slingshot, or the way back in the same recording) or that
starts or ends round the Sun and passes more than one planet or ends round it too. Also a flight from one planet to one other that flew
an open path between them (`TourPlan.FliesAnOpenArc`): the other methods draw closed orbits only. Later: an arc of more than one turn.
And every flight that leaves or docks with a station round the Sun.
A flight from one planet, or from an orbit round the Sun, to one planet and no further is otherwise aimed as before and keeps its path bit for bit.
"Sun" below is the common parent of the bodies, so a system deeper down works the same way.

## 1. What is read from the recording: pieces and arcs

The ship's recorded orbits are walked once and give, in order, piece, arc, piece, arc, ...

- **Piece**: all that happened inside the sphere of one child of the Sun, its moons included. Held:
  the planet, the recorded entry and exit times, and place and velocity against the planet at both.
  Everything in a piece is replayed at its recorded pace and shape. A launch turns the whole piece
  about the planet's pole by one angle, `psi`, which is free. A pass that touches no ground and no moon may be
  tipped over as well: nothing ties it to the pole. That matters, because Eve's orbit is tilted by 2
  degrees: with turns about the pole alone Eve then Duna fits about every 19 years, with tipped passes
  every 6 to 19.
- **Arc**: what was flown round the Sun between two pieces. Only its length is kept as a hint. Whole
  turns are left out ("only the last part of a turn", section 15), so an arc of 1.6 turns is aimed
  as one of 0.6. Small burns on it are not repeated: the arc is one aimed path, as rule 2 says. A big one is ("A big burn far from
  any planet" below). It may bend once on
  its way ("may bend slightly", section 8; `BrokenPlaneTransfer`), because one flat arc between two tilted
  orbits stands almost upright when they are half a lap apart. The bend counts as a corner and as speed
  that does not fit, like an edge. It is up to about 6 degrees on the way to Moho, else 0 to 4.
- **What ties a piece to a time**: the ground it takes off from or lands on (the planet's, or a moon's
  own), the moons it goes to or passes, the stations it leaves or docks with ("Docks" below). Turned by `psi`, each has to stand
  `psi` further round than it did. For ground that is `t = tRecorded + psi / 360 * day`, whole days
  free, the day negative on a body that spins backwards. A moon is read at its real place at `t`, because
  some moon orbits are stretched or tilted. The ground is exact or the launch is not offered; what a moon
  is off counts as a corner. A piece with nothing of the kind (a slingshot, air braking, an orbit)
  takes any time.
- **Laps**: a stay in an orbit may lose whole laps of it, down to one ("one lap for every wait"), so a piece
  has a list of cuts and its length is its recorded one less those. Not cut: a stay between two ties,
  which would no longer both be met.
- **Stays that give time** (`TourStay`; "Rare alignments" line 6): a piece the ship comes to and leaves again is cut in two at its
  longest stay, and the search chooses how long the stay is. What joins the two halves is an arc with nothing to aim.
  On the ground each half turns by an angle of its own, because the ground went on turning: the stay may be any time from 10
  seconds up. In an orbit, which stands in space, both halves turn as one and the stay changes by whole laps, one at least; where the
  halves have a moon to meet, the laps are counted out until it is there.
- **A round orbit is left at any point of a lap** (owner 2026-12-24 10:57; `TourStay.Round`, stretched by at most
  `RoundEccentricity` 0.02, tilted as it likes). Such an orbit looks the same after a turn about its own axis, so the half before the
  stay and the half after it are turned apart by that much, and the ship flies the part of a lap between them
  (`TourAimer.TurnApart`, `TourAim.FurtherRoundDeg`). The half that has ground or a moon to meet turns about the planet's axis as
  before, the other about the orbit's axis; with nothing to meet on either side the whole orbit is tipped so that both ways lie in it
  as recorded. What the tilt leaves is a corner at an edge, inside the 10 degrees. Where both halves have something to meet the laps
  stay whole. The part of a lap is a wait that circles (`LoopInsert.Circling`) at the start of the stay, on the circle through the place
  the ship has there, so there is no jump in or out; it is drawn with the turn of the half before (`LoopCircling.InSpace`).
  Left as recorded: a stay during which another ship of the mission is flown, or a part does something (only the longest quiet stretch
  of it is changed), laps with ground to be met on both sides of them, laps round a moon (it would carry the ship to another
  place to leave it from), and a stay before a way out that leads to no planet.
- **Weak passes** ("Rare alignments" line 5): a pass that turned the path by less than 5 degrees is left out, with a moon it went past
  there, and the arcs before and after it are one arc (`TourPlan.LeaveOutWeakPasses`, `leftOut=` in the log line). Not left out:
  one where the ship went round the planet or a moon, one with a burn that changed its speed by more than such a turn would have, and
  one where another ship of the mission stayed. With one other planet left the flight is a trip of two planets, which takes the best
  launch of every window.
- **Free ends** (`TourPlan.FreeStart`, `FreeEnd`): after the last piece an arc that leads nowhere is flown on from the turned
  exit and needs nothing in place. A flight that starts round the Sun is the mirror of it: the first planet is met when the way
  on from there suits, and the orbits before it are worked out backwards from the turned entry, each burn as strong as flown and
  as long before. The first orbit round the Sun is so turned, and a little larger or smaller than flown when that planet's own orbit
  is stretched; nothing else hangs on it. A stay at that first planet is as recorded.

The ship may have come with another: a stage that flies home from Duna has the flight there before it, and the one it left
stays in its piece, though its recording goes on. A ship that goes its own way round the Sun from a split on is a flight of its own ("Ships that split up" below).
Refused, with one log line, and played as today: a dock that "Docks" below leaves out, a piece whose edges cannot be read, a cross-tree partner, "faithful" loops.

### Docks

A station the flight leaves, or docks with round a planet, is a tie like the ground: exact, or the launch is not offered.
`MissionLoopUnitBuilder.TourStations.cs` reads it with the readers the flights between two planets have
(`StationsAsFlown.DocksOf`, `TryReadStartStation`, `StationLap`), so which station counts is the same rule everywhere: a loop meets
the real one while it is on its orbit and else goes on with a ghost of it, a route holds.

- **The turn is about the station's own axis when the pole will not do.** Turned about the planet's pole, the way in follows a level
  station; one on a tilted orbit it would miss. The whole piece is then turned about the normal of the station's orbit
  (`TourPiece.Axis`): the station stands `psi` further round its own orbit at `t = tRecorded + psi / 360 * lap`, laps free. What this
  tips the way in and out by is a corner at the edges, counted like any other.
- **Every dock and every undock is a tie of its own**, so nothing between two of them is played shorter: the laps a ship flies between
  two docks with one station stay as recorded. Laps the ship flies docked are the station's own and bring it back to where the
  ship leaves it, so a wait at a station for the way home is a stay like any other (`TourPlan.StayIn`, `BetweenDocks`,
  `DockedWith`). A base on the ground needs no tie of its own: the ground of the landing holds it.
- **A route that goes on to a second station** holds while either is off its orbit and is timed anew when either is pushed
  (`HoldByEveryDock`, `StationLockMemo.RememberDocks`): the route's own readings are of its destination alone.
- **The last stretch** before each dock and the first after an undock are drawn against the live station
  (`ApproachesOfTheTour`, `GuideOntoTheStation`), as in every other loop.
- **A station that is pushed** changes the launches after the run under way, never that run: launches that have left are kept by
  flight, whatever the stations do since (`toursFlown`, `TourLaunches`), and the search goes on after them. After a load the
  launches are searched again from the start of the loop, so a run under way at the save is drawn as if the station had
  always been where it is now.
- **A station a visit nudged** is read anew when its old reading would put it elsewhere at the last launch the search may offer
  (`Steady`): launches are years apart, and a lap changed by a millionth adds up to a third of a turn in 30 years.
- **Left out**, each with one log line, and played as before: docked time taken out by a route's Trim; a station together with a
  landing or another station in one piece, or one on a tilted orbit round the planet together with a moon
  (`a-station-and-more-in-one-piece`).

### Stations, bases and landings at a moon on the way

There and back in one recording, or on to a third planet (todo `LOOP-THERE-AND-BACK-TO-A-FAR-MOONS-STATION-JUMPS`).

- **Who says the time.** The station or the ground at the moon is the piece's exact tie, as at the planet. The moon itself is then
  up to half a lap from where the turned piece leads, so the coasts to it and from it are aimed (`TourPlan.MoonToAimAt`,
  `TourMoonAim`, `MoonArrivalAim.MetAt`): one burn between the planet's edge and the moon's, within the limits of
  section 16 of the rules. Each piece has its own (`TourPlan.MoonAims`).
- **The way out has to end where it was recorded**, for the arc round the Sun begins there: `MoonBends.Ways.GoesOn`. Only a flight
  that ends on that coast goes where the moon sends it.
- **A tilted station** comes back into place about the normal of its own orbit and the moon about the pole. So what is flown in the
  moon's space, by any ship and at any time of the piece, turns about the one and the rest about the other, by one angle
  (`TourPiece.MoonAxis`, `TourLaunch.TurnedPart.TurnOn`, `MoonArrivalAim.TiltAt`), and the aimed coasts join the two. A ship that
  goes its own way round the Sun from that moon's space is not built (`a-station-and-more-in-one-piece`).
- **A ship that burns all the way down** from the moon's edge has no orbit there that names the moon: its landing does
  (`ReadTiesAndCuts`).
- **A launch whose coasts cannot be aimed** within the limits is passed over (`TourAimer.ReachesItsMoons`).
- **Left out**: more than one thing to meet at the planet and its moons in one piece; a piece that waits in a low orbit at the launch
  planet first; laps left out on an aimed coast (the piece is then turned only).

### Stations round the Sun

Coverage case 2: such a station is timed like a planet (`TourStationVisit`, `TourStation.RoundTheRoot`).

- **It is a piece of its own.** The station stands for a planet with no pull of its own (`TourStation.Body`): the grid, the search
  and the arcs aim at it as at any other, and on its orbit of today. Nothing there hangs on a pole, so the piece is never turned
  or held to a time, and an edge asks only how fast the ship came and went, not from where.
- **Where the piece begins and ends.** On the orbits to and from it the ship is more than 100 m/s faster or slower than the station
  (`PassingSpeed`). The slower ones next to a dock, hours or days of closing in, belong to the piece.
- **What is drawn in it.** Docked, the ship is on the station's orbit. Else it is at every time as far from the station, along the
  station's orbit (`OrbitAxes`), as it was: `AddOrbits` puts as few orbits through its recorded coasts and samples as follow them
  to 5 m or half a percent. The last stretch before a dock is then guided onto the live station as near a planet, from the start
  of the piece on. Another ship of the mission is drawn the same way where it was recorded, and nowhere else.
- **Where the station was** is read anew at every dock and undock, from the ship that was at it (`TourStation.SeenAt`,
  `RecordedStateAt`). An undock pushes a station by about 1 m/s, which is 70,000 km of its way after 295 days docked, so what is
  read at the dock says nothing of the undock.
- **What stays at the station is no second ship round the Sun**: the recorder goes on with the station after the undock, so an orbit
  on which a ship goes along with it is none of the flight's ways (`TourStationVisit.IsBeside`). A way there that was itself never
  100 m/s faster than the station, as to one that drifts off from Kerbin, counts as one when no other is left.
- **A ship that takes the "station" along** (a craft towed home: a dock, no undock, and off) is on the station's orbit up to where its
  samples begin, and goes as the pair went from there on. One undocked at a planet or on another orbit leaves the flight as recorded.
- **A loaded station trembles.** The orbit read last is kept while the new one has it within 1 km, on rails also 30 years on
  (`Steady`), so the search does not start over while the player is beside it.
- **The time docked** is a stay for any time, like one on the ground (`TourStay.BesideAStation`): the way on begins when it suits.
- **A station that is pushed or gone** is read as near a planet: the run under way ends as it began, the next one meets the
  station where it then is; a loop goes on with a ghost of one that is off its orbit, a route holds.
- **Who gets it.** Every flight with such a dock or start, also one between a planet and the station and no further. The moon and
  two-station methods, which time by laps, leave it to this one (`station-round-the-sun`). Two stations that go round side by side,
  never 100 m/s apart from the ship between them, are one place to a tour: they keep the two-station method, which waits until
  both stand as they did.
- **Left out**: a flight that starts in an orbit round the Sun and goes to such a station and no planet (`starts-round-the-sun`), two
  such stations in one visit (`a-station-and-more-in-one-piece`), docked time taken out by a route's Trim. A station that passes
  just outside Kerbin's sphere (about 13.25 million km up) gets no launch.

### Ships that split up

Coverage case 3, line 9; rules file section 14, point 9. Loops only: a route flies one ship at a time (`OneShipAtATime`) and refuses.

- **One plan for each ship** (`MissionTour.Ships`, `TourShip`). The first ship's plan begins with the mission. Every other one's begins where it
  leaves the ship it came with (`PartsUT`, `PartsFrom`), which may itself have left another. What it flew before its own record begins is
  read from the other one's orbits (`TourParting.AlongWith`), so a burn made in that time is seen as a burn.
- **Where it begins in a launch is given** (`TourParting.From`). Round the Sun its first piece is a point on the other ship's way in that launch, a
  piece without gravity like a station round the Sun (`TourPlan.StartsAtThePoint`); near a planet it is the rest of the other ship's piece, turned as that
  one. From there its search has only the lengths of its arcs and the turns of its pieces to choose.
- **It leaves as it was flown** (`TourParting.DriftOf`, `LeaveAsFlown`). The search aims the arc from the point, and that arc leaves the other ship with
  what does not fit there, up to some 250 m/s on the owner's four probes. Only the drawing changes: the ship first goes with its recorded place and
  speed against the other one's orbit, with the small burns its own orbits show, up to 20 km away and for at most a twentieth of the way back to the arc.
  There it bends, and is back on the arc within 60 degrees round the Sun, and before its next cut, wait or bend: in a wait the ship flies on along
  the last orbit, so that has to be the arc itself. No launch, cut or wait moves. A stage dropped meanwhile falls to where the arc ends, as before. Not after a big burn at
  the split (next), and not on a first stretch of less than 20 minutes.
- **A ship that is left on the way and goes nowhere** (`MissionTour.ReadLeft`, `TourParting.StayBehind`), as an empty carrier after its last probe: the
  launch is timed for the ship that goes on, whose arc begins long before the split, so the other one moves away from that arc with the same drift, seen
  from the other side. Once out of sight it keeps its orbit. The waits and cuts of the launch up to the next planet count for it too, or it would jump there.
- **A burn soon after the split** belongs to the point (`TakeTheBurn`), as a burn soon after the edge of a planet belongs to that planet's piece (next).
- **One launch for all** (`TourLaunches`): the first ship's launches are gone through in order and the first is taken in which every ship fits. After
  24 of them, or the years of the search, the cheapest is taken.
- **At a split nothing moves** (`TourPartings`): no lap is cut across it, no stay is made longer or shorter there, a pass where a ship was let go is not
  left out, and what a ship meets near the planet before it leaves it (ground, moons) is a tie of the piece both fly.
- **A clock for each ship.** Each has a `LoopUnit` with its own span and cuts (`LoopUnit.Parted`); the launch number is the same in all.
  `FlightOwnerIndex` says they are one flight: the camera goes on with the carrier when that is in the other unit, and a row that ended is not the end of its ship
  while the ship is drawn there.
- **Left out**: `ships-part-and-dock-again`, `parts-where-the-first-ship-does-not-go`.

**A burn long after the edge** (`TourBurns`, `TourLeadOut`): a ship that leaves Kerbin slowly and burns for Jool within 10 degrees of its lap round the Sun
flies up to that burn with Kerbin's piece, turned with it, and the arc begins after the burn. A burn counts from 250 m/s.

**A big burn far from any planet** (`TourKeptBurn`, `TourAimer.SolveOverTheBurn`; rules file section 13, "The burn stays, once, between the
same two arcs"): from 700 m/s up it is no correction that the aim of an arc makes up for (the corrections of recorded flights go up to 484 m/s,
their big burns begin at 840). In a system with a larger home planet the 700 and the 1,000 m/s below grow with it (rules file, G9). The arc is then two arcs that meet at a place each launch chooses.

- **What is free**: the place of the burn, three numbers in a frame of the planet the arc leaves (`BurnPlace`), and the share of the arc's time before
  it. The burn itself is what the two arcs differ by there, and may point any way, as on a flight between two planets (`KeptFirstLeg`).
- **What it costs**: the difference between its size and the recorded one is speed that does not fit, like an edge, inside the 1,000 m/s a launch
  may have. It may turn the path by at most 30 degrees more than flown (`KeptFirstLeg.BendsTooFar`). Each side keeps at least half the share of the
  arc's time it had: without that the search moves the burn to the planet, where it costs least and is no longer the flown one.
- **In the grid** each pair of times solves one small problem: the place is the recorded one turned along the way out, the share the flown one, and
  a few Newton steps bring the burn to its size (`TourGrid.OverTheBurn`, warm from the neighbour in the row). In the refinement the place is moved for
  every time that is tried (`TourAimer.TryMoveTheBurns`), by the same least sum the edges and other burns are part of.
- **How it is drawn**: each side is one orbit with one cut or one wait of its own, before the burn begins (`TourLaunch.AddSide`), so the burn plays whole
  and at its recorded pace. Its engine events stay (`TourPath.EventsOf`), and the ship is turned so that its engines push the way this launch bends
  (`TourKeptBurn.ThrustTurn`, as on a kept first leg).
- **One for each arc**, the strongest. Another big one on the same arc, and one in the first or last 2% of it, are left out as before; the tour's log
  line says so and why (`farBurnLeftOut=`), and names the kept one (`farBurn=<m/s>@<UT>`).
- **A loop that ran at the update** finishes the run it is on as 1.0.6 worked it out (`Mission.LoopRules107FromUT`, `TourLaunches.HandedOver`):
  its earlier launches are searched first, by the plan without the burn, and those after the date by the plan with it. The launch 1.0.6 had
  announced and that had not left is not flown.
- **A supply route does not keep it yet** (`LaunchSettings.KeepsFarBurns`): its deliveries are counted by its launches, and it has no date from
  which they may change.

**The last moon** (`TourMoonAim`): a last piece that only a moon on a tilted or stretched orbit ties to a time meets it with aimed coasts, by the rules of a flight to such a
moon (`MoonArrivalAim`, `MoonBends`). The coast after it is aimed back at the recorded path only where something hangs on it. A ship that coasts to the end of its
record in less than a lap goes free (`MoonBend.GoesFree`): that burn cost up to 690 m/s after Pol and left one launch in three.
No coast leads into the planet's ground or air, unless the ship itself flew that low (`MoonBend.GroundRadius`).

## 2. The search, once per launch

Unknown: the exit time of the first piece and the length of each arc. All other times follow
from the length of each piece.

1. **Grid.** Exit times over the next 20 years (30 when two planets of the trip that follow each other line up less often than every 20 years, by the length of their
   lap and not by its name), and arc lengths around the
   recorded one. For each pair two Lambert solves between the planets on their real orbits: a flat arc, and one
   with both orbits laid into one plane plus what the bend between the planes costs. The way on is worked out from
   the end of the flight (`TourGrid`): for every time at a planet, what is left over from there on when the piece is turned by each of
   72 angles. So a launch costs one look at its first arcs, however many planets and stays follow; walking every way forward took
   45 s for Kerbin, orbits of Eve and Duna and home, this takes 2. The 12 starts that look cheapest are then asked without the
   grid's rounding, and the best three that differ are made exact until one fits: Dres and back would else miss a launch 16 years earlier. A way worse than a bound is dropped, and the bound is raised only when no launch comes out.
   **Flight times** (rule G7): when the ship stays at every planet between its first and its last (`TourPlan.StaysAtEach`), each arc
   has windows of its own, so window by window arcs within 20% of their flown time are looked at first, then within 30% and 45%, and
   others only when no window of those years has a launch that fits. With a stretched orbit at the planet the way in and the way out are fixed
   to each other: to an orbit of Duna and back two of five windows take 44% longer, a landing there and back none. A flight that passes a planet without staying takes the first launch that fits, whatever its arcs take.
2. **What a launch costs**: at each edge the size of the difference between the solved speed and the
   recorded one turned by `psi`, as vectors, summed (what the simulator counts). `psi` of a piece is the angle that shares its misfit
   between the way in and the way out. The corner is the largest angle between those speeds.
3. **Made exact.** Times are refined from the best grid point with every tied piece held at a
   time that fits its `psi`. The arcs are then solved again from edge to edge, between the turned
   recorded exit and entry points, so the drawn path has no gap: what is left is only a corner. An arc of
   nearly half a lap flies in quite another plane from edge to edge than from middle to middle, so a launch that does not
   fit there is refined once more with the edges counted, and then with the other kinds of arc. Where
   the corner coming in is above 90 degrees that point is behind the planet: the arc then ends where it meets
   the sphere and the icon jumps along the edge, as ruled.
   **A moon of the first planet passed on the way out** (owner 2026-12-24 11:13): the moon says when the ship leaves its last round,
   level orbit there, and the ground says when it launches. Both are exact, because the ship goes on round that orbit for the part of
   a lap between them (`TourPlan.LowOrbit`, a `LowOrbitWait` as for stations round a moon, `TourAimer.TryWaitInLowOrbit`): up to
   it the flight is turned with the ground, from it on with the way out. A plain flight to one planet that passes such a moon is a tour too
   and has one launch for every window, the best one; not when it ends at a moon whose ground and place have to
   fit apart (`TourPlan.OneTimeSuitsTheArrival`). One moon that is all its piece has to meet is met exactly like a ground
   (`TourSearch.IsItsOnlyTie`); its orbit may be stretched, for the turn only asks where it stands seen from the planet.
   A tilted low orbit has no smooth circle for a wait of about half a lap: the ship then goes round a few laps more, as
   the ground turns on with each (`LowOrbitWait.TryWaitOutTurn`), so no launch is lost for it.
   Out of a stretched or tilted orbit the ship can only leave at the recorded place, so it goes round in whole laps
   (`TourPlan.LapsBeforeTheMoon`). What the ground then still lacks is closed by turning the way out by up to 4 degrees
   off its best direction: with the Mun in place that moves the launch by about 390 s a degree, and the ground under it by
   5.4 degrees (`TourSearch.OntoTheSite`). It counts in the corner a launch may have.
   A flight with no arc to aim (past the Mun and out round the Sun) goes from one day at which its ground is right to the
   next until its moons fit too.
4. **Which one flies**: the first launch with a corner of at most 10 degrees and at most 1,000 m/s in all;
   when there is none in the 20 years, the cheapest of them. A flight that passes no other planet or moon
   on the way takes the cheapest launch of every window, whatever its corner. A search from just before a window may see the next one
   too: that one is taken only when nothing of the first fits, or when the best of the first was over when the search began. The next search starts
   when the copy before has ended (copies that overlap are step 7), or later when the player or the route
   set a longer interval.

The search starts at the time the loop was switched on, so a rebuild finds the same launches. The answer
is kept per recording, trim and start. The next launch is searched when the last known one has started, in
slices of a few milliseconds a frame; until it is found the loop says that it has no next launch
yet, as a loop to a station does. The schedule's eager look at 8 launches is off here. Cost: section 5.

## 3. What a unit carries

One answer per launch, on the types that are there (`LaunchTimingEntry` is the one the plan extends):

- `MissionRelaunchSchedule` in a mode with a list of launches in place of a period. The clocks, the KSC,
  the map, the routes and the countdown read launches from it.
- Per launch a `LaunchTimingEntry`. An arc shorter than recorded is a **cut** in it, a longer one is a
  **wait that holds** (`LoopInsert.Holds`): the clock stands and the ship flies on along its orbit (the
  coast lead). Both sit inside a stretch the ship coasted, so no recorded event is skipped or
  doubled. A wait keeps 2 seconds off the bend of its arc; an arc more than twice as long as recorded may need
  two waits for that, one on each side. So the clock always shows a recorded time, and each piece runs at its recorded pace. The coast
  lead has to learn two things: a hold of a tour is no whole lap, and it is asked against the tour's own
  orbits in every scene, open ones too.
- A stay on the ground made longer is a wait that holds too: the clock stands at its middle, and what stands on the ground goes round
  with it (`LaunchSideTurn.OnTheGround`). Showing a stretch of it again would run the recording backwards. A longer stay in
  an orbit shows a lap again, and a shorter one is a cut.
- Per launch the drawn orbits: the pieces turned by their `psi`, the solved arcs split at the cut or the wait
  and shifted in time so that the ship is at one place on both sides of it. The first half ends just after
  the instant the clock stands at, because the lookup is half open and would else read the second half.
- Per launch and piece one turn for the ground-fixed samples (burns, air braking, a climb): a sample is put back where
  it stood in space, turned as its piece is (`LaunchSideTurn.OfPiece`), and the replay offset does the rest. It goes by
  the recorded time of the sample and not by the body, because the same body may be flown from the ground in one piece
  and passed in another. In a piece that is tied to the ground the two cancel to whole days, so the climb stands on its
  pad. No body is an exception to it (`LoopTurnBackBodies.DrawnInSpace`), and what was recorded beside another ship goes
  along: lander, stage and ship keep their places to each other.
- A ship that was left on the ground stands there for the rest of the launch, in flight and on the map: near a planet that no
  piece of the flight is at then, a ground-fixed sample is not turned at all (`LaunchCutClock.IsLeftBehind`).
- What was recorded relative to another ship of the flight, such as the last minutes of a lander that comes back to its waiting
  mother ship, is drawn from the ship's own ground-fixed samples (`GhostPlaybackLogic.IsBesideAShipOfItsTour`), which take the
  turn. The other ship's recorded pose does not when that ship was recorded as an orbit: the lander was drawn up to hundreds
  of km away. Past its last sample there it goes on along its own path for up to 3 s, then beside the other ship's turned
  orbit (`ParsekFlightGhostPositioner.TurnOrbitAnchorWithTheShip`). A station the launch is timed to is the real one and stands where it is (`MissionRelaunchSchedule.StationsMet`).
- A predicted path that ends on the ground takes its part's turn like every other orbit, and not the turn with the ground
  that a loop elsewhere gives it (`LoopTurnBack.ConicsTurned`).
- The two halves of an arc round a cut or a wait are one orbit at two times. The map must not join them
  (`TrajectoryMath.CanCoalesceOrbitFragments`): it would drive the icon by the first half alone. So each aimed orbit says
  by how much the live clock is ahead of the recorded one on it (`OrbitSegment.aimedClockSeconds`, never saved). The
  elements cannot tell: a small bend beside the cut gives the halves other numbers and is joined all the same.
- What was sampled on an arc (a burn, a correction) is not drawn, and engine events there are left out, the
  shutdowns kept; those of a kept big burn play. Another ship or a stage is drawn near the planet it was first recorded at and not on an arc.
- A stage the ship drops on an arc falls from the ship there, on an orbit of its own (`StageOnAnArc`): off the same side and as
  fast as recorded, and only where something was recorded or predicted for it: a hole stays a hole. It ends with the
  arc: where the clock waits or leaves something out, and at the next planet's edge. Where something of it was recorded or
  predicted at that planet it is drawn on there, turned with that part. One dropped in a weak pass is not drawn.
- A launch holds orbits and no samples. Wherever it has no orbit, or a predicted one, a ghost is placed on a view of the
  same launch that has the recording's samples and sections in it (`ReaimedTrajectory.DrawnSourceAt`), so a climb, a
  landing and a stay are drawn, a part dropped beside its ship is not taken for one with nothing recorded, and a stage
  goes over from its last sample to its fall. Every step that places a ghost or asks whether it has something to draw
  goes through that view or `BorrowedSamplesOf`.
- The other ships of the mission are part of the piece they fly in: where they land and the moons they come to are waited
  for as well. One still flying when the ship leaves that planet would be cut short, so such a mission is no tour
  (`cuts-another-ship-short`) and is timed by the rows after it, as before; only a stay (one orbit, or standing on the
  ground) may end there.
- `TourPath` makes a `ReaimedTrajectory` of each recording for a launch and holds that launch's turns; `TourLaunches`
  finds the launches one after the other, in small steps.

The unit has no kind of its own. It carries a relaunch schedule that searches (`MissionRelaunchSchedule`, `ISearchedLaunches`),
whose timing entries hold a path (`LaunchTimingEntry.Path`, `ILaunchPath`); `ReaimPlan` and `ReaimSchedule` stay null, so no
code for a single transfer window runs. Readers ask one of three questions:

| Question | On `LoopUnit` |
|---|---|
| Does each launch draw the mission its own way? | `DrawsEachLaunch`, and `PathOf(launch)` for the trajectories and the orbits |
| Is the ship on aimed orbits, and round which body? | `FliesAimedOrbits`, `AimedRootBody`: true for a transfer window too |
| Are the body-fixed samples shifted by the launch's own turns? | `TakesLaunchCut`, `LaunchCutForCycle` |

- **Who takes it**: the row `tour` of `MissionLoopUnitBuilder.LaunchMethods`, before the whole periods, which would time such a
  flight by its first part alone. It refuses a flight between two planets and no further (`direct`) unless its path round the Sun was open or a station goes round the Sun, one with a dock it cannot time ("Docks"), a
  run that finishes on earlier rules and a "faithful" loop; those go on to the rows after it, as before.
- **The launches found are shared** by every scene and window of the session, by flight, start and interval
  (`tourLaunches`). They are not saved: after a load they are searched again from the start of the loop, one after the other.
- **While a launch is worked out** (4 ms in 16, all searches together) nothing is flown and there is no next launch; the
  tooltip of the mission says that it is being worked out.
- **An older loop** finishes the run it is on as it was, then flies the first launch of the tour after it (`EarlierRun`).
- The Space Center draws the recorded orbits turned with their part (`LoopTurnBack.InSpace`): what it shows is the ascent and
  the way down.

## 4. Order of work

1. This page. 2. `Reaim/Tour*.cs`: the reader, the search, the launch; pure, with tests on the real
stock orbits (merged, PR 3614). 3a. The tour read from a whole mission (`MissionTour`) and one launch of it drawn
(`TourPath`), tested by the game's own placing of made-up flights whose true path is known (`TourPathTests`: within 1 m
near every planet; merged, PR 3638). 3b. The row in the table of launch methods, the unit and every scene, tested by whole
loops of made-up flights held to the rules (`TourReplayTests`: every edge met, the ground exact, map and flight scene within
5 m of each other; `TourShipsTests`: the ships and stages beside it, and the icon as the map's Director drives it). 4. Lanes
`FFL-9` to `FFL-12`: four of the made-up flights in the game, every edge read by the crossing census.
5. Stays that give time: to Duna and back, by orbit or landing, to Vall and home, to an orbit of Eve, the ground of Duna and home
(`TourReplayTests.ThereAndBack_LeavesAtTheFirstWindowAfterItIsHome`, `ForgedMatrixTests`).
6. Weak passes left out (`MissionTourTests`, `TourReplayTests` with `kerbin-past-duna-jool`), lane `FFL-33`.
7. A moon of the first planet passed on the way out (`TourPlanTests.AMoonAtHome_IsMetOutOfItsLowOrbit`,
   `TourReplayTests.PastTheMun_EveryWindowHasALaunchThatMeetsIt`).

8. Docks, for loops and routes (`TourDockTests`, `ForgedMatrixTests`), lanes `FFL-91` to `FFL-93`.

9. One moon passed before a dock round its planet, on a flight between two planets (`PastAMoonToAStationTests`,
   `ForgedMatrixTests`), lane `FFL-94`. No tour: the arrival at that moon (`docs/parsek-missions-design.md` 7.5, "Past a moon
   to a station round its planet").

10. A moon that comes round with the ground the flight touches (Ike with a landing at Duna; loops only, `MoonBesideTheGroundTests`,
    2026-12-28). The tie to the ground sets the time, and the coasts to and from the moon are aimed at it as in section 16 of the
    rules file (`TourPlan.MoonBesideTheGround`). So are they at a moon the flight only passes, which says the time itself, where its
    orbit takes it more than 1% of its sphere off the turned way (`TourPlan.MoonOnlyPassed`). And at the moon a flight passes on its way
    out from the ground with no orbit to wait in (`TourPlan.MoonPastTheLaunchSite`): the launch site says the day, and what the burns
    there cost says nothing about which launch flies (`TourMoonAim.LimitsTheLaunch`), so no launch moves.

11. A stop at a moon of the first planet on the way out (`TourWayThereTests`, `ForgedMatrixTests.ByWayOfAMoon.cs`, 2026-12-29), lanes `FFL-155`
    and `FFL-156`. The first piece is split at the last stop there that can take a wait: the ship stands on that moon, or is docked
    round it (`TourWayThere.Split`). What was flown before the stop is a plan of one piece of its own, counted from the middle of
    the stop, with its own low orbit wait, moon aim and turn. The search looks for the way on alone; then `TourWayThere.Find` takes
    the last way there from which that launch is still made, and steps back by what comes round (ground, station or launch site)
    where the moon cannot be reached cheaply. A docked wait is drawn as a circling wait on the station's lap (`TourLaunch.AddTheStop`).
    A way there with two things that each want their own time is split at each stop before it too (`TourWayThere.Before`,
    2026-12-31, lanes `FFL-176` and `FFL-177`): each way leads from one stop to the next and is timed backwards from it. Two stations are in place together by a
    turn about their common axis and a time (`TourSide.TryTakeTwoStations`); a station of the planet and one at the moon by a
    line-up within 0.4 degrees (`IsInPlaceAtTheMoon`), the part at the moon turned by the rest. This is read only where nothing else reads
    the flight, or where the landing after a station of that moon was turned with the station. Left to the method between planets
    where one burn between the two stations has them in place within hours (`Reaim/AimedLeg.cs`).
    Not split, and read as one piece as before: a way there with stations tilted against each other, one that passes another
    moon first, one that was turned before its low orbit wait by a tie of
    its own, and one off ground that turns with the moon (Duna's with Ike). Off for the launches of 1.0.6
    (`LaunchSettings.WaitsAtAMoonOfHome`).

After that: a moon with a pace of its own met exactly together with a ground, or two moons; the docks left out in "Docks".

## 5. Measured

`TourSearchTests` and a probe on the stock orbits, mono, one core of the cloud machine. Recorded flights are made for
the test on real conics (`TourForge`); flown at their recorded times they fit to 0 m/s and 0 degrees.

| Recorded flight | Clean launches found | One search |
|---|---|---|
| Kerbin, Duna | every window (2.1 years) | 0.1 s |
| Kerbin, Moho | every window, 1 to 11 degrees of corner | 0.1 s |
| Kerbin, Jool | every window | 0.05 s |
| Kerbin, Eve, Duna | every 5 to 17 years; about 6 on flat round orbits, as the rules count | 1 to 3 s |
| Kerbin, Eve, Jool | every 3 to 16 years | 0.1 to 5 s |
| Kerbin, Duna, Jool | seldom: two in 50 years, else the best of 20 | 0.1 to 3 s |
| Kerbin, Eve, Eeloo | every 14 to 35 years | 1 to 4 s |
| Kerbin, Eve, Kerbin, Jool | every 11 to 24 years | 3 to 11 s |
| Kerbin, the ground or an orbit of Duna, Kerbin | every 4.2 to 4.4 years: the first window after it is home (as long there as recorded: up to 12.7 years apart) | 0.1 to 1 s |
| Kerbin, Duna, Kerbin, the ship flying past Duna | every 2 to 9 years | 0.1 to 0.9 s |
| Kerbin, Jool, a planet like Sarnus | every 11 to 30 years | 0.3 to 3 s |
| Kerbin, Eve, a burn of 1,100 m/s, Moho (2026-12-27) | every 1.4 to 1.8 years; without the burn 5 in 42 years | about 1.4 s, without the burn 0.8 s |
| Kerbin, Eve, a burn of 840 m/s, Duna (2026-12-27) | every 2 to 3.3 years; without the burn 5 in 44 years | about 1.6 s, without the burn 0.5 s |

The search runs in steps (`TourSearch.Step`) of about 1 ms, seldom over 10, so a frame does a few of them; the very first
step of a search with four planets takes 60 to 100 ms, once per launch. The times of this section were measured before
2026-12-25; since then the arcs are solved by `UvLambert.SolveFast` (the same conics as `Solve` to a part in 1e8, in the
range of one turn from the first step), and the tests that mostly search take a third of their time (17 s to 5 s).

Asked again shortly before the recorded time (3 and 40 days), 2 of 2,094 searches past other planets passed the recorded
launch by for a later one that fits as well. On the loop's own clock none of 2,472 launches to Dres, Jool and Eeloo jumps
by more than 40 m, at the edges, the bends, the cuts and the waits (`TourSearchTests.LargestJump`), and none leaves before
the time it was asked for.
