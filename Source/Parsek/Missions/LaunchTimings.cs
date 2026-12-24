namespace Parsek
{
    /// <summary>
    /// The launches of one loop unit, answered the same way whether they come from a launch list
    /// (<see cref="MissionRelaunchSchedule"/>), an even step, or transfer windows between planets
    /// (step 4 of docs/dev/plans/plan-one-launch-planner.md). A reader asks
    /// <see cref="GhostPlaybackLogic.LoopUnit.Launches"/> and never which of them the unit carries.
    ///
    /// <para>A launch is named by the number the span clock counts it with: the ghost states, the
    /// routes' saved cursors and the re-aim window index are that number. It starts at 0, except on a
    /// station ladder, whose chain keeps its absolute cycles over a rebuild.</para>
    /// </summary>
    internal abstract class LaunchTimings
    {
        /// <summary>True when the launches are a searched list with uneven gaps, false when they are
        /// steps of the unit's cadence (a launch hold or a moon may still move each one). The number of a
        /// listed launch cannot be converted to another clock's by arithmetic.</summary>
        internal virtual bool IsListed => false;

        /// <summary>The newest launch that is up at <paramref name="ut"/>. False before the first. The
        /// next one may already have left early while this one still flies (the launch hold).</summary>
        internal abstract bool TryGetActive(double ut, out long launch);

        /// <summary>When launch <paramref name="launch"/> leaves, an early departure taken off; NaN
        /// when there is no such launch or it has not been resolved yet.</summary>
        internal abstract double LaunchUT(long launch);

        /// <summary>When the next launch leaves; NaN when none is known. A listed launch is strictly
        /// after <paramref name="nowUT"/>, a step may be <paramref name="nowUT"/> itself. On a unit
        /// that overlaps itself this counts every copy's launch.</summary>
        internal abstract double NextLaunchUT(double nowUT);

        /// <summary>While no next launch is known: when the search for one goes on, and up to where it
        /// has looked. False when nothing is being searched.</summary>
        internal virtual bool TryGetRecheckUT(double nowUT, out double recheckUT, out double searchedUntilUT)
        {
            recheckUT = searchedUntilUT = double.NaN;
            return false;
        }

        /// <summary>True while the next launch is not known only because its search is still under way.</summary>
        internal virtual bool IsBeingWorkedOut(double nowUT) => false;

        /// <summary>The waits and cuts of the launch up at <paramref name="ut"/>. False when every
        /// launch of the unit flies the same ones (they are on the unit then), or this one flies as
        /// recorded. Costs nothing on a unit without a list.</summary>
        internal virtual bool TryGetActiveTiming(double ut, out long launch, out LaunchTimingEntry timing)
        {
            launch = 0;
            timing = default;
            return false;
        }

        /// <summary>How the path of every launch is turned; null when each is flown as recorded.</summary>
        internal virtual LoopPathTurn PathTurn => null;

        /// <summary>The shortest and longest gap of the first launches of a list; NaN for even steps,
        /// whose gap is the unit's cadence.</summary>
        internal virtual double MinIntervalSeconds => double.NaN;
        internal virtual double MaxIntervalSeconds => double.NaN;

        /// <summary>False once a listed launch had to miss what it is timed to by more than its
        /// tolerance.</summary>
        internal virtual bool AllWithinTolerance => true;
    }

    /// <summary>The launches of a <see cref="MissionRelaunchSchedule"/>.</summary>
    internal sealed class ListedLaunches : LaunchTimings
    {
        private readonly MissionRelaunchSchedule schedule;

        internal ListedLaunches(MissionRelaunchSchedule schedule)
        {
            this.schedule = schedule;
        }

        internal override bool IsListed => true;

        internal override bool TryGetActive(double ut, out long launch)
            => schedule.TryResolveActiveLaunch(ut, out _, out launch);

        internal override double LaunchUT(long launch)
            => schedule.TryGetLaunchUT(launch, out double launchUT) ? launchUT : double.NaN;

        internal override double NextLaunchUT(double nowUT) => schedule.NextLaunchAfter(nowUT);

        internal override bool TryGetRecheckUT(double nowUT, out double recheckUT, out double searchedUntilUT)
        {
            searchedUntilUT = schedule.NoLaunchScannedUntilUT;
            return schedule.TryGetNoLaunchRecheckUT(nowUT, out recheckUT);
        }

        internal override bool TryGetActiveTiming(double ut, out long launch, out LaunchTimingEntry timing)
        {
            timing = default;
            return schedule.TryResolveActiveLaunch(ut, out _, out launch)
                && schedule.TryGetLaunchTiming(launch, out timing);
        }

        internal override bool IsBeingWorkedOut(double nowUT) => schedule.IsWorkingOutAfter(nowUT);

        internal override LoopPathTurn PathTurn => schedule.PathTurn;
        internal override double MinIntervalSeconds => schedule.MinIntervalSeconds;
        internal override double MaxIntervalSeconds => schedule.MaxIntervalSeconds;
        internal override bool AllWithinTolerance => schedule.AllLaunchesWithinTolerance;
    }
}
