using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A loop from one orbiting station to another round the same body, timed so that each path is turned with the
    // station the ship leaves (TurnedStationsLaunch; docs/dev/route-and-loop-rules.md, sections 3 and 4).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// Times such a loop, whose stations and docks <see cref="TimeLoopByBothStations"/> read:
        /// <paramref name="destination"/> is the first one it docks with. False, with the reason on one rate-limited
        /// line, for a flight that no turn fits: one that also comes down or stops on the ground, orbits so tilted or
        /// stretched that the turned path fits them more rarely than the recorded one, a station that cannot be read, a ship
        /// beside it that has to be somewhere while this one waits docked. It then waits for its stations to be back at their
        /// recorded places.
        /// </summary>
        private static bool TimeByTurnedStations(
            in LaunchPlanRequest request, LaunchPlan launch, in PhaseConstraint destination)
        {
            TurnedStationsLaunch grid = ReadTurnedStations(
                request, destination, out List<StationLockResult> later, out string reason);
            if (grid != null && TimeByTurnedGrid(
                    request, launch, destination, grid, null, default, FurtherStations.None, " turned with the stations it leaves", true))
            {
                if (later.Count > 0)
                {
                    launch.LaterDockLock = later[0];
                    launch.FurtherDockLocks = later.GetRange(1, later.Count - 1);
                }
                return true;
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "turned-stations-skip|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' tree={request.Tree?.Id ?? "?"} waits for its stations at " +
                    $"their recorded places: {reason ?? "the schedule did not build"}", 10.0);
            return false;
        }

        /// <summary>Test-only: such a loop waits for its stations at their recorded places, as where no turn fits.</summary>
        internal static bool KeepsRecordedPlacesForTesting;

        private static TurnedStationsLaunch ReadTurnedStations(
            in LaunchPlanRequest request, in PhaseConstraint destination, out List<StationLockResult> later, out string reason)
        {
            later = new List<StationLockResult>();
            reason = "it finishes a run it began on its earlier launches";
            if (request.Settings.FollowsEarlierRules || KeepsRecordedPlacesForTesting)
                return null;
            var source = request.Bodies as IStationGeometrySource;
            StationLockResult start = request.OriginLock, met = request.StationLock;
            MissionTrip trip = request.Trip;
            reason = "its stations are not read round one body";
            if (source == null || !start.HaveMeeting || !met.HaveMeeting || start.Meeting.BodyName != met.Meeting.BodyName)
                return null;
            string body = met.Meeting.BodyName;
            TrajectoryMath.BoundaryFrame.BodyRotation? turning = source.BodyRotationOf(body);
            reason = "the body does not turn";
            if (!turning.HasValue || !turning.Value.Rotates || turning.Value.RotationPeriod == 0.0)
                return null;
            reason = "it flies elsewhere than round " + body;
            if (!StaysAt(body, request.Committed, request.MemberIndices))
                return null;
            if (!TryReadShipsAwayFromTheGround(request, body, out LowOrbitCompanions companions, out reason))
                return null;

            StationTurn from = StationTurn.TryBuild(
                source.ReadStationOrbit(start.Candidate.StationPid, start.Candidate.StationGuid), start.Match.BiasSeconds,
                start.Candidate.UT, out reason);
            if (from == null)
                return null;
            var legs = new List<TurnedStationsLaunch.Leg>();
            double startUT = request.Extraction.UT0;
            bool Add(StationTurn leaves, in StationLockResult to, in PhaseConstraint station, double lead, double waitUT, double mostCut, out string why)
            {
                StationOverhead passes = TurnedStationsLaunch.PassesFrom(
                    leaves, to.Meeting, source.ReadStationOrbit(to.Candidate.StationPid, to.Candidate.StationGuid), turning.Value,
                    to.Match.BiasSeconds, MissionPeriodicity.ToleranceSecondsFor(station, null), lead,
                    MissionPeriodicity.LateLimitSecondsFor(station), out why);
                if (passes != null)
                    legs.Add(new TurnedStationsLaunch.Leg
                    {
                        From = leaves, To = passes, WaitUT = waitUT, MostCutSeconds = mostCut, Station = station,
                        DockUT = startUT + station.PhaseOffsetSeconds,
                    });
                return passes != null;
            }
            if (!Add(from, met, destination, met.LeadSeconds, double.NaN, 0.0, out reason))
                return null;

            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed);
            List<StationUndock> undocks = ReadUndocks(request);
            for (int i = trip.DestinationIndex + 1; i < trip.Stops.Count; i++)
            {
                MissionTripStop left = trip.Stops[i - 1], stop = trip.Stops[i];
                reason = "it stops on the ground, or at a station the recording does not tell";
                StationLockFocus focus = stop.OnGround ? StationLockFocus.None : trip.FocusAt(stop.DockUT);
                if (!focus.IsSet)
                    return null;
                StationLockResult next = StationNextLock.Read(focus, request.Tree, windows, request.Committed, source);
                PhaseConstraint station = StationLadder.NextConstraint(next, startUT, focus, out bool read);
                if (!read || !next.HaveMeeting || next.Meeting.BodyName != body)
                    return null;
                int undock = undocks.FindIndex(u => u.DockUT == left.DockUT);
                reason = "it has no moment to wait at while docked before it flies on";
                if (undock < 0 || double.IsNaN(undocks[undock].WaitUT))
                    return null;
                from = StationTurn.TryBuild(
                    source.ReadStationOrbit(met.Candidate.StationPid, met.Candidate.StationGuid), met.Match.BiasSeconds, left.UndockUT, out reason);
                if (from == null || !Add(from, next, station, next.LeadSeconds, double.NaN, 0.0, out reason))
                    return null;
                TurnedStationsLaunch.Leg leg = legs[legs.Count - 1];
                if (!TryReadDockedTime(request, met, undocks[undock], leg.To.PeriodSeconds, companions, ref leg, out reason))
                    return null;
                legs[legs.Count - 1] = leg;
                later.Add(next);
                met = next;
            }
            MissionTripStop last = trip.Stops[trip.Stops.Count - 1];
            if (last.UndockUT < request.SpanEndUT)
            {
                // What it flies after the last station begins there too: a tilted or stretched one stands off a path turned with
                // the station before it.
                from = StationTurn.TryBuild(
                    source.ReadStationOrbit(met.Candidate.StationPid, met.Candidate.StationGuid), met.Match.BiasSeconds, last.UndockUT, out reason);
                if (from == null)
                    return null;
                int undock = undocks.FindIndex(u => u.DockUT == last.DockUT);
                var leg = new TurnedStationsLaunch.Leg { From = from, WaitUT = double.NaN };
                if (undock >= 0 && !double.IsNaN(undocks[undock].WaitUT))
                    TryReadDockedTime(request, met, undocks[undock], from.PeriodSeconds, companions, ref leg, out _);
                legs.Add(leg);
            }
            // Rarer than the two are back at their recorded places, or than any loop may stand still: not turned.
            double spacing = Math.Max(request.CadenceSeconds, request.Span);
            double unturned = Math.Min(StationLadder.LoopLongestWaitSeconds, TurnedStationsLaunch.UnturnedMeanGapSeconds(
                legs[0].From.PeriodSeconds, destination.PeriodSeconds,
                MissionPeriodicity.ToleranceSecondsFor(destination, null) + MissionPeriodicity.LateLimitSecondsFor(destination),
                spacing));
            TurnedStationsLaunch grid = TurnedStationsLaunch.TryBuild(
                legs.ToArray(), turning.Value.RotationPeriod, spacing, unturned, companions, out reason,
                request.Span, request.Mission.LoopShorterStaysFromUT - startUT,
                !(request.Mission.LoopShorterStaysFromUT > request.Mission.LoopAnchorUT), RequestedCadence(request.Mission, 0.0));
            // The turned path goes with this station, so the ship is drawn beside it as it stands: it is named, with no phase
            // to look it up at in the recording.
            if (grid != null)
                grid.StartStation = new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital, BodyName = body, AnchorVesselPid = start.Candidate.StationPid,
                    PeriodSeconds = double.NaN, LivePhaseBiasSeconds = double.NaN,
                };
            return grid;
        }

        // Where the ship waits while docked before `leg`, and how much of that stay a launch may leave out: all but a lap
        // of the station, inside the longest part in which no other ship does anything. What stays is split before and after
        // the cut. False for a ship beside it that has to be somewhere even so.
        private static bool TryReadDockedTime(
            in LaunchPlanRequest request, in StationLockResult at, in StationUndock stay, double longestWait,
            LowOrbitCompanions companions, ref TurnedStationsLaunch.Leg leg, out string reason)
        {
            double cut = Math.Max(0.0, Math.Min(stay.MostCutSeconds, stay.UndockUT - stay.DockUT - leg.From.PeriodSeconds));
            double waitUT = stay.WaitUT - 0.5 * cut;
            bool alone = TryReadShipsBesideTheDock(request, at, waitUT, Math.Max(longestWait, cut), companions, out reason);
            if (!alone && cut > 0.0)
            {
                if (!SuppressLogging)
                    ParsekLog.VerboseRateLimited("Mission", "docked-time-kept|" + request.Mission.Id,
                        $"MissionLoopUnit: mission='{request.Mission.Name}' leaves out none of its docked time from " +
                        $"{stay.DockUT.ToString("F2", CultureInfo.InvariantCulture)}: {reason}", 60.0);
                cut = 0.0;
                waitUT = stay.WaitUT;
                alone = TryReadShipsBesideTheDock(request, at, waitUT, longestWait, companions, out reason);
            }
            if (!alone)
                return false;
            leg.WaitUT = waitUT;
            leg.MostCutSeconds = cut;
            return true;
        }

        // The ground does not turn with a path that turns with a station: a dropped stage that comes down is left out.
        // False for a ship of the flight that is on the ground, or in the air low over it.
        private static bool TryReadShipsAwayFromTheGround(
            in LaunchPlanRequest request, string body, out LowOrbitCompanions companions, out string reason)
        {
            companions = new LowOrbitCompanions();
            reason = null;
            IReadOnlyList<Recording> committed = request.Committed;
            bool Meets(Recording rec) => MeetsGround(rec, body, double.NegativeInfinity, double.PositiveInfinity, committed);
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (!committed[m].IsDebris && Meets(committed[m]))
                {
                    reason = $"'{committed[m].VesselName}' is on the ground of {body} or in its air";
                    return false;
                }
            var stages = new HashSet<Recording>(CollectLoopRiders(committed, request.MemberIndices, request.Tree));
            foreach (int m in request.MemberIndices)
                stages.Add(committed[m]);
            for (int i = 0; i < committed.Count; i++)
                if (stages.Contains(committed[i]) && Meets(committed[i]))
                    companions.AddComesDown(i);
            return true;
        }

        // What else is up while the ship waits docked at the station `at` read, at the recorded instant `waitUT`: a ship
        // or station on an orbit of its own goes on round it with the turn it had. False for one that does more.
        private static bool TryReadShipsBesideTheDock(
            in LaunchPlanRequest request, in StationLockResult at, double waitUT, double longestWait, LowOrbitCompanions companions, out string reason)
        {
            reason = null;
            IReadOnlyList<Recording> committed = request.Committed;
            string docked = null;
            if (at.HaveDock && at.Dock.DockedStack != null)
                docked = MissionStayCuts.KeyOf(at.Dock.DockedStack);
            var others = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (docked == null || MissionStayCuts.KeyOf(committed[m]) != docked)
                    AddRow(others, committed[m], m);
            double maxGap = LandingWait.MaxGapShare * request.Bodies.Radius(at.Meeting.BodyName);
            var goOn = new List<int>();
            foreach (List<int> rows in others.Values)
            {
                if (!IsUpAcross(rows, waitUT, request) || rows.Exists(m => companions.GoesOn(m, out _)))
                    continue;
                if (!GoesOnAlone(rows, waitUT, Math.Max(LongestBesideSeconds, longestWait), maxGap, request.Tree, committed, request.Bodies))
                {
                    reason = $"'{committed[rows[0]].VesselName}' flies on beside the ship at " + waitUT.ToString("F2", CultureInfo.InvariantCulture);
                    return false;
                }
                goOn.AddRange(rows);
            }
            foreach (int m in goOn)
                companions.AddGoesOn(m, committed[m].RecordingId, new LowOrbitCompanions.Left { FromUT = waitUT, TurnsAtUT = waitUT });
            return true;
        }
    }
}
