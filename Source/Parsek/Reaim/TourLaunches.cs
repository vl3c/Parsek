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
    internal sealed class TourLaunches
    {
        private readonly TourPlan plan;
        private readonly ITourBodies bodies;
        private readonly TourSearch search;
        private readonly double waitSeconds;
        private readonly List<TourLaunch> found = new List<TourLaunch>();
        private readonly List<TourPath> paths = new List<TourPath>();
        private double notBeforeUT;
        private bool searching;

        /// <param name="firstNotBeforeUT">The live time the first run may start at.</param>
        internal TourLaunches(MissionTour tour, double firstNotBeforeUT, double homeYearSeconds)
        {
            plan = tour.Plan;
            bodies = tour.Bodies;
            search = new TourSearch(plan, bodies);
            waitSeconds = search.WaitSeconds(homeYearSeconds);
            notBeforeUT = firstNotBeforeUT;
        }

        internal int Count => found.Count;

        /// <summary>True once a search ended with no path at all: there will be no further launch.</summary>
        internal bool Ended { get; private set; }

        internal TourLaunch this[int index] => found[index];

        /// <summary>How launch <paramref name="index"/> is drawn.</summary>
        internal TourPath PathOf(int index)
        {
            while (paths.Count <= index)
                paths.Add(null);
            return paths[index] ?? (paths[index] = new TourPath(plan, found[index], bodies));
        }

        /// <summary>True when the launch after <paramref name="liveUT"/> is known, or that there is none.</summary>
        internal bool IsKnownAfter(double liveUT)
            => Ended || (found.Count > 0 && found[found.Count - 1].LaunchUT > liveUT);

        /// <summary>The last launch at or before <paramref name="liveUT"/>, -1 before the first.</summary>
        internal int IndexAt(double liveUT)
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
                search.Start(notBeforeUT - plan.Pieces[0].PlayedSinceAnchor(plan.StartUT), waitSeconds);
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
            notBeforeUT = launch.LaunchUT + launch.Timing.EffectiveSpanSeconds;
            return true;
        }

        /// <summary>Works until the launch after <paramref name="liveUT"/> is known or <paramref name="mayGoOn"/> says
        /// stop. True when anything new was found.</summary>
        internal bool WorkOut(double liveUT, Func<bool> mayGoOn)
        {
            int before = found.Count;
            bool ended = Ended;
            while (!IsKnownAfter(liveUT) && mayGoOn())
                Step();
            return found.Count != before || Ended != ended;
        }
    }
}
