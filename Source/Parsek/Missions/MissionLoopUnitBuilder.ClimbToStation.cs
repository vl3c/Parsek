using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The builder half of a looped flight or a supply route that goes up from the ground to a real station and then on
    // to another planet (ClimbToStation, docs/dev/route-and-loop-rules.md section 9). The flight on from the station is
    // timed as one that starts there (MissionLoopUnitBuilder.StationLaunch.cs); this file reads the way up.
    internal static partial class MissionLoopUnitBuilder
    {
        internal const string ClimbDeclineStops = "it docks more than once before it leaves the planet";
        internal const string ClimbDeclinePasses = "the station does not pass over the launch site as recorded: ";
        internal const string ClimbDeclineComesBack = "a part comes down again after the undock: ";
        internal const string ClimbDeclineOneRecording = "the way up and the way on are one recording";
        internal const string ClimbDeclineTurn = "the flight on from the station cannot turn: ";

        /// <summary>Docked time drawn after the dock, and before the undock: a stop is 10 seconds and the wait.</summary>
        private const double StayDrawnSeconds = 5.0;

        /// <summary>The clock waits this long after the time left out of the stay.</summary>
        private const double StandSeconds = 0.5;

        // The first station of a flight that starts on the ground of the planet it leaves, read at the undock from it.
        private static bool TryReadStationAboveTheGround(
            in LaunchPlanRequest request, ref IStationGeometrySource geometry, in ReaimMissionPlan plan,
            out MissionTrip upFirst, out StationLockResult start)
        {
            start = default(StationLockResult);
            MissionTrip read = request.Trip ?? request.ReadTrip;
            upFirst = read?.FromFirstStationAboveTheGround();
            if (upFirst == null || ReferenceEquals(upFirst, read) || !(upFirst.StartUndockUT < plan.RecordedDepartureUT))
                return false;
            start = StationOriginLock.Read(upFirst, request.Tree, request.MemberWindowByIndex, geometry);
            if (!request.Settings.ReadsStationsAsFlown)
            {
                StationLockMemo.Remember(StationLockMemo.FirstKey(request.Mission.Id), start);
                StationLoopCancel.ObserveRouteBackingFirst(request.Mission, start, request.Committed);
                if (start.HaveMeeting && start.LiveRead && start.Match.Class != StationOrbitClass.Match)
                {
                    geometry = StationsAsFlown.InPlaceOf(
                        request.Mission, request.Tree, read, request.MemberWindowByIndex, request.Committed, request.Bodies);
                    start = StationOriginLock.Read(upFirst, request.Tree, request.MemberWindowByIndex, geometry);
                }
            }
            return start.HaveMeeting && start.LiveRead;
        }

        /// <summary>The trip a unit's start station is drawn by: the one that begins there, or, for a flight that goes up to
        /// it from the ground, the one that begins with its dock. Null when nothing was read. Pure.</summary>
        private static MissionTrip TripFromItsStation(in LaunchPlanRequest request, MoonLaunchTiming timing)
            => timing?.Station == null ? null
                : timing.Climb != null ? (request.Trip ?? request.ReadTrip)?.FromFirstStationAboveTheGround()
                : request.Trip ?? request.ReadTrip?.FromFirstStation();

        /// <summary>The way up to <paramref name="station"/>, or null with <paramref name="decline"/>: a second station
        /// before the flight leaves, a station whose orbit tilts (the ground turns about the pole alone), one that does not
        /// come over the launch site, or anything that meets the ground or the air of the planet after the undock.</summary>
        private static ClimbToStation ReadClimb(
            in LaunchPlanRequest request, IStationGeometrySource geometry, in ReaimMissionPlan plan, LaunchStation station,
            MissionTrip trip, int transferMemberIndex, out string decline)
        {
            decline = null;
            double exitUT = plan.RecordedSoiExitUT;
            if (trip.StartDocks > 1 || trip.Stops.Exists(s => s.DockUT < exitUT))
                decline = ClimbDeclineStops;
            StationLockResult dock = decline != null ? default(StationLockResult) : StationOriginLock.ReadDock(
                trip.StartDockFocus, "the dock on the way up did not resolve", request.Tree, request.MemberWindowByIndex,
                request.Committed, geometry);
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(plan.LaunchBody);
            StationOverhead passes = null;
            if (decline == null)
            {
                string why = dock.Reason;
                if (dock.HaveMeeting && dock.Match.Class == StationOrbitClass.Match && planet.HasValue)
                    passes = StationOverhead.TryBuild(
                        dock.Meeting, geometry.ReadStationOrbit(dock.Candidate.StationPid, dock.Candidate.StationGuid), planet.Value,
                        dock.Match.BiasSeconds,
                        MissionPeriodicity.ComputeStationToleranceSeconds(dock.Match.PeriodSeconds, dock.LeadSeconds),
                        dock.LeadSeconds, out why);
                if (passes == null)
                    decline = ClimbDeclinePasses + why;
            }
            double gap = passes?.LongestGapSeconds() ?? double.NaN;
            if (decline == null && double.IsInfinity(gap))
                decline = ClimbDeclinePasses + "[" + passes + "]";
            if (decline != null)
                return null;

            // The two meet where the station's space begins and dock later: the stay is the docked time alone.
            double holdUT = HoldInTheStay(request, plan.LaunchBody, trip.StartDockUT, station.UndockUT);
            OrbitSegment? stayOrbit = null;
            if (double.IsNaN(holdUT))
            {
                holdUT = Math.Max(station.UndockUT - StayDrawnSeconds, (trip.StartDockUT + station.UndockUT) / 2.0);
                stayOrbit = ClimbStayOrbit.Of(
                    geometry.ReadStationOrbit(station.Pid, station.Guid).Elements, station.LateSeconds,
                    Math.Min(trip.StartDockUT + StayDrawnSeconds, (trip.StartDockUT + holdUT) / 2.0), station.UndockUT);
            }
            var climb = new ClimbToStation(
                plan.LaunchBody, planet.Value, trip.StartDockUT, holdUT, station.UndockUT,
                Math.Max(0.0, holdUT - StandSeconds - StayDrawnSeconds - trip.StartDockUT), gap, passes.PeriodSeconds,
                passes.BiasSeconds, shift => passes.LastPassBefore(shift), stayOrbit,
                stayOrbit is OrbitSegment stay ? ClimbStayOrbit.RecordingsOf(request.Committed, request.MemberIndices, trip.StartDockUT, stay) : null);
            Recording transfer = transferMemberIndex >= 0 && transferMemberIndex < request.Committed.Count
                ? request.Committed[transferMemberIndex] : null;
            if (transfer == null || climb.IsFlownBefore(transfer.StartUT))
                decline = ClimbDeclineOneRecording;
            else
            {
                string down = ComesDownAfter(request, plan.LaunchBody, climb.HoldUT, exitUT);
                if (down != null)
                    decline = ClimbDeclineComesBack + down;
            }
            return decline == null ? climb : null;
        }

        // The last instant of the stay the docked ship is on a recorded orbit at; NaN for a stay flown in samples all
        // through.
        private static double HoldInTheStay(in LaunchPlanRequest request, string planet, double dockUT, double undockUT)
        {
            double last = undockUT - StayDrawnSeconds, first = dockUT + StayDrawnSeconds + StandSeconds, hold = double.NaN;
            foreach (int m in request.MemberIndices)
                if (m >= 0 && m < request.Committed.Count && request.Committed[m] is Recording rec && rec.StartUT >= dockUT - StandSeconds)
                    foreach (OrbitSegment o in rec.OrbitSegments ?? new List<OrbitSegment>())
                    {
                        double at = Math.Min(last, o.endUT - StandSeconds);
                        if (at >= Math.Max(first, o.startUT) && !(at <= hold) && string.Equals(o.bodyName, planet, StringComparison.Ordinal))
                            hold = at;
                    }
            return hold;
        }

        // The first recording of the unit, or of what rides its clock, that is on the ground or in the air of the planet
        // between the two instants: from the undock on the flight no longer turns with the ground.
        private static string ComesDownAfter(in LaunchPlanRequest request, string planet, double fromUT, double untilUT)
        {
            var all = new List<Recording>(CollectLoopRiders(request.Committed, request.MemberIndices, request.Tree));
            foreach (int m in request.MemberIndices)
                if (m >= 0 && m < request.Committed.Count && request.Committed[m] != null)
                    all.Add(request.Committed[m]);
            foreach (Recording rec in all)
                foreach (TrackSection section in rec.TrackSections ?? new List<TrackSection>())
                    if (section.endUT > fromUT && section.startUT < untilUT
                        && GhostPlaybackLogic.IsSurfaceCoupledEnvironment(section.environment)
                        && string.Equals(GhostPlaybackLogic.SectionBody(section), planet, StringComparison.Ordinal))
                        return rec.RecordingId;
            return null;
        }

        // The cuts of the flight on from the station, and the part of the stay the launch leaves out.
        private static void LeaveOutTheStay(List<GhostPlaybackLogic.LoopCut> cuts, ClimbToStation climb)
        {
            cuts.RemoveAll(c => c.StartUT < climb.UndockUT);
            if (climb.StayCutSeconds > 0.0)
                cuts.Insert(0, new GhostPlaybackLogic.LoopCut
                {
                    StartUT = climb.DockUT + StayDrawnSeconds,
                    LengthSeconds = climb.StayCutSeconds,
                });
        }
    }
}
