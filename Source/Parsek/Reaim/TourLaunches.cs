using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The launches of one looped tour, one after the other: each is the next after the run before it is over
    /// (docs/dev/plans/plan-slingshot-missions.md section 2). A search takes up to a few seconds of work, so it is
    /// done in small steps by whoever has time (<see cref="Step"/>), and until it is over the next launch is not
    /// known. Where a run between two planets is longer than the time between their transfer windows several ships are under
    /// way (<see cref="Ships"/>), and the next launch is the one of the next window. What was found depends on the plan and
    /// the first time alone, not on how the work was cut up.
    /// <para>Of a mission with several ships that go round the Sun (<see cref="MissionTour.Parted"/>) this holds the launches of
    /// all: the first ship's are found, and for each the way on of every other ship from where it parts then. A launch
    /// that does not suit all of them is passed over. Such a mission flies once at a time (<see cref="Ships"/> is 1), so the
    /// number of a ship that parts and that of a ship that takes its turn at the windows are never both in use.</para>
    /// </summary>
    internal sealed class TourLaunches : ISearchedLaunches
    {
        // So many launches of the first ship are looked at for one that suits the others too, within the years a loop may
        // wait; then the best is flown.
        private const int MostTries = 24;

        // The first ship and those that part from it, one after the other.
        private readonly MissionTour[] ships;
        private readonly TourPlan plan;
        private readonly TourSearch search;
        // Solves the way to the stop near home that the flight begins with; null on every other one.
        private readonly TourAimer thereAimer;
        // Of a flight that never leaves its planet: it has nothing to search for, and `search` is null.
        private readonly TourAimer onAimer;
        private readonly double waitSeconds, spacingSeconds, windowSeconds;
        private readonly bool oneShip;
        private readonly List<Run> found = new List<Run>();
        private double notBeforeUT;
        private bool searching;
        // The launches as they were before the way they are worked out changed, until all that had left by then are taken over.
        private TourLaunches earlier;
        // When that was; no launch of this tour leaves before it.
        private double changedUT = double.NegativeInfinity;

        // One launch, and the launches of the ships that part from it. The paths are made when they are asked for.
        private sealed class Run
        {
            internal readonly TourLaunch[] Ships;
            internal readonly TourPath[] Paths;
            // Worked out as 1.0.6 did (MissionTour.AsOf106), and drawn so.
            internal bool IsOf106;
            // Of a loaded save, and over: when it was is all that is known, and nothing of it is drawn.
            internal bool IsOnlyCounted;
            internal StationReadings By;

            internal Run(int ships)
            {
                Ships = new TourLaunch[ships];
                Paths = new TourPath[ships];
            }

            // For another search that goes on from this launch: a path made for it there is not this one's.
            internal Run Copy()
            {
                var copy = new Run(Ships.Length) { IsOf106 = IsOf106, IsOnlyCounted = IsOnlyCounted, By = By };
                Ships.CopyTo(copy.Ships, 0);
                Paths.CopyTo(copy.Paths, 0);
                return copy;
            }

            internal double EndsUT
            {
                get
                {
                    double end = double.NegativeInfinity;
                    foreach (TourLaunch ship in Ships)
                        end = Math.Max(end, ship.LaunchUT + ship.Timing.EffectiveSpanSeconds);
                    return end;
                }
            }

            internal bool Fits => Array.TrueForAll(Ships, ship => TourSearch.Fits(ship.Aim));
            internal double Cost
            {
                get
                {
                    double cost = 0.0;
                    foreach (TourLaunch ship in Ships)
                        cost += TourSearch.Score(ship.Aim);
                    return cost;
                }
            }
        }

        // The run being worked out, how many of its ships have their way, and the search for the next one's.
        private Run making, best;
        private int made, tries;
        private TourSearch wayOn;
        private double searchUntilUT;
        private TourAim lacksLeast;

        /// <param name="firstNotBeforeUT">The live time the first run may start at.</param>
        /// <param name="spacingSeconds">The least time from one launch to the next, 0 when only the run itself counts.</param>
        /// <param name="oneShip">One ship at a time, however long its run is.</param>
        internal TourLaunches(MissionTour tour, double firstNotBeforeUT, double spacingSeconds, bool oneShip = false)
        {
            ships = new MissionTour[1 + tour.Parted.Count];
            ships[0] = tour;
            for (int i = 1; i < ships.Length; i++)
                ships[i] = tour.Parted[i - 1];
            plan = tour.Plan;
            thereAimer = plan.WayThere != null ? new TourAimer(plan.WayThere.Plan, tour.Bodies) : null;
            if (plan.WayOn != null)
                onAimer = new TourAimer(plan, tour.Bodies);
            else
            {
                search = new TourSearch(plan, tour.Bodies);
                waitSeconds = search.WaitSeconds(tour.Bodies.HomeYearSeconds());
            }
            this.spacingSeconds = spacingSeconds;
            this.oneShip = oneShip;
            Ships = oneShip || spacingSeconds > 0.0 || ships.Length > 1 ? 1 : ShipsFor(plan, tour.Bodies, out windowSeconds);
            notBeforeUT = firstNotBeforeUT;
        }

        /// <summary>How many ships fly the launches, each every n-th (<see cref="TourShipLaunches"/>). 1 where ships part from
        /// the flight.</summary>
        internal int Ships { get; }

        /// <summary>The time between two transfer windows where there are several, else 0.</summary>
        internal double WindowSeconds => windowSeconds;

        /// <summary>True for a flight that sends a ship in every window while no interval is asked for.</summary>
        internal static bool SendsSeveral(MissionTour tour) => tour.Parted.Count == 0 && ShipsFor(tour.Plan, tour.Bodies, out _) > 1;

        // A run may come out so much longer than flown, as a share of a window: its stays and its arcs differ.
        private const double LongerRunShare = 0.1;

        // One for each window that opens while a run is under way, on a flight that goes from one planet to another and no
        // further, or back again. Past a third planet no window comes round evenly.
        private static int ShipsFor(TourPlan plan, ITourBodies bodies, out double windowSeconds)
        {
            windowSeconds = 0.0;
            string from = plan.Pieces[0].Planet, to = null;
            foreach (TourPiece piece in plan.Pieces)
                if (piece.Station != null || piece.Planet != from && to != null && piece.Planet != to)
                    return 1;
                else if (piece.Planet != from)
                    to = piece.Planet;
            if (to == null || plan.FreeStart.Count > 0 || plan.FreeEnd.Count > 0)
                return 1;
            double window = TourGrid.Synodic(bodies.Find(from).LapSeconds, bodies.Find(to).LapSeconds), run = plan.EndUT - plan.StartUT;
            foreach (TourPiece piece in plan.Pieces)
                run -= GhostPlaybackLogic.TotalCutLength(piece.Cuts);
            foreach (TourWayThere way in plan.WaysThere)
                run -= GhostPlaybackLogic.TotalCutLength(way.Piece.Cuts);
            if (!(window > 0.0) || double.IsInfinity(window) || !(run > window))
                return 1;
            windowSeconds = window;
            return (int)Math.Min(GhostPlayback.MaxOverlapMissionInstances, Math.Floor(run / window + LongerRunShare) + 1.0);
        }

        /// <summary>The launches of <paramref name="before"/> that had left by <paramref name="leftByUT"/>, as they are, and
        /// after them those of this tour: the same flight, with a station of it on another orbit now.</summary>
        internal TourLaunches(MissionTour tour, double firstNotBeforeUT, double spacingSeconds, bool oneShip, TourLaunches before, double leftByUT)
            : this(tour, firstNotBeforeUT, spacingSeconds, oneShip)
        {
            earlier = before.earlier;
            HandsOver = before.HandsOver;
            changedUT = before.changedUT;
            notBeforeUT = Math.Max(notBeforeUT, changedUT);
            TakeOver(before, leftByUT, false);
            leftSince.AddRange(before.leftSince);
            firstUTOf106 = before.firstUTOf106;
            spacingOf106 = before.spacingOf106;
            HasMoved = true;
        }

        // ------------------------------------------------------------------ over a save and a load

        /// <summary>What the stations answered as this tour was read: what its launches are found by.</summary>
        internal StationReadings By { get; set; }

        /// <summary>True once a station has moved since the first launch: the launches that have left are not those the present orbits give.</summary>
        internal bool HasMoved { get; private set; }

        /// <summary>A launch that a save keeps: when it was, how long its run is, and of one whose ship may still be drawn what it was found by.</summary>
        internal struct Left
        {
            internal double LaunchUT, RunSeconds;
            internal StationReadings By;
            // It left by the timing of 1.0.6.
            internal bool IsOf106;
        }

        // The ships in the air of a loaded save, still to be found again: each with the flight as it was read then.
        private readonly List<(MissionTour tour, StationReadings by, bool isOf106)> leftSince = new List<(MissionTour tour, StationReadings by, bool isOf106)>();
        // The first time and the spacing that launches of 1.0.6 were found by.
        private double firstUTOf106, spacingOf106;

        /// <summary>The launches that had left by <paramref name="nowUT"/>, for a save. Null while they are not all known again since the last load. A flight that
        /// ships part from is never asked: it meets no station (<see cref="MissionTour.Read"/>), so nothing moves its launches.</summary>
        internal List<Left> LeftBy(double nowUT)
        {
            int last = IndexAt(nowUT);
            if (earlier != null || leftSince.Count > 0 || ships.Length > 1)
                return null;
            var left = new List<Left>();
            for (int i = 0; i <= last; i++)
            {
                TourLaunch ship = found[i].Ships[0];
                bool mayBeDrawn = i > last - Ships;
                if (mayBeDrawn && found[i].By == null)
                    return null;
                left.Add(new Left { LaunchUT = ship.LaunchUT, RunSeconds = ship.Timing.EffectiveSpanSeconds, By = mayBeDrawn ? found[i].By : null, IsOf106 = found[i].IsOf106 });
            }
            return left;
        }

        internal double ChangedUT => changedUT;

        /// <summary>The launches of a loaded save: those that are over by their times, and after them those in the air, found again (<see cref="Step"/>) by
        /// what the stations answered then (<paramref name="readBy"/>), one of 1.0.6 by its spacing. Null when the flight cannot be read so.</summary>
        internal static TourLaunches Resumed(MissionTour tour, double firstNotBeforeUT, double spacingSeconds, double spacingOf106, bool oneShip, bool handsOver, double changedUT, List<Left> left,
            Func<StationReadings, MissionTour> readBy)
        {
            var all = new TourLaunches(tour, firstNotBeforeUT, spacingSeconds, oneShip)
            {
                HasMoved = true, HandsOver = handsOver, changedUT = changedUT, firstUTOf106 = firstNotBeforeUT, spacingOf106 = spacingOf106,
            };
            all.notBeforeUT = Math.Max(all.notBeforeUT, changedUT);
            foreach (Left one in left)
            {
                if (one.By == null)
                {
                    var over = new Run(1) { IsOnlyCounted = true, Ships = { [0] = TourLaunch.Over(one.LaunchUT, one.RunSeconds) } };
                    all.found.Add(over);
                    all.notBeforeUT = all.NextNotBefore();
                }
                else if (readBy(one.By) is MissionTour then)
                    all.leftSince.Add((then, one.By, one.IsOf106));
                else
                    return null;
            }
            return all;
        }

        /// <summary>Finds the ships in the air again now, for a flight whose launches take no search.</summary>
        internal void FindThoseInTheAir()
        {
            while (leftSince.Count > 0 && !Ended)
                Step();
        }

        // The next of them, as the flight was read when it left.
        private bool StepOneInTheAir()
        {
            if (inTheAir == null)
            {
                (MissionTour then, StationReadings by, bool isOf106) = leftSince[0];
                // One of 1.0.6 followed those before it alone: the rules of 1.0.7 began while it was under way.
                inTheAir = isOf106 ? new TourLaunches(then.AsItWas, firstUTOf106, spacingOf106, oneShip) { By = by }
                    : new TourLaunches(then, notBeforeUT, spacingSeconds, Ships == 1) { By = by, changedUT = changedUT };
                inTheAir.found.AddRange(found);
                if (!isOf106)
                    inTheAir.notBeforeUT = notBeforeUT;
                else if (found.Count > 0)
                    inTheAir.notBeforeUT = inTheAir.NextNotBefore();
            }
            if (!inTheAir.Step())
                return false;
            if (!inTheAir.Ended)
            {
                if ((inTheAir.Count - 1) % Ships == 0)
                    inTheAir.PathOf(inTheAir.Count - 1);
                Run run = inTheAir.found[inTheAir.Count - 1].Copy();
                run.IsOf106 = leftSince[0].isOf106;
                found.Add(run);
                notBeforeUT = NextNotBefore();
            }
            inTheAir = null;
            leftSince.RemoveAt(0);
            return true;
        }

        private TourLaunches inTheAir;

        // Its launches up to a time, as they are.
        private void TakeOver(TourLaunches before, double leftByUT, bool asOf106)
        {
            for (int i = 0; i <= before.IndexAt(leftByUT); i++)
            {
                // One of a further ship that was not drawn yet is made on that ship's rows when it is.
                for (int parted = 0; i % Ships == 0 && parted < ships.Length && !before.found[i].IsOnlyCounted; parted++)
                    before.PathOf(i, parted);
                Run run = before.found[i].Copy();
                run.IsOf106 |= asOf106;
                found.Add(run);
                notBeforeUT = NextNotBefore();
            }
        }

        /// <summary>
        /// The launches of a loop that ran before big burns far from any planet were kept (<see cref="Mission.LoopRules107FromUT"/>):
        /// those of <paramref name="before"/>, the same flight as 1.0.6 worked it out, that had left by <paramref name="changedUT"/>,
        /// then those of <paramref name="tour"/>. What had left by then takes a search as well, done first by <see cref="Step"/>.
        /// </summary>
        internal static TourLaunches HandedOver(MissionTour tour, double firstNotBeforeUT, double spacingSeconds, bool oneShip, TourLaunches before, double changedUT, StationReadings by)
            => new TourLaunches(tour, firstNotBeforeUT, spacingSeconds, oneShip)
            {
                earlier = before, HandsOver = true, changedUT = changedUT, notBeforeUT = Math.Max(firstNotBeforeUT, changedUT), By = by,
            };

        /// <summary>A run under way when the rules of 1.0.7 began is finished by these launches themselves; stays true once
        /// they have been taken over, since a later rebuild asks again.</summary>
        internal bool HandsOver { get; private set; }

        // Nothing more will leave up to that time.
        private bool KnowsAllUntil(double liveUT) => leftSince.Count == 0 && (IsKnownAfter(liveUT) || notBeforeUT > liveUT);

        // After the run of the ship that flies the next one, and not from the window of the last launch again.
        private double NextNotBefore()
        {
            double windowUT = found[found.Count - 1].Ships[0].LaunchUT + 0.5 * windowSeconds;
            if (found.Count < Ships)
                return Math.Max(windowUT, changedUT);
            Run own = found[found.Count - Ships];
            return Math.Max(Math.Max(windowUT, changedUT), Math.Max(own.EndsUT, own.Ships[0].LaunchUT + spacingSeconds));
        }

        public string RootBody => plan.Root;

        /// <summary>The flight, with the ships that part from it.</summary>
        internal MissionTour Tour => ships[0];

        public int Count => found.Count;

        /// <summary>True once a search ended with no path at all: there will be no further launch.</summary>
        internal bool Ended { get; private set; }

        internal TourLaunch this[int index] => found[index].Ships[0];

        /// <summary>True when its first launch is known and one no moon is in reach of.</summary>
        internal bool StartsOutOfReach => found.Count > 0 && !found[0].IsOnlyCounted && found[0].Ships[0].Aim.CornerDeg == TourSearch.OutOfReachDeg;

        /// <summary>The launches of the ship that is number <paramref name="ship"/> of those that part, from 0.</summary>
        internal ISearchedLaunches OfParted(int ship) => new PartedLaunches(this, ship);

        internal TourLaunch PartedLaunch(int index, int ship) => found[index].Ships[ship + 1];

        /// <summary>How launch <paramref name="index"/> is drawn.</summary>
        /// <param name="parted">0 for the flight itself, 1 and up for the ships that part from it.</param>
        internal TourPath PathOf(int index, int parted = 0)
        {
            Run run = found[index];
            return run.IsOnlyCounted ? null : run.Paths[parted] ?? (run.Paths[parted] = new TourPath(ships[parted], run.Ships[parted]));
        }

        /// <summary>The same on the recordings of the ship that takes this launch in its turn, <paramref name="rows"/>. A launch
        /// keeps its path when a station is moved, but the rows of a further ship move when the committed list grows.</summary>
        internal TourPath PathOf(int index, MissionTour rows)
        {
            Run run = found[index];
            if (!run.IsOnlyCounted && run.Paths[0]?.IsOnRowsOf(rows) != true)
                run.Paths[0] = new TourPath(run.IsOf106 ? rows.AsOf106 ?? rows : rows, run.Ships[0]);
            return run.Paths[0];
        }

        public double LaunchUTOf(int index) => found[index].Ships[0].LaunchUT;

        public LaunchTimingEntry TimingOf(int index) => TimingOf(index, 0);

        private LaunchTimingEntry TimingOf(int index, int ship)
        {
            LaunchTimingEntry timing = found[index].Ships[ship].Timing;
            timing.Path = PathOf(index, ship);
            timing.FlightEndUT = ships.Length > 1 ? found[index].EndsUT : 0.0;
            return timing;
        }

        /// <summary>True when the launch after <paramref name="liveUT"/> is known, or that there is none.</summary>
        public bool IsKnownAfter(double liveUT)
            => Ended || (found.Count > 0 && LaunchUTOf(found.Count - 1) > liveUT);

        /// <summary>The last launch at or before <paramref name="liveUT"/>, -1 before the first.</summary>
        public int IndexAt(double liveUT) => IndexAt(liveUT, 0);

        private int IndexAt(double liveUT, int ship)
        {
            int low = 0, high = found.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (found[middle].Ships[ship].LaunchUT <= liveUT)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low - 1;
        }

        /// <summary>A few milliseconds of work towards the next launch. True when one was found by it, or that there is
        /// none.</summary>
        internal bool Step()
        {
            if (Ended)
                return false;
            if (earlier != null)
            {
                if (!earlier.KnowsAllUntil(changedUT))
                {
                    earlier.Step();
                    return false;
                }
                TakeOver(earlier, changedUT, true);
                earlier = null;
                return found.Count > 0;
            }
            if (leftSince.Count > 0)
                return StepOneInTheAir();
            if (onAimer != null)
                return Take(plan.WayThere.Next(plan.WayOn, thereAimer, onAimer, notBeforeUT) is TourAim aim
                    ? new Run(1) { Ships = { [0] = TourLaunch.Build(plan, aim, ships[0].Bodies) } } : null);
            if (making != null)
                return StepTheOthers();
            if (!searching)
            {
                // The search counts from the moment the ship leaves the first planet.
                double fromUT = plan.WayThere is TourWayThere there
                    ? notBeforeUT + there.MostLeadSeconds(thereAimer) - there.Stay.MostCutSeconds - plan.Pieces[0].PlayedSinceAnchor(there.Stay.AtUT)
                    : notBeforeUT - plan.Pieces[0].PlayedSinceAnchor(plan.StartUT) + search.Aimer.MostInLowOrbitSeconds;
                searchUntilUT = fromUT + waitSeconds;
                search.Start(fromUT, waitSeconds);
                searching = true;
                tries = 0;
                best = null;
                lacksLeast = null;
            }
            if (!search.Step())
                return false;
            TourAim next = search.Found;
            if (next != null && plan.WayThere != null && (!TryComeToTheStop(next) || next.WayThere.Aim.Lacks > 0.0))
            {
                if (next.WayThere != null && !(next.WayThere.Aim.Lacks >= lacksLeast?.WayThere.Aim.Lacks))
                    lacksLeast = next;
                double onwardUT = next.AnchorUT[0] + search.OneLaunchSeconds;
                if (onwardUT < searchUntilUT)
                {
                    search.Start(onwardUT, searchUntilUT - onwardUT);
                    return false;
                }
                next = null;
            }
            // Where its stops near home are all in place on none of these launches a loop flies the one that lacks least.
            next = next ?? lacksLeast;
            if (next == null)
                return Take(best);
            lacksLeast = null;
            var run = new Run(ships.Length);
            run.Ships[0] = TourLaunch.Build(plan, next, ships[0].Bodies);
            if (ships.Length == 1)
                return Take(run);
            making = run;
            made = 1;
            return false;
        }

        // The last way to the stop near home from which the launch found still goes on in time.
        private bool TryComeToTheStop(TourAim aim)
        {
            TourWayThere there = plan.WayThere;
            aim.WayThere = there.Find(thereAimer, aim.AnchorUT[0] + plan.Pieces[0].PlayedSinceAnchor(there.Stay.AtUT) + there.Stay.MostCutSeconds, notBeforeUT);
            if (aim.WayThere == null)
                return false;
            aim.CornerDeg = Math.Max(aim.CornerDeg, aim.WayThere.Aim.CornerDeg);
            return true;
        }

        private bool StepTheOthers()
        {
            MissionTour ship = ships[made];
            if (wayOn == null)
            {
                int other = Array.IndexOf(ships, ship.PartsFrom);
                TourParting from = TourParting.From(ships[other].Plan, making.Ships[other], ship.PartsUT, ship.Plan);
                if (from == null)
                    return JudgeTheRun(false);
                wayOn = new TourSearch(ship.Plan, ship.Bodies, from: from);
                wayOn.Start(from.AnchorUT, 0.0);
            }
            if (!wayOn.Step())
                return false;
            TourAim aim = wayOn.Found;
            if (aim != null)
                making.Ships[made] = TourLaunch.Build(ship.Plan, aim, wayOn.Aimer.Bodies);
            wayOn = null;
            if (aim == null)
                return JudgeTheRun(false);
            return ++made == ships.Length && JudgeTheRun(true);
        }

        // Of a run whose ships do not all fit the next launch of the first ship is looked at, as long as a loop may wait.
        private bool JudgeTheRun(bool isWhole)
        {
            Run run = making;
            making = null;
            if (isWhole && run.Fits)
                return Take(run);
            if (isWhole && (best == null || run.Cost < best.Cost))
                best = run;
            double fromUT = run.Ships[0].Aim.AnchorUT[0] + search.OneLaunchSeconds;
            // One that does not fit itself was the best of all the years left, or of its window alone (TourSearch.Start).
            if (!search.TakesTheBestOfAWindow && !TourSearch.Fits(run.Ships[0].Aim) || ++tries >= MostTries || fromUT >= searchUntilUT)
                return Take(best);
            search.Start(fromUT, searchUntilUT - fromUT);
            return false;
        }

        private bool Take(Run run)
        {
            searching = false;
            best = null;
            if (run == null)
            {
                Ended = true;
                return true;
            }
            run.By = By;
            found.Add(run);
            notBeforeUT = NextNotBefore();
            return true;
        }

        /// <summary>Works until the launch after <paramref name="liveUT"/> is known or <paramref name="mayGoOn"/> says
        /// stop. True when anything new was found.</summary>
        public bool WorkOut(double liveUT, Func<bool> mayGoOn)
        {
            int before = found.Count;
            bool ended = Ended;
            while (!IsKnownAfter(liveUT) && mayGoOn())
                Step();
            return found.Count != before || Ended != ended;
        }

        // The same launches for one ship that parts, each from the time it does. Once the first ship's next launch is known
        // so is this one's, which comes after it.
        private sealed class PartedLaunches : ISearchedLaunches
        {
            private readonly TourLaunches all;
            private readonly int ship;

            internal PartedLaunches(TourLaunches all, int ship)
            {
                this.all = all;
                this.ship = ship;
            }

            public string RootBody => all.RootBody;
            public int Count => all.Count;
            public double LaunchUTOf(int index) => all.PartedLaunch(index, ship).LaunchUT;
            public LaunchTimingEntry TimingOf(int index) => all.TimingOf(index, ship + 1);
            public int IndexAt(double liveUT) => all.IndexAt(liveUT, ship + 1);
            public bool IsKnownAfter(double liveUT) => all.Ended || Count > 0 && LaunchUTOf(Count - 1) > liveUT;
            public bool WorkOut(double liveUT, Func<bool> mayGoOn) => all.WorkOut(liveUT, mayGoOn);
        }
    }
}
