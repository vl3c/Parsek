using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    // The stops of a run after the first one its ship flies on to from its destination: a fourth station and
    // later ones, or a station the run was at already. Each is a leg of its own (StationLegOn), with the
    // places its ship can wait at between the dock before and the leg's own.
    internal static partial class MissionLoopUnitBuilder
    {
        // Every leg after the first later one, and the reading its approach is drawn by.
        private sealed class FurtherStations
        {
            internal static readonly FurtherStations None = new FurtherStations();

            public readonly List<StationLegOn> Legs = new List<StationLegOn>();
            /// <summary>In step with <see cref="Legs"/>.</summary>
            public readonly List<StationLockResult> Readings = new List<StationLockResult>();
            /// <summary>False when a wait on the way would take a station the run comes back to off its
            /// recorded place, with nothing before that dock to make up for it.</summary>
            public bool MayWait = true;
            public string Words = "";
        }

        /// <summary>
        /// The legs of a run after the first later dock, <paramref name="nextLock"/>: one per station stop in
        /// orbit, up to the first one that is none (a stop on the ground, a dock the recording does not tell).
        /// What comes after that is flown as recorded. The first leg's own way to its station is
        /// <paramref name="firstLegWaits"/>: false when it has no place to wait. Reading a station changes no
        /// timing by itself; every station read holds a supply route like the ones before it.
        /// </summary>
        private static FurtherStations ReadFurtherLegs(
            in LaunchPlanRequest request, in StationLockFocus next, in StationLockResult nextLock, bool fromGround, bool firstLegWaits)
        {
            MissionTrip trip = request.Trip;
            int first = trip.Stops.IndexOf(trip.StopAt(next.DockUT));
            var ic = CultureInfo.InvariantCulture;
            var source = request.Bodies as IStationGeometrySource;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed);
            var further = new FurtherStations();
            var words = new StringBuilder();
            StationLockResult from = nextLock;
            // Whether every leg so far has a place to wait at.
            bool allWait = firstLegWaits;
            int read = 0;
            string stopped = first < 0 ? "its stop is not in the trip" : null;
            if (first >= 0 && IsBackAt(trip, first))
                further.MayWait = allWait;
            for (int i = first + 1; first >= 0 && i < trip.Stops.Count; i++)
            {
                MissionTripStop stop = trip.Stops[i];
                StationLockFocus focus = trip.FocusAt(stop.DockUT);
                StationLockResult reading = default;
                if (stopped == null && (stop.OnGround || !focus.IsSet))
                    stopped = "a stop on the ground";
                if (!stop.OnGround && focus.IsSet)
                {
                    reading = StationNextLock.Read(focus, request.Tree, windows, request.Committed, source);
                    if (!request.Settings.ReadsStationsAsFlown && !request.OnlyCompares && reading.HaveCandidate)
                    {
                        read++;
                        StationLockMemo.Remember(StationNextLock.MemoKey(request.Mission.Id, read), reading);
                        StationLoopCancel.ObserveRouteBackingNext(request.Mission, reading, request.Committed, read);
                    }
                }
                if (stopped == null && (!reading.HaveCandidate || !reading.HaveMeeting || !from.HaveMeeting
                        || !string.Equals(reading.Meeting.BodyName, from.Meeting.BodyName, StringComparison.Ordinal)))
                    stopped = reading.HaveMeeting && from.HaveMeeting ? "round another body" : "dock not told from the recording";
                bool waits = false;
                if (stopped == null)
                {
                    StationLegOn leg = ReadFurtherLeg(request, trip.Stops[i - 1], from, focus, reading, fromGround, out string legWords);
                    waits = HasLaps(leg.Stay) || leg.Coast != null;
                    further.Legs.Add(leg);
                    further.Readings.Add(reading);
                    words.Append(" further=[").Append(focus.StationPid.ToString(ic)).Append(' ').Append(legWords).Append(']');
                    from = reading;
                }
                allWait &= waits;
                if (IsBackAt(trip, i))
                    further.MayWait &= allWait;
            }
            if (!request.OnlyCompares)
                StationNextLock.Forget(request.Mission, read + 1);
            if (stopped != null && first + 1 < trip.Stops.Count)
                words.Append(" then as recorded: ").Append(stopped);
            if (!further.MayWait)
                words.Append(" no waits: a station the run comes back to would be off its place");
            further.Words = words.ToString();
            return further;
        }

        // Laps docked, or a stretch the clock can stand still in while laps are added.
        private static bool HasLaps(in StationLadderStay stay) => stay.RecordedLaps > 0 || stay.HoldsClock;

        // The run was at the station of stop `index` before.
        private static bool IsBackAt(MissionTrip trip, int index)
        {
            MissionTripStation station = trip.Stops[index].Station;
            return ReferenceEquals(station, trip.StartStation)
                || trip.Stops.FindIndex(s => ReferenceEquals(s.Station, station)) < index;
        }

        // The leg from the dock `from` read to the one `reading` read: its station, met on the run's own
        // turned path when it left the ground, and where the ship can wait for it.
        private static StationLegOn ReadFurtherLeg(
            in LaunchPlanRequest request, MissionTripStop waitsAt, in StationLockResult from, in StationLockFocus focus,
            in StationLockResult reading, bool fromGround, out string words)
        {
            var leg = new StationLegOn
            {
                Station = StationLadder.NextConstraint(reading, request.Extraction.UT0, focus, out bool read),
            };
            string why = reading.State + " (" + reading.Reason + ")";
            if (read && fromGround)
                ReadPasses(request, focus, reading, leg, ref why);
            LapsBesideOtherShips beside = ShipsBeside(
                request, FindMemberIndex(request.Committed, request.MemberIndices, reading.Candidate.Carrier));
            string noStay = ReadWaitAt(request, waitsAt, from, beside, out leg.Stay);
            leg.Coast = ReadCoastBack(request.Committed, request.MemberIndices, request.Tree, reading, from.Meeting,
                request.SpanStartUT, request.SpanEndUT, request.Bodies, out string noCoast, beside);
            words = (!read || fromGround && leg.Passes == null ? "not met: " + why : leg.Passes?.ToString() ?? "in place") +
                $" stay=[{(noStay == null ? leg.Stay.ToString() : "none: " + noStay)}]" +
                $" coast=[{leg.Coast?.ToString() ?? "none: " + noCoast}]";
            return leg;
        }

        // The passes of the station a leg of a turned run ends at. Without any no launch meets it.
        private static void ReadPasses(
            in LaunchPlanRequest request, in StationLockFocus focus, in StationLockResult reading, StationLegOn leg, ref string why)
        {
            var source = (IStationGeometrySource)request.Bodies;
            TrajectoryMath.BoundaryFrame.BodyRotation? body = source.BodyRotationOf(request.Extraction.LaunchBodyName);
            leg.Passes = !body.HasValue || !reading.HaveMeeting ? null : StationOverhead.TryBuild(
                reading.Meeting, source.ReadStationOrbit(focus.StationPid, focus.StationGuid), body.Value,
                reading.Match.BiasSeconds, MissionPeriodicity.ToleranceSecondsFor(leg.Station, null), reading.LeadSeconds, out why);
            if (leg.Passes == null)
                leg.Station = StationLadder.NextConstraint(default, request.Extraction.UT0, focus, out _);
        }

        // Where the docked pair flew on rails between the ship's dock at `stop`, which `dockLock` read, and its
        // undock, as far as the ships `beside` it let the clock wait. A ship that undocked and docked there again
        // waited in two pieces: none is told.
        private static string ReadWaitAt(
            in LaunchPlanRequest request, MissionTripStop stop, in StationLockResult dockLock, LapsBesideOtherShips beside,
            out StationLadderStay stay)
        {
            stay = default;
            Recording docked = dockLock.HaveDock ? dockLock.Dock.DockedStack : null;
            if (docked == null || stop.Docks > 1)
                return docked == null ? "no docked recording" : "docked more than once";
            string reason = DockedOrbitReader.Read(
                DockedOrbitReader.PiecesOf(request.Tree.Recordings, docked), stop.DockUT, stop.UndockUT,
                dockLock.Meeting.BodyName, request.Bodies.GravParameter, out DockedOrbit orbit);
            if (reason != null || double.IsNaN(orbit.LapSeconds))
                return reason ?? DockedOrbitReader.NoOrbitData;
            stay = new StationLadderStay
            {
                StationPid = dockLock.Candidate.StationPid,
                StartUT = orbit.StartUT, EndUT = orbit.EndUT, LapSeconds = orbit.LapSeconds, SpanSeconds = request.Span,
            };
            if (stay.RecordedLaps == 0)
                stay.HoldUT = orbit.HoldUT;
            stay = StayBeside(stay.WithLapOf(dockLock), beside);
            return stay.IsSet ? null : "another ship moves meanwhile";
        }

        // The stations in orbit a loop's ship docks at once and leaves again, and how much each stay may change.
        // One the player moved or lost keeps these changes: no launch may change by such a move, and the station after it
        // is met with them counted. A supply route's stays change for a push alone (ofRoutesToo: as a loop's), and its last one
        // before a landing that waits. The ground turns on under a ship that leaves seconds later: with a descent after it, the
        // stay is as recorded, but where that waits for its place itself (`landingWaits`).
        private static List<StationUndock> ReadUndocks(in LaunchPlanRequest request, bool ofRoutesToo = false, bool landingWaits = false)
        {
            var undocks = new List<StationUndock>();
            if (request.Settings.FollowsEarlierRules || request.Trip == null)
                return undocks;
            var source = request.Bodies as IStationGeometrySource;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed);
            double flownAloftUT = landingWaits ? double.NegativeInfinity : LastNearTheGroundUT(request);
            foreach (MissionTripStop stop in request.Trip.Stops)
            {
                if (stop.OnGround || stop.Docks != 1 || !(stop.UndockUT < request.SpanEndUT))
                    continue;
                int ship = ShipLeaving(request, stop.UndockUT);
                StationUndock undock = StationUndock.Of(
                    stop.DockUT, stop.UndockUT, request.Span, ship >= 0 ? ShipsBeside(request, ship) : null);
                if (ship < 0 || stop.UndockUT < flownAloftUT)
                    undock.WaitUT = double.NaN;
                undock.ForAPushOnly = !request.Settings.CountsFromItsAnchor && !ofRoutesToo;
                if (source != null && stop.Station != null)
                    undock.BiasSeconds = StationOriginLock.BiasWhenLeft(
                        stop.Station.Pid, stop.Station.Guid, stop.UndockUT, request.Tree, windows, source);
                undocks.Add(undock);
            }
            // Only the landing follows a route's last station, and it waits for its place all the same.
            if (landingWaits && undocks.Count > 0)
            {
                StationUndock last = undocks[undocks.Count - 1];
                last.ForAPushOnly = false;
                undocks[undocks.Count - 1] = last;
            }
            return undocks;
        }

        // Any row of the undock's: the ship's or the station's, both its own to ShipsBeside.
        private static int ShipLeaving(in LaunchPlanRequest request, double undockUT)
        {
            foreach (BranchPoint bp in request.Tree?.BranchPoints ?? new List<BranchPoint>())
                if (bp != null && bp.Type == BranchPointType.Undock && Math.Abs(bp.UT - undockUT) <= 1.0)
                    for (int i = 0; i < (bp.ChildRecordingIds?.Count ?? 0); i++)
                    {
                        string id = bp.ChildRecordingIds[i];
                        foreach (int row in request.MemberIndices)
                            if (id != null && row >= 0 && row < request.Committed.Count && request.Committed[row]?.RecordingId == id)
                                return row;
                    }
            return -1;
        }

        // When a ship of the flight last flies in the air, or comes down on the ground.
        private static double LastNearTheGroundUT(in LaunchPlanRequest request)
        {
            double last = double.NegativeInfinity;
            var flew = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int pass = 0; pass < 2; pass++)
                foreach (int row in request.MemberIndices)
                {
                    Recording rec = row >= 0 && row < request.Committed.Count ? request.Committed[row] : null;
                    if (rec == null || rec.IsDebris || rec.TrackSections == null)
                        continue;
                    string ship = MissionStayCuts.KeyOf(rec) ?? "";
                    foreach (TrackSection section in rec.TrackSections)
                        if (section.environment == SegmentEnvironment.Atmospheric)
                            last = Math.Max(last, section.startUT);
                        else if (section.environment != SegmentEnvironment.SurfaceMobile && section.environment != SegmentEnvironment.SurfaceStationary)
                            flew[ship] = flew.TryGetValue(ship, out double before) ? Math.Min(before, section.startUT) : section.startUT;
                        else if (pass == 1 && flew.TryGetValue(ship, out double from) && section.startUT > from)
                            last = Math.Max(last, section.startUT);
                }
            return last;
        }
    }
}
