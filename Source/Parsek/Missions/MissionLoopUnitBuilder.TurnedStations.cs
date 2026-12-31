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
        /// line, for a flight that no turn fits: one that stops on the ground, or comes down there with no wait
        /// (<paramref name="landing"/>) to bring its place back, orbits so tilted or stretched that the turned path fits them more rarely than the recorded one, a station that cannot be read, a ship
        /// beside it that has to be somewhere while this one waits docked. It then waits for its stations to be back at their
        /// recorded places.
        /// </summary>
        private static bool TimeByTurnedStations(
            in LaunchPlanRequest request, LaunchPlan launch, in PhaseConstraint destination, LandingAfterLaps landing)
        {
            TurnedStationsLaunch grid = ReadTurnedStations(
                request, destination, landing, out List<StationLockResult> later, out string reason);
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
            in LaunchPlanRequest request, in PhaseConstraint destination, LandingAfterLaps landing,
            out List<StationLockResult> later, out string reason)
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
            var round = new StationsRoundOneBody { Source = source, Body = met.Meeting.BodyName };
            if (!TryReadTheirBody(request, ref round, out LowOrbitCompanions companions, out reason, landing))
                return null;

            StationTurn from = StationTurn.TryBuild(
                source.ReadStationOrbit(start.Candidate.StationPid, start.Candidate.StationGuid), start.Meeting, start.Match.BiasSeconds,
                start.Candidate.UT, out reason);
            if (from == null)
                return null;
            var legs = new List<TurnedStationsLaunch.Leg>();
            if (!TryAddLeg(request, round, from, met, destination, legs, out reason)
                || !TryReadLegsOn(request, round, met, companions, legs, later, out reason, landing))
                return null;
            reason = "a ship of the flight flies on beside the docked one and beside its last orbit too";
            if (landing != null && GoesOnTwice(request, companions, landing))
                return null;
            // Rarer than the two are back at their recorded places, or than any loop may stand still: not turned.
            double spacing = Math.Max(request.CadenceSeconds, request.Span);
            double unturned = Math.Min(StationLadder.LoopLongestWaitSeconds, TurnedStationsLaunch.UnturnedMeanGapSeconds(
                legs[0].From.PeriodSeconds, destination.PeriodSeconds,
                MissionPeriodicity.ToleranceSecondsFor(destination, null) + MissionPeriodicity.LateLimitSecondsFor(destination),
                spacing));
            TurnedStationsLaunch grid = TurnedStationsLaunch.TryBuild(
                legs.ToArray(), round.Turning.RotationPeriod, spacing, unturned, companions, out reason,
                request.Span, RequestedCadence(request.Mission, 0.0), landing, fartherOff: landing != null);
            // The turned path goes with this station, so the ship is drawn beside it as it stands: it is named, with no phase
            // to look it up at in the recording.
            if (grid != null)
                grid.StartStation = StartStationOf(start, round.Body);
            return grid;
        }

        private static PhaseConstraint StartStationOf(in StationLockResult start, string body)
            => new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = body, AnchorVesselPid = start.Candidate.StationPid,
                PeriodSeconds = double.NaN, LivePhaseBiasSeconds = double.NaN,
            };

        /// <summary>The ways on from the first station a supply route of <paramref name="laterDocks"/> later docks comes to, each turned
        /// with the station it leaves (<see cref="TurnedAfterDock"/>). Null, with <paramref name="reason"/>, for a route no turn fits: it
        /// waits for its next station in whole laps then, or circles.</summary>
        private static TurnedAfterDock ReadTurnedAfterDock(in LaunchPlanRequest request, int laterDocks, out string reason)
        {
            reason = "it is told to keep the recorded places";
            if (request.Settings.FollowsEarlierRules || KeepsRecordedPlacesForTesting)
                return null;
            reason = "its stations are not read round one body";
            StationLockResult met = request.StationLock;
            if (!(request.Bodies is IStationGeometrySource source) || request.Trip == null || !met.HaveMeeting)
                return null;
            var round = new StationsRoundOneBody { Source = source, Body = met.Meeting.BodyName };
            if (!TryReadTheirBody(request, ref round, out LowOrbitCompanions companions, out reason))
                return null;
            var legs = new List<TurnedStationsLaunch.Leg>();
            var later = new List<StationLockResult>();
            if (!TryReadLegsOn(request, round, met, companions, legs, later, out reason))
                return null;
            // What goes on beside a docked ship does so on every launch of a schedule, and here some launches are not turned.
            reason = "another ship of the flight flies on beside the docked one";
            if (companions.AnyGoesOn)
                return null;
            reason = "it times " + laterDocks.ToString(CultureInfo.InvariantCulture) + " later docks and flies to " +
                later.Count.ToString(CultureInfo.InvariantCulture);
            return later.Count != laterDocks || laterDocks == 0 ? null
                : new TurnedAfterDock(legs.ToArray(), round.Body, round.Turning.RotationPeriod, companions);
        }

        // The one body that every station of the flight goes round, and what reads their orbits.
        private struct StationsRoundOneBody
        {
            public IStationGeometrySource Source;
            public string Body;
            public TrajectoryMath.BoundaryFrame.BodyRotation Turning;
        }

        // False for a flight whose path cannot turn with its stations: round a body that does not turn, one that flies
        // elsewhere too, or one with a ship on the ground.
        private static bool TryReadTheirBody(
            in LaunchPlanRequest request, ref StationsRoundOneBody round, out LowOrbitCompanions companions, out string reason,
            LandingAfterLaps landing = null)
        {
            companions = null;
            TrajectoryMath.BoundaryFrame.BodyRotation? turning = round.Source.BodyRotationOf(round.Body);
            reason = "the body does not turn";
            if (!turning.HasValue || !turning.Value.Rotates || turning.Value.RotationPeriod == 0.0)
                return false;
            round.Turning = turning.Value;
            reason = "it flies elsewhere than round " + round.Body;
            return StaysAt(round.Body, request.Committed, request.MemberIndices)
                && TryReadShipsAwayFromTheGround(request, round.Body, landing, out companions, out reason);
        }

        // What waits at a station for the ship to go on has no second turn for the wait before the landing.
        private static bool GoesOnTwice(in LaunchPlanRequest request, LowOrbitCompanions companions, LandingAfterLaps landing)
        {
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (companions.GoesOn(m, out _) && landing.PlaysOn(request.Committed[m].RecordingId))
                    return true;
            return false;
        }

        // The way from the station `leaves` is of to the one `to` read. False when the turned path does not meet it.
        private static bool TryAddLeg(
            in LaunchPlanRequest request, in StationsRoundOneBody round, StationTurn leaves, in StationLockResult to, in PhaseConstraint station,
            List<TurnedStationsLaunch.Leg> legs, out string reason)
        {
            StationOverhead passes = TurnedStationsLaunch.PassesFrom(
                leaves, to.Meeting, round.Source.ReadStationOrbit(to.Candidate.StationPid, to.Candidate.StationGuid), round.Turning,
                to.Match.BiasSeconds, MissionPeriodicity.ToleranceSecondsFor(station, null), to.LeadSeconds,
                MissionPeriodicity.LateLimitSecondsFor(station), out reason);
            if (passes != null)
                legs.Add(new TurnedStationsLaunch.Leg
                {
                    From = leaves, To = passes, WaitUT = double.NaN, Station = station,
                    DockUT = request.Extraction.UT0 + station.PhaseOffsetSeconds,
                });
            return passes != null;
        }

        // The ways on from the station of the flight's destination, `met`, one for each stop after it, and what it flies after the
        // last one. A stop on the ground after `landing` is over its own ground again. False for a stop that no turn fits.
        private static bool TryReadLegsOn(
            in LaunchPlanRequest request, in StationsRoundOneBody round, StationLockResult met, LowOrbitCompanions companions,
            List<TurnedStationsLaunch.Leg> legs, List<StationLockResult> later, out string reason, LandingAfterLaps landing = null)
        {
            MissionTrip trip = request.Trip;
            IStationGeometrySource source = round.Source;
            reason = null;
            StationTurn from;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed);
            List<StationUndock> undocks = ReadUndocks(request, ofRoutesToo: true, landingWaits: landing != null);
            MissionTripStop last = trip.Stops[trip.DestinationIndex];
            for (int i = trip.DestinationIndex + 1; i < trip.Stops.Count; i++)
            {
                MissionTripStop left = trip.Stops[i - 1], stop = trip.Stops[i];
                if (stop.OnGround && stop.DockUT > landing?.Wait.HoldUT)
                    break;
                reason = "it stops on the ground, or at a station the recording does not tell";
                StationLockFocus focus = stop.OnGround ? StationLockFocus.None : trip.FocusAt(stop.DockUT);
                if (!focus.IsSet)
                    return false;
                StationLockResult next = StationNextLock.Read(focus, request.Tree, windows, request.Committed, source);
                PhaseConstraint station = StationLadder.NextConstraint(next, request.Extraction.UT0, focus, out bool read);
                if (!read || !next.HaveMeeting || next.Meeting.BodyName != round.Body)
                    return false;
                int undock = undocks.FindIndex(u => u.DockUT == left.DockUT);
                reason = "it has no moment to wait at while docked before it flies on";
                if (undock < 0 || double.IsNaN(undocks[undock].WaitUT))
                    return false;
                from = StationTurn.TryBuild(
                    source.ReadStationOrbit(met.Candidate.StationPid, met.Candidate.StationGuid), met.Meeting,
                    StationOriginLock.BiasWhenLeft(met, left.UndockUT, request.Tree, windows, source), left.UndockUT, out reason);
                if (from == null || !TryAddLeg(request, round, from, next, station, legs, out reason))
                    return false;
                TurnedStationsLaunch.Leg leg = legs[legs.Count - 1];
                if (!TryReadDockedTime(request, met, undocks[undock], leg.To.PeriodSeconds, companions, ref leg, out reason))
                    return false;
                legs[legs.Count - 1] = leg;
                later.Add(next);
                met = next;
                last = stop;
            }
            if (last.UndockUT < request.SpanEndUT)
            {
                // What it flies after the last station begins there too: a tilted or stretched one stands off a path turned with
                // the station before it.
                from = StationTurn.TryBuild(
                    source.ReadStationOrbit(met.Candidate.StationPid, met.Candidate.StationGuid), met.Meeting,
                    StationOriginLock.BiasWhenLeft(met, last.UndockUT, request.Tree, windows, source), last.UndockUT, out reason);
                if (from == null)
                    return false;
                int undock = undocks.FindIndex(u => u.DockUT == last.DockUT);
                var leg = new TurnedStationsLaunch.Leg { From = from, WaitUT = double.NaN };
                if (undock >= 0 && !double.IsNaN(undocks[undock].WaitUT))
                    TryReadDockedTime(request, met, undocks[undock], from.PeriodSeconds, companions, ref leg, out _);
                legs.Add(leg);
            }
            return true;
        }

        // What any docked stay before a way to a station may be shorter by. On the way back to a station the ship was at, the next pass comes as long after the
        // dock as it did in the flight, but for the moments a slight tilt shifts it by: without this every second launch would stay
        // docked until the pass after that one, hours later.
        private const double TrimmedShareOfAStay = 0.01;
        private const double MostTrimmedSeconds = 10.0;

        // Where the ship waits while docked before `leg`, and how much of that stay a launch may leave out: all but a lap
        // of the station (a route: all but its stop), and a moment of any, inside the longest part in which no other ship does anything. What stays is split before and after
        // the cut. False for a ship beside it that has to be somewhere even so.
        private static bool TryReadDockedTime(
            in LaunchPlanRequest request, in StationLockResult at, in StationUndock stay, double longestWait,
            LowOrbitCompanions companions, ref TurnedStationsLaunch.Leg leg, out string reason)
        {
            // A looped mission stays for a lap, a supply route for its short stop.
            double keeps = request.Settings.CountsFromItsAnchor ? leg.From.PeriodSeconds : GroundDockPause.SecondsPerStop;
            double seconds = stay.UndockUT - stay.DockUT, least = leg.To == null ? 0.0 : Math.Min(TrimmedShareOfAStay * seconds, MostTrimmedSeconds);
            double cut = request.Settings.FollowsTimingOf106 ? 0.0 : Math.Max(0.0, Math.Min(stay.MostCutSeconds, Math.Max(least, seconds - keeps)));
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
            leg.StayFromUT = stay.DockUT;
            leg.StayUntilUT = stay.UndockUT;
            leg.MostCutSeconds = cut;
            return true;
        }

        // The ground does not turn with a path that turns with a station: a dropped stage that comes down is left out.
        // False for a ship of the flight that is on the ground, or in the air low over it, but for the way down `landing` waits for.
        private static bool TryReadShipsAwayFromTheGround(
            in LaunchPlanRequest request, string body, LandingAfterLaps landing, out LowOrbitCompanions companions, out string reason)
        {
            companions = new LowOrbitCompanions();
            reason = null;
            IReadOnlyList<Recording> committed = request.Committed;
            bool Meets(Recording rec, double untilUT = double.PositiveInfinity) => MeetsGround(rec, body, double.NegativeInfinity, untilUT, committed);
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (!committed[m].IsDebris && Meets(committed[m], landing?.ConicsTurnFromUT(m) ?? double.PositiveInfinity))
                {
                    reason = $"'{committed[m].VesselName}' is on the ground of {body} or in its air";
                    return false;
                }
            var stages = new HashSet<Recording>(CollectLoopRiders(committed, request.MemberIndices, request.Tree));
            foreach (int m in request.MemberIndices)
                stages.Add(committed[m]);
            for (int i = 0; i < committed.Count; i++)
                if (stages.Contains(committed[i]) && Meets(committed[i]) && !ComesDownWithTheLanding(i, landing)
                    && landing?.ConicsTurnFromUT(i) == null)
                    companions.AddComesDown(i);
            return true;
        }

        // What else is up while the ship waits docked at the station `at` read, at the recorded instant `waitUT`: a ship
        // or station on an orbit of its own goes on round it with the turn it had. False for one that does more.
        private static bool TryReadShipsBesideTheDock(
            in LaunchPlanRequest request, in StationLockResult at, double waitUT, double longestWait, LowOrbitCompanions companions, out string reason)
        {
            string docked = at.HaveDock && at.Dock.DockedStack != null ? MissionStayCuts.KeyOf(at.Dock.DockedStack) : null;
            IReadOnlyList<Recording> committed = request.Committed;
            return TryReadShipsBeside(
                request, m => docked != null && MissionStayCuts.KeyOf(committed[m]) == docked,
                at.Meeting.BodyName, waitUT, longestWait, companions, out reason);
        }

        // The same beside the ship that `isOwn` tells the rows of, where it waits at `waitUT` round `body` or on its ground.
        private static bool TryReadShipsBeside(
            in LaunchPlanRequest request, Predicate<int> isOwn, string body, double waitUT, double longestWait, LowOrbitCompanions companions,
            out string reason)
        {
            reason = null;
            IReadOnlyList<Recording> committed = request.Committed;
            var others = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (!isOwn(m) && !companions.Stands(m, waitUT))
                    AddRow(others, committed[m], m);
            double maxGap = LandingWait.MaxGapShare * request.Bodies.Radius(body);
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
