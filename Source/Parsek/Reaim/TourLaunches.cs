using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The launches of one looped tour, one after the other: each is the next after the run before it is over
    /// (docs/dev/plans/plan-slingshot-missions.md section 2). A search takes up to a few seconds of work, so it is
    /// done in small steps by whoever has time (<see cref="Step"/>), and until it is over the next launch is not
    /// known. What was found depends on the plan and the first time alone, not on how the work was cut up.
    /// <para>Of a mission with several ships that go round the Sun (<see cref="MissionTour.Parted"/>) this holds the launches of
    /// all: the first ship's are found, and for each the way on of every other ship from where it parts then. A launch
    /// that does not suit all of them is passed over.</para>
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
        private readonly double waitSeconds, spacingSeconds;
        private readonly List<Run> found = new List<Run>();
        private double notBeforeUT;
        private bool searching;

        // One launch, and the launches of the ships that part from it. The paths are made when they are asked for.
        private sealed class Run
        {
            internal readonly TourLaunch[] Ships;
            internal readonly TourPath[] Paths;

            internal Run(int ships)
            {
                Ships = new TourLaunch[ships];
                Paths = new TourPath[ships];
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

        /// <param name="firstNotBeforeUT">The live time the first run may start at.</param>
        /// <param name="spacingSeconds">The least time from one launch to the next, 0 when only the run itself counts.</param>
        internal TourLaunches(MissionTour tour, double firstNotBeforeUT, double spacingSeconds)
        {
            ships = new MissionTour[1 + tour.Parted.Count];
            ships[0] = tour;
            for (int i = 1; i < ships.Length; i++)
                ships[i] = tour.Parted[i - 1];
            plan = tour.Plan;
            search = new TourSearch(plan, tour.Bodies);
            waitSeconds = search.WaitSeconds(tour.Bodies.HomeYearSeconds());
            this.spacingSeconds = spacingSeconds;
            notBeforeUT = firstNotBeforeUT;
        }

        /// <summary>The launches of <paramref name="before"/> that had left by <paramref name="leftByUT"/>, as they are, and
        /// after them those of this tour: the same flight, with a station of it on another orbit now.</summary>
        internal TourLaunches(MissionTour tour, double firstNotBeforeUT, double spacingSeconds, TourLaunches before, double leftByUT)
            : this(tour, firstNotBeforeUT, spacingSeconds)
        {
            for (int i = 0; i <= before.IndexAt(leftByUT); i++)
            {
                found.Add(before.found[i]);
                before.PathOf(i);
                notBeforeUT = NextNotBefore(before.found[i]);
            }
        }

        private double NextNotBefore(Run run) => Math.Max(run.EndsUT, run.Ships[0].LaunchUT + spacingSeconds);

        public string RootBody => plan.Root;

        public int Count => found.Count;

        /// <summary>True once a search ended with no path at all: there will be no further launch.</summary>
        internal bool Ended { get; private set; }

        internal TourLaunch this[int index] => found[index].Ships[0];

        /// <summary>The launches of the ship that is number <paramref name="ship"/> of those that part, from 0.</summary>
        internal ISearchedLaunches OfParted(int ship) => new PartedLaunches(this, ship);

        internal TourLaunch PartedLaunch(int index, int ship) => found[index].Ships[ship + 1];

        /// <summary>How launch <paramref name="index"/> is drawn.</summary>
        internal TourPath PathOf(int index, int ship = 0)
        {
            Run run = found[index];
            return run.Paths[ship] ?? (run.Paths[ship] = new TourPath(ships[ship], run.Ships[ship]));
        }

        public double LaunchUTOf(int index) => found[index].Ships[0].LaunchUT;

        public LaunchTimingEntry TimingOf(int index) => TimingOf(index, 0);

        private LaunchTimingEntry TimingOf(int index, int ship)
        {
            LaunchTimingEntry timing = found[index].Ships[ship].Timing;
            timing.Path = PathOf(index, ship);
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
            if (making != null)
                return StepTheOthers();
            if (!searching)
            {
                // The search counts from the moment the ship leaves the first planet.
                double fromUT = notBeforeUT - plan.Pieces[0].PlayedSinceAnchor(plan.StartUT) + search.Aimer.MostInLowOrbitSeconds;
                searchUntilUT = fromUT + waitSeconds;
                search.Start(fromUT, waitSeconds);
                searching = true;
                tries = 0;
                best = null;
            }
            if (!search.Step())
                return false;
            if (search.Found == null)
                return Take(best);
            var run = new Run(ships.Length);
            run.Ships[0] = TourLaunch.Build(plan, search.Found, ships[0].Bodies);
            if (ships.Length == 1)
                return Take(run);
            making = run;
            made = 1;
            return false;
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
            found.Add(run);
            notBeforeUT = NextNotBefore(run);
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
