using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The launches of a unit whose launch <see cref="Launch"/> is over while nothing else of it flies
    /// (<see cref="GhostPlaybackLogic.LoopUnit.WithLaunches"/>): whoever asks which launch is up after its end gets that one,
    /// where the unit's own launches name the next, which did not leave. What is asked about a launch by its number, and when
    /// the next one leaves, is theirs.
    /// </summary>
    internal sealed class EndedRunLaunches : LaunchTimings
    {
        // The last moment that is still the ended launch's lies just before the next one leaves, which may be the same instant.
        private const double LastStepBackSeconds = 2e-3;

        private readonly LaunchTimings of;
        private readonly double lastUT;

        private EndedRunLaunches(LaunchTimings of, long launch, double lastUT)
        {
            this.of = of;
            Launch = launch;
            this.lastUT = lastUT;
        }

        /// <summary>Null when the launches do not name <paramref name="launch"/> at its own end: an early departure has taken
        /// its place, or its end is not known.</summary>
        internal static EndedRunLaunches TryCreate(LaunchTimings of, long launch)
        {
            double endUT = of == null || launch < 0 ? double.NaN : of.EndUT(launch);
            if (double.IsNaN(endUT) || double.IsInfinity(endUT))
                return null;
            for (double back = LoopTiming.BoundaryEpsilon; back <= LastStepBackSeconds; back *= 10.0)
                if (of.TryGetActive(endUT - back, out long active) && active == launch)
                    return new EndedRunLaunches(of, launch, endUT - back);
            return null;
        }

        internal long Launch { get; }

        internal override long EndedLaunch => Launch;

        private double Within(double ut) => ut > lastUT ? lastUT : ut;

        internal override bool TryGetActive(double ut, out long launch) => of.TryGetActive(Within(ut), out launch);
        internal override bool TryGetActiveTiming(double ut, out long launch, out LaunchTimingEntry timing)
            => of.TryGetActiveTiming(Within(ut), out launch, out timing);
        internal override bool TryGetActiveStationLeftover(double ut, int laterDock, out long launch, out double leftoverSeconds)
            => of.TryGetActiveStationLeftover(Within(ut), laterDock, out launch, out leftoverSeconds);

        /// <summary>The body turns on after the end, so both times are asked back by as much: the same shift, of the ended
        /// launch.</summary>
        internal override double PlanetTurnSeconds(double ut, double loopUT, bool onStationClock, int member = -1)
            => of.PlanetTurnSeconds(Within(ut), loopUT - (ut - Within(ut)), onStationClock, member);

        internal override double? ExtraSecondsToGroundPiece(double ut, double loopUT, int member, double pieceUT)
            => of.ExtraSecondsToGroundPiece(Within(ut), loopUT, member, pieceUT);
        internal override bool TurnsItsPathAt(double ut) => of.TurnsItsPathAt(Within(ut));
        internal override bool ComesTurnedToDock(double ut, double dockUT) => of.ComesTurnedToDock(Within(ut), dockUT);
        internal override LoopPathTurn.Wait PathWait(double ut, double loopUT, int member) => of.PathWait(Within(ut), loopUT, member);

        internal override void SetStayedHome(IReadOnlyList<double> windowUTs, double toleranceSeconds)
            => of.SetStayedHome(windowUTs, toleranceSeconds);
        internal override bool StayedHome(long launch) => of.StayedHome(launch);

        internal override bool IsListed => of.IsListed;
        internal override bool EvenlySpaced => of.EvenlySpaced;
        internal override double LaunchUT(long launch) => of.LaunchUT(launch);
        internal override double WaitSeconds(long launch) => of.WaitSeconds(launch);
        internal override bool LeavesOut(long launch) => of.LeavesOut(launch);
        internal override double NextLaunchUT(double nowUT) => of.NextLaunchUT(nowUT);
        internal override double StepSeconds => of.StepSeconds;
        internal override bool TryGetRecheckUT(double nowUT, out double recheckUT, out double searchedUntilUT)
            => of.TryGetRecheckUT(nowUT, out recheckUT, out searchedUntilUT);
        internal override bool IsBeingWorkedOut(double nowUT) => of.IsBeingWorkedOut(nowUT);
        internal override double EndUT(long launch) => of.EndUT(launch);
        internal override double FlightEndUT(long launch) => of.FlightEndUT(launch);
        internal override bool TryGetEventUT(long launch, double recordedUT, out double liveUT)
            => of.TryGetEventUT(launch, recordedUT, out liveUT);
        internal override double NextExtraSeconds(double nowUT) => of.NextExtraSeconds(nowUT);
        internal override bool TryGetCircling(long launch, bool later, out LadderCircling circling, out CirclingDeparture departure)
            => of.TryGetCircling(launch, later, out circling, out departure);
        internal override bool CarriesStayCuts => of.CarriesStayCuts;
        internal override string RefuseStayCuts(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts)
            => of.RefuseStayCuts(cuts, leadCuts);
        internal override MissionRelaunchSchedule StationLadder => of.StationLadder;
        internal override bool MeetsAlways(int laterDock) => of.MeetsAlways(laterDock);
        internal override bool TryGetStationTurn(
            long launch, out double offsetSeconds, out double turnedSeconds, out double leftoverSeconds)
            => of.TryGetStationTurn(launch, out offsetSeconds, out turnedSeconds, out leftoverSeconds);
        internal override bool TryGetTurnAtLaterDock(
            long launch, int laterDock, double dockUT, string bodyName, out double offsetSeconds, out double turnedSeconds, out double changedUntilUT)
            => of.TryGetTurnAtLaterDock(launch, laterDock, dockUT, bodyName, out offsetSeconds, out turnedSeconds, out changedUntilUT);
        internal override bool TryGetStartStation(
            out uint pid, out double biasSeconds, out double periodSeconds, double dockUT = double.NaN)
            => of.TryGetStartStation(out pid, out biasSeconds, out periodSeconds, dockUT);
        internal override double? ConicsTurnFromUT(int member) => of.ConicsTurnFromUT(member);
        internal override bool PlaysOnAfterWait(string recordingId, out double waitUT) => of.PlaysOnAfterWait(recordingId, out waitUT);
        internal override bool LeavesOutDroppedStage(int index, long launch) => of.LeavesOutDroppedStage(index, launch);
        internal override LoopPathTurn PathTurn => of.PathTurn;
        internal override LoopPathTurn PathTurnOf(string recordingId) => of.PathTurnOf(recordingId);
        internal override bool AimsItsCoasts => of.AimsItsCoasts;
        internal override bool TryGetAimedLaunch(long launch, out MoonTurn moon, out MoonLaunch aim)
            => of.TryGetAimedLaunch(launch, out moon, out aim);
        internal override bool AimsItsWaysDown => of.AimsItsWaysDown;
        internal override IAimedLaunch WithWaysDown(long launch, IAimedLaunch onTheWay, ref double offsetSeconds)
            => of.WithWaysDown(launch, onTheWay, ref offsetSeconds);
        internal override bool TryGetGaps(out double typicalSeconds, out double longestSeconds)
            => of.TryGetGaps(out typicalSeconds, out longestSeconds);
        internal override double MinIntervalSeconds => of.MinIntervalSeconds;
        internal override double MaxIntervalSeconds => of.MaxIntervalSeconds;
        internal override bool AllWithinTolerance => of.AllWithinTolerance;
    }
}
