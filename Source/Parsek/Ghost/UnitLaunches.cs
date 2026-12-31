using System;

namespace Parsek
{
    /// <summary>The launches of a unit without a launch list, which read the unit they belong to.</summary>
    internal abstract class SteppedLaunches : LaunchTimings
    {
        protected GhostPlaybackLogic.LoopUnit unit;
        protected bool leavesEarly;

        // The unit holds its launches and they read the unit, so the unit binds itself once it is complete.
        internal void Bind(in GhostPlaybackLogic.LoopUnit complete)
        {
            unit = complete;
            leavesEarly = complete.LaunchHoldEngaged;
        }

        // Mirrors the span clock (GhostPlaybackLogic.ComputeSpanLoopFrame): the span less its cuts, plus
        // that launch's arrival hold, and its docked waits (WithSecondWait).
        internal override double EndUT(long launch)
        {
            double span = unit.SpanEndUT - unit.SpanStartUT;
            if (span <= 0.0 || launch < 0)
                return double.NaN;
            return GhostPlaybackLogic.LiveUTAfterArrivalHold(unit, launch, span)
                + (unit.ArrivalTurnSource?.SecondWait?.AllSeconds(launch) ?? 0.0);
        }

        /// <summary>A flight between planets that is drawn against the stations it docks with leaves and arrives
        /// when each is in its place, so nothing is left over. A launch that found no way to its second station too
        /// meets none there (<see cref="GhostPlaybackLogic.SecondWaitAtTarget.MissesTheNextStation"/>), and of the
        /// stations round several moons it may miss some.</summary>
        internal override bool TryGetActiveStationLeftover(
            double ut, int laterDock, out long launch, out double leftoverSeconds)
        {
            leftoverSeconds = 0.0;
            if (unit.StationApproach != null && unit.ReaimPlan.HasValue && TryGetActive(ut, out launch))
                return laterDock == 0 || (unit.ReaimPlan.Value.MeetsMoonStation(StationOf(laterDock), launch)
                    && (laterDock != GhostPlaybackLogic.SecondWaitAtTarget.NextStationDock
                        || unit.ArrivalTurnSource?.SecondWait?.MissesTheNextStation(launch) != true));
            return base.TryGetActiveStationLeftover(ut, laterDock, out launch, out leftoverSeconds);
        }

        internal override bool LeavesOut(long launch)
            => launch >= 0 && unit.ReaimPlan?.SkipsMissedStations == true && !unit.ReaimPlan.Value.MeetsAllMoonStations(launch);

        private uint StationOf(int laterDock)
        {
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (plan.LaterDock == laterDock)
                    return plan.StationPid;
            return 0;
        }

        internal override bool TryGetGaps(out double typicalSeconds, out double longestSeconds)
        {
            typicalSeconds = longestSeconds = GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit);
            if (double.IsNaN(typicalSeconds) || double.IsInfinity(typicalSeconds) || !(typicalSeconds > 0.0))
                return false;
            if (unit.ReaimPlan?.SkipsMissedStations == true)
                CountSent(1, out typicalSeconds, out longestSeconds);
            return true;
        }

