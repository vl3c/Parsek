using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A flight from the ground by a low, round orbit to a station round the same body, which goes round that
    // orbit until the station is in place (LowOrbitLaunch).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// Times a flight from the ground to a station by a longer stay in the low orbit it was flown by (owner ruling 2026-12-24). It is for a station that seldom passes the launch site as
        /// recorded: a high, a stretched or a tilted one. A launch without the longer orbit
        /// (<see cref="TimeByStationOverhead"/>, else the windows) stays wherever it is there as soon, within
        /// one lap of the low orbit on the average. A refusal's reason is on one rate-limited line.
        /// </summary>
        internal static string TimeByLowOrbit(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (!request.Settings.TurnsGroundLaunch)
                return LaunchRefusals.GroundLaunchNotTurned;
            if (request.OriginRead)
                return LaunchRefusals.StartsAtStation;
            if (request.Settings.FollowsEarlierRules)
                return LaunchRefusals.TimedAsBefore;
            Mission mission = request.Mission;
            bool keepsChain = request.Settings.CountsFromItsAnchor || request.Settings.KeepsLaunchChain;
            string refusal, reason;
            if (!request.Settings.CountsFromItsAnchor && keepsChain && mission.RouteLadderBaseDeferred)
            {
                refusal = LaunchRefusals.BaseDeferred;
                reason = "base deferred (no usable UT for the route's cursors yet)";
            }
            else
            {
                LowOrbitLaunch low = ReadLowOrbitLaunch(request, out PhaseConstraint station, out refusal, out reason);
                if (low != null)
                {
                    if (TimeByTurnedGrid(request, launch, station, low, null, default, FurtherStations.None, " by a longer low orbit", keepsChain))
                        return null;
                    refusal = LaunchRefusals.NoSchedule;
                    reason = "the schedule did not build";
                }
            }
            if (!SuppressLogging && refusal != LaunchRefusals.NotGroundToOneStation)
                ParsekLog.VerboseRateLimited("Mission", "low-orbit-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} stays in its low orbit " +
                    $"as recorded: {reason}", 10.0);
            return refusal;
        }

        /// <summary>The launches of such a flight, or null with <paramref name="refusal"/> and its
        /// <paramref name="reason"/> in words. Pure apart from the station read.</summary>
        internal static LowOrbitLaunch ReadLowOrbitLaunch(
            in LaunchPlanRequest request, out PhaseConstraint station, out string refusal, out string reason)
        {
            var source = request.Bodies as IStationGeometrySource;
            ConstraintExtraction extraction = request.Extraction;
            StationLockResult stationLock = request.StationLock;
            StationOverhead overhead = ReadStationOverhead(
                extraction, stationLock, request.Committed, request.MemberIndices, request.LeavesDockedTimeOut,
                source, out station, out refusal, out reason);
            if (overhead == null && refusal != LaunchRefusals.NoPassOverTheSite && refusal != LaunchRefusals.RarerThanWaiting)
                return null;
            if (StationNextLock.FocusFor(request.Mission, request.Trip).IsSet)
            {
                refusal = LaunchRefusals.FliesOnToAnotherStation;
                reason = "the flight goes on to another station";
                return null;
            }
            LowOrbitLaunch low = ReadLowOrbitTo(request, station, double.NegativeInfinity, null, out refusal, out reason);
            if (low == null)
                return null;

            // What the flight waits for on the average without it.
            double without = overhead?.MeanDelaySeconds() ?? StationOverhead.UnturnedMeanDelaySeconds(
                source.BodyRotationOf(extraction.LaunchBodyName).Value.RotationPeriod, station.PeriodSeconds, stationLock.ToleranceSeconds, stationLock.BiasSeconds);
            double with = low.MeanDelaySeconds();
            refusal = null;
            if (with + 2.0 * Math.PI / Math.Abs(low.LowOrbit.Rate) < without)
                return low;
            var ic = CultureInfo.InvariantCulture;
            refusal = LaunchRefusals.NoSooner;
            reason = $"the station is met as soon without a longer low orbit [{low}] " +
                $"delay={with.ToString("F0", ic)}s without={without.ToString("F0", ic)}s";
            return null;
        }

        /// <summary>The launches that wait in the first low orbit after <paramref name="fromUT"/> for
        /// <paramref name="station"/>, on the passes of <paramref name="start"/> when the flight leaves a station
        /// (<see cref="ReadGroundBetweenStations"/>); null with the reason. The station is locked, and all of the
        /// flight is round one body.</summary>
        private static LowOrbitLaunch ReadLowOrbitTo(
            in LaunchPlanRequest request, in PhaseConstraint station, double fromUT, StationOverhead start,
            out string refusal, out string reason)
        {
            var source = (IStationGeometrySource)request.Bodies;
            ConstraintExtraction extraction = request.Extraction;
            StationLockResult stationLock = request.StationLock;
            refusal = LaunchRefusals.NoLowOrbit;
            Recording ship = ShipThatDocks(request);
            TrajectoryMath.BoundaryFrame.BodyRotation planet = source.BodyRotationOf(extraction.LaunchBodyName) ?? default;
            double meetingUT = stationLock.Meeting.UT;
            List<Recording> riders = CollectLoopRiders(request.Committed, request.MemberIndices, request.Tree);
            LowOrbitWait wait = LowOrbitWait.TryFind(
                DrawnPieces(request.MemberWindowByIndex, request.Committed, riders, fromUT),
                ship.VesselPersistentId, planet, meetingUT, out reason, first: true);
            if (wait == null)
                return null;
            var shipIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (int m in request.MemberIndices)
                if (request.Committed[m].VesselPersistentId == wait.Ship)
                    shipIds.Add(request.Committed[m].RecordingId ?? "");
            foreach (double ut in CollectDockEventUTs(request.Tree, shipIds))
                if (ut > wait.LeaveUT - 1.0 && ut < meetingUT - 1.0)
                {
                    reason = "it docks or undocks between its low orbit and the station";
                    return null;
                }

            // The landing waits for its place after a longer low orbit as it does after changed laps.
            refusal = LaunchRefusals.BackToThePlanet;
            var run = new PhasingKnobInput { RunStartUT = wait.LeaveUT, RunEndUT = meetingUT, BodyName = wait.BodyName };
            var landing = new LandingAfterLaps();
            reason = ReadLanding(
                landing, run, request.Tree, extraction, request.MemberWindowByIndex, request.Committed, request.Bodies,
                HiddenAtTheStation(request));
            if (reason != null)
                return null;
            AddDroppedStages(
                landing, run, wait.BodyName, request.Tree, request.MemberWindowByIndex, request.Committed, request.Bodies);
            if (!TryReadCompanions(wait, request, riders, out LowOrbitCompanions companions, out reason, landing))
                return null;

            refusal = LaunchRefusals.NoPassOverTheSite;
            LowOrbitLaunch low = LowOrbitLaunch.TryBuild(
                wait, stationLock.Meeting,
                source.ReadStationOrbit(stationLock.Candidate.StationPid, stationLock.Candidate.StationGuid), planet,
                stationLock.BiasSeconds, stationLock.ToleranceSeconds, MissionPeriodicity.LateLimitSecondsFor(station),
                stationLock.LeadSeconds, out reason, companions, landing, start);
            if (low != null)
                refusal = null;
            return low;
        }

        // The member that flies to the dock the launches are timed to; the unit's first one when the dock is
        // not among them.
        private static Recording ShipThatDocks(in LaunchPlanRequest request)
        {
            Recording carrier = request.StationLock.Candidate.OwnerIsStation ? null : request.StationLock.Candidate.Carrier;
            for (int i = 0; carrier != null && i < request.MemberIndices.Count; i++)
                if (ReferenceEquals(request.Committed[request.MemberIndices[i]], carrier))
                    return carrier;
            return request.Committed[request.MemberIndices[0]];
        }
    }
}
