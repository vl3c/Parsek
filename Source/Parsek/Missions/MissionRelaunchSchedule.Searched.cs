using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight past several planets: a list a search adds to while the game runs
    // (docs/dev/plans/plan-slingshot-missions.md). Whoever asks for a launch that is not known yet does a few
    // milliseconds of the work and is told that there is none yet.
    internal sealed partial class MissionRelaunchSchedule
    {
        private const double WorkSliceMs = 4.0;
        private const double WorkEveryMs = 16.0;

        private readonly ISearchedLaunches searched;
        private readonly string searchedTag;

        // One allowance for all searches together, so more loops take longer and no frame does.
        private static readonly Stopwatch WorkClock = Stopwatch.StartNew();
        private static double workSliceFromMs = double.NegativeInfinity;

        /// <summary>Set by a test: true, and every search runs to its end when it is asked; false, and none gets on.</summary>
        internal static bool? SearchesAtOnceForTesting;

        /// <summary>True when each launch draws the mission its own way (<see cref="LaunchTimingEntry.Path"/>).</summary>
        internal bool DrawsEachLaunch => searched != null;

        /// <summary>The launches of all ships of a tour that has several under way at once, of which these are one ship's; null
        /// on every other schedule.</summary>
        internal bool HandsOverItself => ((searched as Reaim.TourLaunches) ?? FlightOfSeveralShips)?.HandsOver == true;

        /// <summary>True for a tour that has one ship under way at a time.</summary>
        internal bool IsATourOfOneShip => (searched as Reaim.TourLaunches)?.Ships == 1;

        internal Reaim.TourLaunches FlightOfSeveralShips => (searched as Reaim.TourShipLaunches)?.Flight;

        /// <summary>The recordings of the real stations those launches meet; null for none.</summary>
        internal HashSet<string> StationsMet;

        /// <summary>The body those launches go round on orbits of their own; null on every other schedule.</summary>
        internal string AimedRootBody => searched?.RootBody;

        /// <summary>True while the next launch is being worked out; false on every other schedule and once it is known, or
        /// known that there is none. Does none of the work.</summary>
        internal bool IsWorkingOutAfter(double ut) => searched != null && !searched.IsKnownAfter(ut);

        // The launches read so far: another schedule of the same search may have found more.
        private int searchedRead;
        private readonly bool logsWhatOthersFound;

        /// <param name="logsWhatOthersFound">Set for the launches another schedule works out: they are logged here too.</param>
        internal MissionRelaunchSchedule(ISearchedLaunches searched, double floorUT, string tag, bool logsWhatOthersFound = false)
        {
            this.searched = searched;
            this.logsWhatOthersFound = logsWhatOthersFound;
            searchedTag = tag;
            this.floorUT = floorUT;
            ut0 = floorUT;
            anchorPeriod = double.NaN;
            otherPeriods = Array.Empty<double>();
            otherTolerances = Array.Empty<double>();
            FirstLaunchUT = searched.Count > 0 ? searched.LaunchUTOf(0) : double.NaN;
            MeasureSearchedIntervals();
        }

        private static bool MayWork()
        {
            if (SearchesAtOnceForTesting.HasValue)
                return SearchesAtOnceForTesting.Value;
            double now = WorkClock.Elapsed.TotalMilliseconds;
            if (now - workSliceFromMs >= WorkEveryMs)
                workSliceFromMs = now;
            return now - workSliceFromMs < WorkSliceMs;
        }

        // The launches up to the first after `ut`, as far as there is time for them now.
        private void WorkOutUntil(double ut)
        {
            if (double.IsNaN(ut) || double.IsInfinity(ut))
                return;
            int before = logsWhatOthersFound ? searchedRead : searched.Count;
            bool found = searched.WorkOut(ut, MayWork);
            if (!found && searched.Count == searchedRead)
                return;
            if (!found && !logsWhatOthersFound)
                before = searched.Count;
            var ic = CultureInfo.InvariantCulture;
            for (int i = before; i < searched.Count; i++)
            {
                LaunchTimingEntry timing = searched.TimingOf(i);
                ParsekLog.Info("MissionPeriodicity",
                    $"launch worked out: mission={searchedTag} launch={i.ToString(ic)} " +
                    $"at={searched.LaunchUTOf(i).ToString("F2", ic)} plays={timing.EffectiveSpanSeconds.ToString("F0", ic)} " +
                    $"clean={(timing.WithinTolerance ? "1" : "0")} {timing.Path}");
            }
            if (found && searched.Count == before)
                ParsekLog.Info("MissionPeriodicity", $"launch worked out: mission={searchedTag} no launch after {before.ToString(ic)}");
            if (searched.Count > 0)
                FirstLaunchUT = searched.LaunchUTOf(0);
            MeasureSearchedIntervals();
        }

        private void MeasureSearchedIntervals()
        {
            searchedRead = searched.Count;
            double least = double.PositiveInfinity, most = double.NegativeInfinity;
            allLaunchesWithinTolerance = true;
            for (int i = 0; i < searched.Count; i++)
            {
                allLaunchesWithinTolerance &= searched.TimingOf(i).WithinTolerance;
                if (i == 0)
                    continue;
                double gap = searched.LaunchUTOf(i) - searched.LaunchUTOf(i - 1);
                least = Math.Min(least, gap);
                most = Math.Max(most, gap);
            }
            bool any = searched.Count > 1;
            MinIntervalSeconds = any ? least : double.NaN;
            MaxIntervalSeconds = any ? most : double.NaN;
            AverageIntervalSeconds = any
                ? (searched.LaunchUTOf(searched.Count - 1) - searched.LaunchUTOf(0)) / (searched.Count - 1) : double.NaN;
        }

        private bool SearchedTryResolveActive(double ut, out double launchUT, out long cycleIndex)
        {
            WorkOutUntil(ut);
            cycleIndex = searched.IndexAt(ut);
            launchUT = cycleIndex >= 0 ? searched.LaunchUTOf((int)cycleIndex) : double.NaN;
            cycleIndex = Math.Max(cycleIndex, 0);
            return !double.IsNaN(launchUT);
        }

        private bool SearchedTryGetLaunchUT(long cycleIndex, out double launchUT)
        {
            bool known = cycleIndex >= 0 && cycleIndex < searched.Count;
            launchUT = known ? searched.LaunchUTOf((int)cycleIndex) : double.NaN;
            return known;
        }

        private double SearchedNextLaunchAfter(double ut)
        {
            WorkOutUntil(ut);
            int next = searched.IndexAt(ut) + 1;
            return next < searched.Count ? searched.LaunchUTOf(next) : double.NaN;
        }

        private bool SearchedTryGetTiming(long cycleIndex, out LaunchTimingEntry entry)
        {
            bool known = cycleIndex >= 0 && cycleIndex < searched.Count;
            entry = known ? searched.TimingOf((int)cycleIndex) : default;
            return known;
        }
    }
}
