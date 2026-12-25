using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A flight from a planet to a station round one of its own moons, launched for every pass of the station
    // that can be flown, the rest waited out in the low orbit the ship flew first (MoonMeeting).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The launches such a mission can be taken on, or null with <paramref name="refusal"/> and its
        /// <paramref name="reason"/> in words. A flight to several moons whose stations time it meets every one of
        /// them; <paramref name="next"/> is the reading of the one it flies on to. Pure apart from the reads of the bodies and the station.
        /// </summary>
        internal static MoonMeeting ReadMoonMeeting(
            in LaunchPlanRequest request, out MoonTrip trip, out PhaseConstraint station, out StationLockResult next, out string refusal,
            out string reason)
        {
            trip = default;
            next = default;
            station = default;
            StationLockResult stationLock = request.StationLock;
            refusal = LaunchRefusals.NoDestinationStation;
            reason = "the flight meets no station in orbit";
            if (request.Extraction.Support != Support.Supported || !(request.Bodies is IMoonOrbitSource)
                || !(request.Bodies is IStationGeometrySource geometry)
                || !TryFindStation(request.Extraction, stationLock, out station))
                return null;
            refusal = LaunchRefusals.StationNotLocked;
            reason = "the station is not locked";
            if (stationLock.State != StationLockState.Locked || !stationLock.HaveMeeting)
                return null;
            List<Recording> riders = CollectLoopRiders(request.Committed, request.MemberIndices, request.Tree);
            refusal = LaunchRefusals.NotAPlanetAndItsMoon;
            List<MoonTrip.Piece> pieces = DrawnPieces(request.MemberWindowByIndex, request.Committed, riders);
            if (!MoonTrip.TryRead(pieces, GroundOf(pieces, request.Committed), request.Bodies, out trip, out reason))
                return null;
            bool several = trip.VisitsSeveralMoons && request.Settings.UsesTripStations;
            if (!several && !string.Equals(stationLock.Meeting.BodyName, trip.MoonName, StringComparison.Ordinal))
            {
                reason = "the station is not round the moon";
                return null;
            }
            LowOrbitWait lowOrbit = null;
            LowOrbitCompanions companions = null;
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(trip.PlanetName);
            if (!planet.HasValue)
            {
                reason = "the planet's turning is not known";
                return null;
            }
            if (trip.TouchesPlanet)
            {
                refusal = LaunchRefusals.NoLowOrbit;
                lowOrbit = LowOrbitWait.TryFind(
                    pieces, trip.ShipCrossings[0].Ship, planet.Value, trip.CrossingUTs[0], out reason);
                if (lowOrbit == null)
                    return null;
                refusal = LaunchRefusals.BackToThePlanet;
                if (!TryReadCompanions(lowOrbit, request, riders, out companions, out reason))
                    return null;
            }
            MoonTrip turned = trip;
            turned.TouchesPlanet = false;
            List<MoonTour.StationStop> stops = null;
            if (several && !ReadTourStations(request, out stops, out next, out refusal, out reason))
                return null;
            MoonTurn moon = TurnToMoon(turned, pieces, request.Bodies, out refusal, out reason, stops);
            if (moon == null)
                return null;
            refusal = LaunchRefusals.StationOutOfReach;
            if (several)
            {
                MoonMeeting all = MoonMeeting.TryBuild(moon, moon, lowOrbit, planet.Value.RotationPeriod, out reason, companions);
                if (all != null)
                    refusal = null;
                return all;
            }
            // The meeting point goes round the moon as fast as the moon goes round its planet.
            var withTheMoon = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = trip.MoonName, Rotates = true, RotationPeriod = moon.MeanLapSeconds,
            };
            StationLiveOrbit live = geometry.ReadStationOrbit(stationLock.Candidate.StationPid, stationLock.Candidate.StationGuid);
            // Only a ship whose approach was recorded beside the station moves across to it.
            LoopStationApproachPlan approach = StationApproachPlanBuilder.Read(
                stationLock, request.Tree, request.MemberWindowByIndex, request.Committed, out _);
            StationOverhead passes = StationOverhead.TryBuild(
                stationLock.Meeting, live, withTheMoon, stationLock.BiasSeconds, stationLock.ToleranceSeconds,
                approach?.Mode == StationApproachMode.LiveApproach ? stationLock.LeadSeconds : 0.0, out reason, MissionPeriodicity.LateLimitSecondsFor(station),
                moon.TurnRadians);
            MoonMeeting meeting = passes == null ? null
                : MoonMeeting.TryBuild(moon, passes, lowOrbit, planet.Value.RotationPeriod, out reason, companions);
            if (meeting != null)
                refusal = null;
            return meeting;
        }

        // The one station the flight meets, as it is timed.
        private static bool TryFindStation(
            in ConstraintExtraction extraction, in StationLockResult stationLock, out PhaseConstraint station)
        {
            station = default;
            int found = 0;
            for (int i = 0; extraction.Constraints != null && i < extraction.Constraints.Count; i++)
                if (extraction.Constraints[i].Kind == ConstraintKind.VesselOrbital)
                {
                    station = extraction.Constraints[i];
                    found++;
                }
            return found == 1 && stationLock.HaveCandidate && !StationLoopCancel.IsGroundMeeting(stationLock.Candidate);
        }

        // What else is up when the ship waits. False with the reason when some of it cannot be drawn then: a
        // ship that comes down on the planet afterwards would come down beside its place, unless `landing` (null
        // where nothing brings a place back) waits for it, and one that does more than go round its orbit has
        // nowhere to be while the clock stands.
        private static bool TryReadCompanions(
            LowOrbitWait wait, in LaunchPlanRequest request, IReadOnlyList<Recording> riders,
            out LowOrbitCompanions companions, out string reason, LandingAfterLaps landing = null)
        {
            companions = new LowOrbitCompanions();
            reason = null;
            IReadOnlyList<Recording> committed = request.Committed;
            HashSet<int> hidden = HiddenAtTheStation(request);
            var others = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (!hidden.Contains(m) && committed[m].VesselPersistentId != wait.Ship)
                    AddRow(others, committed[m], m);
            if (landing != null)
                foreach (string ship in new List<string>(others.Keys))
                    if (StandsBesideTheWait(others[ship], wait, request, landing))
                    {
                        foreach (int m in others[ship])
                            companions.AddStands(committed[m].RecordingId);
                        others.Remove(ship);
                    }
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in request.MemberWindowByIndex)
            {
                Recording rec = committed[member.Key];
                if (hidden.Contains(member.Key))
                    continue;
                if (landing?.Stands(member.Key) != true
                    && ComesDownAfter(rec, wait, committed, landing?.ConicsTurnFromUT(member.Key)))
                {
                    reason = $"'{rec.VesselName}' comes down on {wait.BodyName} after the low orbit [{wait}]";
                    return false;
                }
            }
            foreach (List<int> rows in others.Values)
            {
                bool before = false, after = false;
                foreach (int m in rows)
                {
                    before |= request.MemberWindowByIndex[m].StartUT < wait.LeaveUT - 1.0;
                    after |= request.MemberWindowByIndex[m].EndUT > wait.LeaveUT + 1.0;
                }
                if (!before || !after)
                    continue;
                if (!GoesOnAlone(rows, wait.LeaveUT, wait.MaxGapMeters, request.Tree, committed, request.Bodies))
                {
                    reason = $"'{committed[rows[0]].VesselName}' flies on beside the ship in the low orbit [{wait}]";
                    return false;
                }
                foreach (int m in rows)
                {
                    if (landing?.PlaysOn(committed[m].RecordingId) == true)
                    {
                        reason = $"'{committed[m].VesselName}' flies on beside the ship at both of its waits [{wait}] [{landing.Wait}]";
                        return false;
                    }
                    companions.AddGoesOn(m, committed[m].RecordingId);
                }
            }
            var stages = new HashSet<Recording>(riders);
            for (int i = 0; i < committed.Count; i++)
                if (stages.Contains(committed[i]) && ComesDownAfter(committed[i], wait, committed)
                    && !ComesDownWithTheLanding(i, landing))
                    companions.AddComesDown(i);
            return true;
        }

        // A ship that is on the ground from the wait on, all of it.
        private static bool StandsBesideTheWait(
            List<int> rows, LowOrbitWait wait, in LaunchPlanRequest request, LandingAfterLaps landing)
        {
            bool after = false;
            foreach (int m in rows)
                after |= request.MemberWindowByIndex[m].EndUT > wait.LeaveUT + 1.0;
            if (!after || !StandsOnTheGround(rows, wait.LeaveUT, request.Committed))
                return false;
            foreach (int m in rows)
                landing.AddStands(m);
            return true;
        }

        // The stage falls while the ship it left flies over the recorded ground again.
        private static bool ComesDownWithTheLanding(int index, LandingAfterLaps landing)
            => landing != null && landing.TryGetDropped(index, out DroppedStage stage) && !double.IsNaN(stage.ContactUT)
                && landing.TryFindStretch(stage.Parent, stage.ContactUT, out _);

        // On the ground between the low orbit and `untilUT`, from where on it flies over the recorded ground.
        private static bool ComesDownAfter(
            Recording rec, LowOrbitWait wait, IReadOnlyList<Recording> committed, double? untilUT = null)
        {
            var touched = new HashSet<string>(StringComparer.Ordinal);
            GhostPlaybackLogic.CollectSurfaceCoupledBodies(rec, touched, committed, wait.LeaveUT, untilUT ?? double.PositiveInfinity);
            return touched.Contains(wait.BodyName);
        }

        // The pieces of the station that the live one stands for.
        private static HashSet<int> HiddenAtTheStation(in LaunchPlanRequest request)
        {
            var hidden = new HashSet<int>();
            LoopStationApproachPlan approach = StationApproachPlanBuilder.Read(
                request.StationLock, request.Tree, request.MemberWindowByIndex, request.Committed, out _);
            if (approach != null)
                hidden.UnionWith(approach.HiddenAfterDockMembers);
            return hidden;
        }

        /// <summary>
        /// Times such a mission by <see cref="ReadMoonMeeting"/>, a loop from its own anchor and a route from its
        /// chain's base, one flight at a time. A refusal (one rate-limited line names why) leaves the mission its
        /// other methods.
        /// </summary>
        internal static string TimeByMoonMeeting(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (request.Settings.FollowsEarlierRules)
                return LaunchRefusals.TimedAsBefore;
            if (request.Trip?.StartFocus.IsSet == true)
                return LaunchRefusals.StartsAtStation;
            Mission mission = request.Mission;
            bool chainGoesOn = request.Settings.KeepsLaunchChain;
            if (chainGoesOn && mission.RouteLadderBaseDeferred)
                return LaunchRefusals.BaseDeferred;
            MoonMeeting meeting = ReadMoonMeeting(
                request, out MoonTrip trip, out PhaseConstraint station, out StationLockResult next, out string refusal,
                out string reason);
            // The schedule takes no docked time out: that would let the moon go on under what is flown
            // afterwards. Such time is played in full (ApplyStayCuts says so), and the launch stays timed.
            if (meeting != null)
            {
                double spacing = request.CadenceSeconds;
                IReadOnlyList<StationCommittedLaunch> pins = null;
                double nowUT = double.NaN;
                string chain = null;
                bool isLoop = !mission.IsRouteOwned;
                if (chainGoesOn)
                {
                    nowUT = mission.RouteLadderBuildUT;
                    pins = StationLaunchCommitment.For(mission.Id, spacing);
                    if (pins == null && mission.RouteLadderNextSet)
                        pins = new[] { mission.RouteLadderNext };
                }
                else if (isLoop && request.Bodies is ILaunchClock clock && !double.IsNaN(clock.NowUT))
                {
                    // The station's reading changes when it is pushed: a ship that has left flies on as it
                    // left, only the launches still to come are found again.
                    nowUT = clock.NowUT;
                    chain = StationLaunchCommitment.LoopChain(request.Extraction.UT0, request.ReferenceUT);
                    pins = StationLaunchCommitment.For(mission.Id, spacing, chain: chain);
                }
                if (StationLadder.TryBuildOverheadSchedule(
                        station, meeting, request.Extraction.UT0, request.ReferenceUT, out MissionRelaunchSchedule sched, spacing,
                        pins, chainGoesOn ? mission.RouteLadderBase : default, mission.Id,
                        nowUT, spanSeconds: request.Span, isLoop: isLoop,
                        meetsLaterToo: next.HaveCandidate))
                {
                    if (request.Settings.AnnouncesLaunches && !double.IsNaN(nowUT)
                        && (isLoop || double.IsNaN(mission.LoopTrueWindowsFromUT)))
                        StationLaunchCommitment.Publish(mission.Id, spacing, sched.ResolvedStationLaunches, chain: chain);
                    launch.LaterDockLock = next;
                    launch.PhaseLocked = true;
                    launch.RelaunchSchedule = sched;
                    launch.PhaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
                    launch.CadenceSeconds = launch.OverlapCadenceSeconds = Math.Max(
                        request.Span, double.IsNaN(sched.MinIntervalSeconds) ? spacing : sched.MinIntervalSeconds);
                    if (!SuppressLogging)
                    {
                        var ic = CultureInfo.InvariantCulture;
                        ParsekLog.InfoRateLimited("Mission", "moon-meeting-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} meets its station round {string.Join(" and ", trip.Moons ?? new[] { trip.MoonName })}: " +
                            $"[{meeting}] firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                            $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s cadence={launch.CadenceSeconds.ToString("F2", ic)}s", 60.0);
                    }
                    return null;
                }
                refusal = LaunchRefusals.NoSchedule;
                reason = "the schedule did not build";
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "moon-meeting-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} is not timed to a station round a moon: {reason}", 10.0);
            return refusal;
        }
    }
}
