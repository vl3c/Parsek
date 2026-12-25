using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The launches of one looped tour, one after the other: each is the next after the run before it is over
    /// (docs/dev/plans/plan-slingshot-missions.md section 2). A search takes up to a few seconds of work, so it is
    /// done in small steps by whoever has time (<see cref="Step"/>), and until it is over the next launch is not
    /// known. What was found depends on the plan and the first time alone, not on how the work was cut up.
    /// </summary>
    internal sealed class TourLaunches : ISearchedLaunches
    {
        private readonly MissionTour tour;
        private readonly TourPlan plan;
        private readonly ITourBodies bodies;
        private readonly TourSearch search;
        private readonly double waitSeconds, spacingSeconds;
        private readonly List<TourLaunch> found = new List<TourLaunch>();
        private readonly List<TourPath> paths = new List<TourPath>();
        private double notBeforeUT;
        private bool searching;

        /// <param name="firstNotBeforeUT">The live time the first run may start at.</param>
        /// <param name="spacingSeconds">The least time from one launch to the next, 0 when only the run itself counts.</param>
        internal TourLaunches(MissionTour tour, double firstNotBeforeUT, double spacingSeconds)
        {
            this.tour = tour;
            plan = tour.Plan;
            bodies = tour.Bodies;
            search = new TourSearch(plan, bodies);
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
                paths.Add(before.PathOf(i));
                notBeforeUT = NextNotBefore(before.found[i]);
            }
        }

        private double NextNotBefore(TourLaunch launch) => launch.LaunchUT + Math.Max(launch.Timing.EffectiveSpanSeconds, spacingSeconds);

        public string RootBody => plan.Root;

        public int Count => found.Count;

        /// <summary>True once a search ended with no path at all: there will be no further launch.</summary>
        internal bool Ended { get; private set; }

        internal TourLaunch this[int index] => found[index];

        /// <summary>How launch <paramref name="index"/> is drawn.</summary>
        internal TourPath PathOf(int index)
        {
            while (paths.Count <= index)
                paths.Add(null);
            return paths[index] ?? (paths[index] = new TourPath(tour, found[index]));
        }

        public double LaunchUTOf(int index) => found[index].LaunchUT;

        public LaunchTimingEntry TimingOf(int index)
        {
            LaunchTimingEntry timing = found[index].Timing;
            timing.Path = PathOf(index);
            return timing;
        }

        /// <summary>True when the launch after <paramref name="liveUT"/> is known, or that there is none.</summary>
        public bool IsKnownAfter(double liveUT)
            => Ended || (found.Count > 0 && found[found.Count - 1].LaunchUT > liveUT);

        /// <summary>The last launch at or before <paramref name="liveUT"/>, -1 before the first.</summary>
        public int IndexAt(double liveUT)
        {
            int low = 0, high = found.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (found[middle].LaunchUT <= liveUT)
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
            if (!searching)
            {
                // The search counts from the moment the ship leaves the first planet.
                search.Start(notBeforeUT - plan.Pieces[0].PlayedSinceAnchor(plan.StartUT) + search.Aimer.MostInLowOrbitSeconds, waitSeconds);
                searching = true;
            }
            if (!search.Step())
                return false;
            searching = false;
            if (search.Found == null)
            {
                Ended = true;
                return true;
            }
            TourLaunch launch = TourLaunch.Build(plan, search.Found, bodies);
            found.Add(launch);
            notBeforeUT = NextNotBefore(launch);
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
    }
}