        internal override double StepSeconds => GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit);
    }

    /// <summary>
    /// Launches one step of the unit's cadence apart, a launch
    /// hold's early departure (<see cref="GhostPlaybackLogic.ComputeLoopInstanceLaunchAdvanceSeconds"/>)
    /// taken off. Transfer windows between planets are such steps.
    /// </summary>
    internal sealed class EvenLaunches : SteppedLaunches
    {
        internal override bool EvenlySpaced => !leavesEarly;

        internal override bool TryGetActive(double ut, out long launch)
            => GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out _, out launch);

        internal override double LaunchUT(long launch)
            => launch < 0 ? double.NaN
                : launch == 0 ? GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit)
                : unit.PhaseAnchorUT + launch * unit.CadenceSeconds
                    - GhostPlaybackLogic.ComputeLoopInstanceLaunchAdvanceSeconds(unit, launch, unit.CadenceSeconds);

        /// <summary>
        /// The step is the one the engine launches on: the overlap cadence when that is shorter than
        /// the time a launch plays, else the span-clock cadence. Either is already a whole multiple of
        /// the period the mission is locked to. A step whose cadence is unusable names the anchor, the
        /// only launch there is. The early departure is the uncapped one the clock draws; the warp lead
        /// is the warp's own (<c>TimeJumpManager.ApplyJumpLead</c>), so it is not in here. Pure.
        /// </summary>
        internal override double NextLaunchUT(double nowUT)
        {
            double anchor = unit.PhaseAnchorUT;
            if (double.IsNaN(anchor) || double.IsInfinity(anchor))
                return double.NaN;
            double interval = unit.OverlapCadenceSeconds < GhostPlaybackLogic.PlayedSpanSeconds(unit)
                ? unit.OverlapCadenceSeconds
                : unit.CadenceSeconds;
            if (double.IsNaN(interval) || double.IsInfinity(interval) || interval <= 0.0)
                return anchor;

            // Before the anchor the next launch is the anchor's own, never a negative one.
            double n = Math.Ceiling((nowUT - anchor) / interval - 1e-9);
            if (n < 0.0)
                n = 0.0;
            double next = anchor + n * interval;
            // Rounding must not name a launch that is over.
            if (next < nowUT - 1e-6)
                next += interval;

            if (unit.LaunchHoldEngaged)
            {
                long launch = (long)Math.Round((next - anchor) / interval);
                next -= GhostPlaybackLogic.ComputeLoopInstanceLaunchAdvanceSeconds(unit, launch, interval);
                // It has left already: the one after it.
                if (next < nowUT - 1e-6)
                    next = anchor + (launch + 1) * interval
                        - GhostPlaybackLogic.ComputeLoopInstanceLaunchAdvanceSeconds(unit, launch + 1, interval);
            }
            return next;
        }
    }

    /// <summary>The launches of a flight between planets that starts at a moon: each at that moon's own
    /// time near the window (<see cref="Parsek.Reaim.MoonLaunchTiming"/>), not on the even step.</summary>
    internal sealed class MoonLaunches : SteppedLaunches
    {
        private readonly Parsek.Reaim.MoonLaunchTiming moon;
        private readonly double anchorUT;
        private readonly double cadenceSeconds;

        internal MoonLaunches(Parsek.Reaim.MoonLaunchTiming moon, double anchorUT, double cadenceSeconds)
        {
            this.moon = moon;
            this.anchorUT = anchorUT;
            this.cadenceSeconds = cadenceSeconds;
        }

        internal override bool TryGetActive(double ut, out long launch)
            => moon.TryResolveWindow(ut - anchorUT, out launch);

        internal override double LaunchUT(long launch)
            => launch < 0 ? double.NaN
                : anchorUT + (launch * cadenceSeconds + moon.LaunchOffsetSeconds(launch));

        internal override double WaitSeconds(long launch)
            => launch >= 0 && moon.Climb?.Moon != null ? moon.WindowAt(launch).WaitSeconds : 0.0;

        internal override double NextLaunchUT(double nowUT)
            => double.IsNaN(anchorUT) || double.IsInfinity(anchorUT)
                ? double.NaN : moon.NextLaunchUT(anchorUT, nowUT);
    }

    /// <summary>
    /// The launches of a flight with several ships under way, counted over all of them
    /// (<see cref="GhostPlaybackLogic.FlightShips"/>). A number below its ship's first has no launch: NaN.
    /// Where more ships than allowed would be under way the step is not quite even.
    /// </summary>
    internal sealed class ShipLaunches : LaunchTimings
    {
        private readonly GhostPlaybackLogic.FlightShips ships;
        private readonly double stepSeconds;

        internal ShipLaunches(GhostPlaybackLogic.FlightShips ships, double stepSeconds)
        {
            this.ships = ships;
            this.stepSeconds = stepSeconds;
        }

        internal override bool TryGetActive(double ut, out long launch)
        {
            launch = -1L;
            for (int s = 0; s < ships.Clocks; s++)
                if (ships[s].Launches.TryGetActive(ut, out long own) && (own = Math.Min(own, ships.LastCycleOf(s))) >= 0L)
                    launch = Math.Max(launch, ships.LaunchOf(s, own));
            return launch >= 0L;
        }

        /// <summary>Between two launches that leave their station together
        /// (<see cref="Parsek.Reaim.ClimbToStation.Moon"/>): whoever counts them has one after the other, in the order of
        /// their windows. Each ship is drawn at its own unit's time.</summary>
        internal const double TogetherSeconds = 0.01;

        internal override double LaunchUT(long launch)
        {
            double ut = OwnLaunchUT(launch);
            if (double.IsNaN(ut) || ships[0].MoonLaunch?.Climb?.Moon == null)
                return ut;
            double before = double.NegativeInfinity;
            for (long earlier = launch - ships.Count + 1; earlier < launch; earlier++)
            {
                double own = OwnLaunchUT(earlier);
                if (!double.IsNaN(own))
                    before = Math.Max(own, before + TogetherSeconds);
            }
            return Math.Max(ut, before + TogetherSeconds);
        }

        private double OwnLaunchUT(long launch)
            => launch >= 0L && ships.TryGetShip(launch, out int ship, out long own)
                ? ships[ship].Launches.LaunchUT(own) : double.NaN;

        internal override double WaitSeconds(long launch)
            => launch >= 0L && ships.TryGetShip(launch, out int ship, out long own)
                ? ships[ship].Launches.WaitSeconds(own) : 0.0;

        internal override bool LeavesOut(long launch)
            => ships.TryGetShip(launch, out int ship, out long own)
                && (ships[ship].Launches.LeavesOut(own) || ships.IsOvertaken(launch));

        internal override double EndUT(long launch)
            => launch >= 0L && ships.TryGetShip(launch, out int ship, out long own)
                ? ships[ship].Launches.EndUT(own) : double.NaN;

        /// <summary>One search finds the launches of all the ships in the order they leave, so a launch of any ship after
        /// <paramref name="nowUT"/> means that every launch before it is known.</summary>
        internal override bool IsBeingWorkedOut(double nowUT)
        {
            for (int s = 0; s < ships.Count; s++)
                if (!ships[s].Launches.IsBeingWorkedOut(nowUT))
                    return false;
            return true;
        }

        internal override double NextLaunchUT(double nowUT) => ships.NextLaunchUT(nowUT);

        internal override bool TryGetGaps(out double typicalSeconds, out double longestSeconds)
        {
            typicalSeconds = longestSeconds = stepSeconds;
            if (!(stepSeconds > 0.0) || double.IsInfinity(stepSeconds))
                return false;
            if (ships[0].ReaimPlan?.SkipsMissedStations == true)
                CountSent(1, out typicalSeconds, out longestSeconds);
            return true;
        }

        internal override double StepSeconds => stepSeconds;
    }
}
