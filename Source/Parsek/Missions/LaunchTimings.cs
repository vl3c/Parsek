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
    ///
    /// <para>A list need not have a period, and its next launch may still be being worked out: NaN then,
    /// with <see cref="TryGetRecheckUT"/>. A reader draws or counts nothing until it is known. It never
    /// waits for it and never asks for launches further ahead than it needs, since each may cost a
    /// search.</para>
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

        /// <summary>The waits and cuts of the launch up at <paramref name="ut"/>. False when every
        /// launch of the unit flies the same ones (they are on the unit then), or this one flies as
        /// recorded. Costs nothing on a unit without a list.</summary>
        internal virtual bool TryGetActiveTiming(double ut, out long launch, out LaunchTimingEntry timing)
        {
            launch = 0;
            timing = default;
            return false;
        }

        /// <summary>When launch <paramref name="launch"/> has played its recorded flight to the end, its
        /// waits and cuts counted; NaN when there is no such launch. An early departure does not move it:
        /// what it borrows is waited out on the way.</summary>
        internal abstract double EndUT(long launch);

        /// <summary>When launch <paramref name="launch"/> plays recorded time <paramref name="recordedUT"/>,
        /// the waits before it counted. False where that has to be searched for on the clock.</summary>
        internal virtual bool TryGetEventUT(long launch, double recordedUT, out double liveUT)
        {
            liveUT = double.NaN;
            return false;
        }

        /// <summary>How much longer than recorded the next launch after <paramref name="nowUT"/> plays
        /// (negative = shorter): the waits a station run changes. 0 on every other list, whose own waits a
        /// route's run length does not count, and before a launch is known.</summary>
        internal virtual double NextExtraSeconds(double nowUT) => 0.0;

        /// <summary>The circling orbit launch <paramref name="launch"/> burns onto, on its way out or on
        /// the leg after its first dock (<paramref name="later"/>), with the recorded departure it was
        /// worked out from. False when that leg flies its orbit as recorded.</summary>
        internal virtual bool TryGetCircling(
            long launch, bool later, out LadderCircling circling, out CirclingDeparture departure)
        {
            circling = null;
            departure = null;
            return false;
        }

        /// <summary>True when the launches of a list leave out a stop's docked time. Without a list the
        /// cuts are the unit's (<c>GhostPlaybackLogic.CarriesStaticCuts</c>).</summary>
        internal virtual bool CarriesStayCuts => false;

        /// <summary>The launch up at <paramref name="ut"/> and by how much time it misses the station it
        /// docks at: the one it is timed to, or the one its way back ends at
        /// (<paramref name="laterDock"/>). False when the launch meets no station there, which costs
        /// nothing to ask without a list.</summary>
        internal virtual bool TryGetActiveStationLeftover(
            double ut, bool laterDock, out long launch, out double leftoverSeconds)
        {
            launch = 0;
            leftoverSeconds = double.NaN;
            return false;
        }

        /// <summary>The real station the launches start from, with where the recording had it on its orbit
        /// (<c>MissionRelaunchSchedule.TryGetLadderStartStation</c>). False without one.</summary>
        internal virtual bool TryGetStartStation(out uint pid, out double biasSeconds, out double periodSeconds)
        {
            pid = 0u;
            biasSeconds = periodSeconds = double.NaN;
            return false;
        }

        /// <summary>
        /// How much later than recorded the launch up at <paramref name="ut"/> plays recorded time
        /// <paramref name="loopUT"/>, which is how long the planet has turned on under what is fixed to it.
        /// 0 for a launch flown as recorded, unless <paramref name="onStationClock"/>: a ship drawn on a
        /// station approach's clock is off its recorded place by the skew there too. A stretch of
        /// <paramref name="member"/> (-1 = none) that keeps its place over the ground after changed laps
        /// takes only what comes after them (<see cref="LandingAfterLaps"/>). Always 0 without a list:
        /// there the shift belongs to each member (<c>LoopUnit.LaunchCutForCycle</c>).
        /// </summary>
        internal virtual double PlanetTurnSeconds(
            double ut, double loopUT, bool onStationClock, int member = -1) => 0.0;

        /// <summary>True when every launch is turned with the planet it starts from.</summary>
        internal virtual bool TurnsWithGround => false;

        /// <summary>The shortest and longest gap of the first launches of a list; NaN for even steps,
        /// whose gap is the unit's cadence, and for a list that does not know them.</summary>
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
        private readonly double spanStartUT;
        private readonly double spanSeconds;

        internal ListedLaunches(MissionRelaunchSchedule schedule, double spanStartUT, double spanEndUT)
        {
            this.schedule = schedule;
            this.spanStartUT = spanStartUT;
            spanSeconds = spanEndUT - spanStartUT;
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

        internal override double EndUT(long launch)
        {
            if (!(spanSeconds > 0.0) || launch < 0 || !schedule.TryGetLaunchUT(launch, out double launchUT))
                return double.NaN;
            return launchUT + (schedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing)
                ? GhostPlaybackLogic.EffectiveLaunchSpanSeconds(timing, spanSeconds) : spanSeconds);
        }

        internal override bool TryGetEventUT(long launch, double recordedUT, out double liveUT)
        {
            liveUT = double.NaN;
            if (!schedule.TryGetLadderLaunch(launch, out LadderLaunch l))
                return false;
            liveUT = l.LaunchUT + (recordedUT - spanStartUT) + schedule.LadderEventShiftSeconds(l, recordedUT);
            return !double.IsNaN(liveUT) && !double.IsInfinity(liveUT);
        }

        internal override double NextExtraSeconds(double nowUT)
            => schedule.TryGetLadderLaunchAfter(nowUT, out LadderLaunch next)
                ? schedule.LadderExtraSeconds(next.Cycle) : 0.0;

        internal override bool TryGetCircling(
            long launch, bool later, out LadderCircling circling, out CirclingDeparture departure)
        {
            circling = !schedule.TryGetLadderLaunch(launch, out LadderLaunch l) ? null
                : later ? l.CirclingBack : l.Circling;
            departure = later ? schedule.LadderCirclingBackTable : schedule.LadderCirclingTable;
            return circling != null;
        }

        internal override bool CarriesStayCuts => schedule.CarriesStayCuts;

        internal override bool TryGetActiveStationLeftover(
            double ut, bool laterDock, out long launch, out double leftoverSeconds)
        {
            leftoverSeconds = double.NaN;
            return schedule.TryResolveActiveLaunch(ut, out _, out launch)
                && (laterDock
                    ? schedule.TryGetLaterStationLeftoverSeconds(launch, out leftoverSeconds)
                    : schedule.TryGetStationLeftoverSeconds(launch, out leftoverSeconds));
        }

        internal override bool TryGetStartStation(out uint pid, out double biasSeconds, out double periodSeconds)
            => schedule.TryGetLadderStartStation(out pid, out biasSeconds, out periodSeconds);

        internal override double PlanetTurnSeconds(
            double ut, double loopUT, bool onStationClock, int member = -1)
        {
            if (!schedule.TryResolveActiveLaunch(ut, out double launchUT, out long launch))
                return 0.0;
            bool retimed = schedule.LaunchRetimesCoast(launch);
            if (!retimed && !onStationClock)
                return 0.0;
            double shift = GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(
                schedule, member, launch, ut, launchUT, loopUT, spanStartUT);
            return retimed || LoopTurnBack.IsUsableOffset(shift) ? shift : 0.0;
        }

        internal override bool TurnsWithGround => schedule.TurnsWithGround;
        internal override double MinIntervalSeconds => schedule.MinIntervalSeconds;
        internal override double MaxIntervalSeconds => schedule.MaxIntervalSeconds;
        internal override bool AllWithinTolerance => schedule.AllLaunchesWithinTolerance;
    }
}
