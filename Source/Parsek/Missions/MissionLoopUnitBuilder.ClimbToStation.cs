using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    // The builder half of a looped flight or a supply route that has two places near home before it goes on to another
    // planet: from the ground up to a real station (ClimbToStation, docs/dev/route-and-loop-rules.md section 9). The flight
    // on from the second is timed as one that starts there (MissionLoopUnitBuilder.StationLaunch.cs, .MoonLaunch.cs); this
    // file reads the way there.
    internal static partial class MissionLoopUnitBuilder
    {
        internal const string ClimbDeclineStops = "it docks more than once before it leaves the planet";
        internal const string ClimbDeclinePasses = "the station does not pass over the launch site as recorded: ";
        internal const string ClimbDeclineComesBack = "a part comes down again after the undock: ";
        internal const string ClimbDeclineOneRecording = "the way up and the way on are one recording";
        internal const string ClimbDeclineTurn = "the flight on from the station cannot turn: ";

        internal const string LegDeclineNoTurn = "nothing says how the way turns with ";
        internal const string WayDownDeclineNoStay = "no stay on the ground to wait in was recorded";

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
            return upFirst != null && !ReferenceEquals(upFirst, read) && TryReadStationItWaitsAt(request, ref geometry, plan, upFirst, out start);
        }

        // The station a flight waits at for its window, read at the undock from it: `on` begins there. A supply route keeps
        // the reading, and holds while the station is not there.
        private static bool TryReadStationItWaitsAt(
            in LaunchPlanRequest request, ref IStationGeometrySource geometry, in ReaimMissionPlan plan, MissionTrip on, out StationLockResult start)
        {
            start = default(StationLockResult);
            if (!(on.StartUndockUT < plan.RecordedDepartureUT))
                return false;
            start = StationOriginLock.Read(on, request.Tree, request.MemberWindowByIndex, geometry);
            if (!request.Settings.ReadsStationsAsFlown)
            {
                StationLockMemo.Remember(StationLockMemo.FirstKey(request.Mission.Id), start);
                StationLoopCancel.ObserveRouteBackingFirst(request.Mission, start, request.Committed);
                GoOnByTheRecordedOne(request, ref geometry, on, ref start);
            }
            return start.HaveMeeting && start.LiveRead;
        }

        // A supply route whose station was moved or lost waits, and goes on by the recorded one, so its launches stay where
        // they are. A loop reads its stations so from the start.
        private static void GoOnByTheRecordedOne(
            in LaunchPlanRequest request, ref IStationGeometrySource geometry, MissionTrip on, ref StationLockResult start)
        {
            if (request.Settings.ReadsStationsAsFlown || !start.HaveMeeting || !start.LiveRead || start.Match.Class == StationOrbitClass.Match)
                return;
            geometry = StationsAsFlown.InPlaceOf(
                request.Mission, request.Tree, request.Trip ?? request.ReadTrip, request.MemberWindowByIndex, request.Committed, request.Bodies);
            start = StationOriginLock.Read(on, request.Tree, request.MemberWindowByIndex, geometry);
        }

        /// <summary>The trip the station a unit's flight waits at, or starts from, is drawn by: the one that begins there, or, for
        /// a flight that comes to it first, the one that begins with its dock. Pure.</summary>
        private static MissionTrip TripFromItsStation(in LaunchPlanRequest request, MoonLaunchTiming timing)
            => timing.Climb?.First != null ? (request.Trip ?? request.ReadTrip)?.FromSecondStation()
                : timing.Climb != null ? (request.Trip ?? request.ReadTrip)?.FromFirstStationAboveTheGround()
                : request.Trip ?? request.ReadTrip?.FromFirstStation();

        // When a first leg can be flown, and how: with the ground or a moon as a whole, or aimed on the way.
        private readonly struct FirstLegLaunches
        {
            internal readonly double LongestGapSeconds, EverySeconds;
            internal readonly Func<double, double> LastBefore;
            internal readonly Func<double, string> LineUp;
            internal readonly Func<double, AimedMoonExit> WayOf;
            internal readonly IReadOnlyList<double> AimedFrom;
            internal readonly string Says;

            private FirstLegLaunches(double longestGapSeconds, double everySeconds, Func<double, double> lastBefore, string says) : this()
                => (LongestGapSeconds, EverySeconds, LastBefore, Says) = (longestGapSeconds, everySeconds, lastBefore, says);

            internal FirstLegLaunches(StationOverhead passes)
                : this(passes.LongestGapSeconds(), passes.PeriodSeconds, passes.LastPassBefore, passes.ToString())
            {
            }

            internal FirstLegLaunches(MoonCarriedLeg leg) : this(leg.LongestGapSeconds, leg.MeanGapSeconds, leg.LastBefore, leg.ToString())
                => LineUp = leg.DescribeLineUp;

            internal FirstLegLaunches(AimedLeg leg) : this(leg.LongestGapSeconds, leg.MeanGapSeconds, leg.LastBefore, leg.ToString())
                => (LineUp, WayOf, AimedFrom) = (leg.DescribeLineUp, leg.WayOf, leg.DigestValues);
        }

        /// <summary>The way up from the ground of <paramref name="body"/>, the planet the flight leaves or a moon of it, to
        /// <paramref name="station"/>, or null with <paramref name="decline"/>: a second station before the flight leaves, a
        /// station whose orbit tilts (the ground turns about the pole alone), one that does not come over the launch site, or
        /// anything that meets the ground or the air of that body after the undock. With <paramref name="carried"/> the way there
        /// is one from the station <paramref name="first"/> in the space of a moon instead, or to one there.</summary>
        private static ClimbToStation ReadClimb(
            in LaunchPlanRequest request, IStationGeometrySource geometry, in ReaimMissionPlan plan, string body, LaunchStation station,
            MissionTrip trip, int transferMemberIndex, out string decline, MoonCarriedTurn carried = null, LaunchStation first = null,
            StationOverhead leaves = null, Func<StationOverhead, AimedLeg> aim = null, bool aims = false)
        {
            decline = null;
            double exitUT = plan.RecordedSoiExitUT;
            if (trip.StartDocks > 1 || trip.Stops.Exists(s => s.DockUT < exitUT))
                decline = ClimbDeclineStops;
            StationLockResult dock = decline != null ? default(StationLockResult) : StationOriginLock.ReadDock(
                trip.StartDockFocus, "the dock on the way up did not resolve", request.Tree, request.MemberWindowByIndex,
                request.Committed, geometry);
            TrajectoryMath.BoundaryFrame.BodyRotation? ground = geometry.BodyRotationOf(body);
            StationOverhead passes = null;
            double tolerance = MissionPeriodicity.ComputeStationToleranceSeconds(dock.Match.PeriodSeconds, dock.LeadSeconds);
            if (decline == null)
            {
                string why = dock.Reason;
                if (dock.HaveMeeting && dock.Match.Class == StationOrbitClass.Match && ground.HasValue)
                    passes = StationOverhead.TryBuild(
                        dock.Meeting, geometry.ReadStationOrbit(dock.Candidate.StationPid, dock.Candidate.StationGuid), carried?.TurnsAs ?? ground.Value,
                        dock.Match.BiasSeconds, tolerance, dock.LeadSeconds, out why,
                        turnRadians: carried == null ? (Func<double, double>)null : carried.Radians);
                if (passes == null)
                    decline = ClimbDeclinePasses + why;
            }
            // Turned with a moon on a tilted orbit the three line up once in years: aimed on the way they need not.
            AimedLeg aimed = decline == null && aim != null && (aims || carried.LosesTheMoon()) ? aim(passes) : null;
            if (aims && aimed == null)
                return null;
            if (decline != null)
                return null;
            FirstLegLaunches launches = aimed != null ? new FirstLegLaunches(aimed)
                : carried != null ? new FirstLegLaunches(new MoonCarriedLeg(leaves, passes, tolerance, carried)) : new FirstLegLaunches(passes);
            if (double.IsInfinity(launches.LongestGapSeconds))
            {
                decline = ClimbDeclinePasses + "[" + launches.Says + "]";
                return null;
            }

            // The two meet where the station's space begins and dock later: the stay is the docked time alone.
            double holdUT = HoldInTheStay(request, body, trip.StartDockUT, station.UndockUT);
            OrbitSegment? stayOrbit = null;
            if (double.IsNaN(holdUT))
            {
                holdUT = Math.Max(station.UndockUT - StayDrawnSeconds, (trip.StartDockUT + station.UndockUT) / 2.0);
                stayOrbit = ClimbStayOrbit.Of(
                    geometry.ReadStationOrbit(station.Pid, station.Guid).Elements, station.LateSeconds,
                    Math.Min(trip.StartDockUT + StayDrawnSeconds, (trip.StartDockUT + holdUT) / 2.0), station.UndockUT);
            }
            // Turned with a moon the ship finds the station a little off its turned place: it stays on the station's own orbit.
            if (carried != null)
                stayOrbit = ClimbStayOrbit.Of(
                    geometry.ReadStationOrbit(station.Pid, station.Guid).Elements, 0.0, trip.StartDockUT, station.UndockUT);
            Func<ClimbToStation> aimedInstead = null;
            if (aim != null && aimed == null)
            {
                LaunchPlanRequest asked = request;
                ReaimMissionPlan planned = plan;
                aimedInstead = () => ReadClimb(asked, geometry, planned, body, station, trip, transferMemberIndex, out _, carried, first, leaves, aim, true);
            }
            var climb = new ClimbToStation(
                ground.Value, trip.StartDockUT, holdUT, station.UndockUT,
                Math.Max(0.0, holdUT - StandSeconds - StayDrawnSeconds - trip.StartDockUT),
                launches.LongestGapSeconds, launches.EverySeconds,
                passes.BiasSeconds + (leaves?.BiasSeconds ?? 0.0), launches.LastBefore, stayOrbit,
                stayOrbit is OrbitSegment stay ? ClimbStayOrbit.RecordingsOf(request.Committed, request.MemberIndices, trip.StartDockUT, stay) : null,
                first, carried: carried, stationAsRecorded: station.AsRecorded, lineUp: launches.LineUp,
                aimed: launches.WayOf, aimedFrom: launches.AimedFrom, aimedInstead: aimedInstead);
            Recording transfer = transferMemberIndex >= 0 && transferMemberIndex < request.Committed.Count
                ? request.Committed[transferMemberIndex] : null;
            if (transfer == null || climb.IsFlownBefore(transfer.StartUT))
                decline = ClimbDeclineOneRecording;
            else
            {
                string down = carried == null ? ComesDownAfter(request, body, climb.HoldUT, exitUT)
                    : StandsOnEither(request, carried.Planet.BodyName, carried.Moon.BodyName);
                if (down != null)
                    decline = ClimbDeclineComesBack + down;
            }
            return decline == null ? climb : null;
        }

        /// <summary>The way up from the ground of <paramref name="shape"/>'s launch moon, or from a station of its planet, to a real
        /// station round it, with that station, for a flight that waits there for its window; null when the flight is none, or with a log line that says
        /// why it is not timed so. The flight on from the station then leaves as one that starts there.</summary>
        private static ClimbToStation ReadClimbAtTheMoon(
            in LaunchPlanRequest request, in MoonLaunchShape shape, in ReaimMissionPlan plan, int transferMemberIndex, out LaunchStation station)
        {
            station = null;
            if (shape.OuterMoon != null || !(request.Bodies is IStationGeometrySource geometry))
                return null;
            MissionTrip upFirst;
            bool fromAStation = TryReadStartStation(request, geometry, out StationLockResult first);
            if (fromAStation ? !TryReadSecondStation(request, ref geometry, plan, shape.LaunchMoon, ref first, out upFirst, out StationLockResult start)
                        || first.Meeting.BodyName != plan.LaunchBody
                    : !TryReadStationAboveTheGround(request, ref geometry, plan, out upFirst, out start) || start.Meeting.BodyName != shape.LaunchMoon
                        || !IsFlownThereAlone(request, shape.LaunchMoon, upFirst.StartDockUT))
                return null;
            string decline = start.Match.Class != StationOrbitClass.Match ? StationLaunchDeclineMoved : null;
            ClimbToStation climb = null;
            if (decline == null && (station = ReadLaunchStation(geometry, start, shape.LaunchMoon, request.Settings.FollowsTimingOf106)) == null)
                decline = StationLaunchDeclineOrbit;
            if (decline == null)
                climb = fromAStation
                    ? ReadLegWithTheMoon(request, geometry, plan, shape.LaunchMoon, first, station, upFirst, transferMemberIndex, out decline)
                    : ReadClimb(request, geometry, plan, shape.LaunchMoon, station, upFirst, transferMemberIndex, out decline);
            if (climb == null)
                LogStationAtTheMoon(request, start, shape.LaunchMoon, decline);
            return climb;
        }

        /// <summary>For a flight that begins at the station <paramref name="start"/> was read at: the flight on from the second
        /// station it docks with, round <paramref name="body"/>, with the reading of that one. False when it goes to none
        /// there before it leaves the planet, or both stations go round the same body.</summary>
        private static bool TryReadSecondStation(
            in LaunchPlanRequest request, ref IStationGeometrySource geometry, in ReaimMissionPlan plan, string body,
            ref StationLockResult start, out MissionTrip on, out StationLockResult second)
        {
            second = default(StationLockResult);
            MissionTrip read = request.Trip ?? request.ReadTrip;
            on = read?.FromSecondStation();
            if (on == null || start.Meeting.BodyName == body
                || !TryReadStationItWaitsAt(request, ref geometry, plan, on, out second) || second.Meeting.BodyName != body)
                return false;
            GoOnByTheRecordedOne(request, ref geometry, read.FromFirstStation(), ref start);
            return true;
        }

        /// <summary>The way between a station of <paramref name="moon"/> and one of the planet the flight then leaves, whichever is
        /// first: <paramref name="start"/> is the reading of the first, <paramref name="station"/> the second, which
        /// <paramref name="on"/> begins at. Turned with the moon (<see cref="MoonCarriedLeg"/>). Null with
        /// <paramref name="decline"/>.</summary>
        private static ClimbToStation ReadLegWithTheMoon(
            in LaunchPlanRequest request, IStationGeometrySource geometry, in ReaimMissionPlan plan, string moon, in StationLockResult start,
            LaunchStation station, MissionTrip on, int transferMemberIndex, out string decline)
        {
            MissionTrip from = (request.Trip ?? request.ReadTrip).FromFirstStation();
            bool outOfTheMoon = start.Meeting.BodyName == moon;
            LaunchStation first = null;
            decline = start.Match.Class != StationOrbitClass.Match ? StationLaunchDeclineMoved
                : from.StartDocks > 1 ? ClimbDeclineStops
                : (first = ReadLaunchStation(geometry, start, start.Meeting.BodyName, request.Settings.FollowsTimingOf106)) == null ? StationLaunchDeclineOrbit : null;
            if (decline != null)
                return null;
            double crossingUT = CrossingBetween(request, outOfTheMoon ? moon : plan.LaunchBody, outOfTheMoon ? plan.LaunchBody : moon,
                first.UndockUT, on.StartDockUT);
            TrajectoryMath.BoundaryFrame.BodyRotation? there = geometry.BodyRotationOf(moon), planet = geometry.BodyRotationOf(plan.LaunchBody);
            MoonCarriedTurn turn = !(request.Bodies is IMoonOrbitSource orbits) || !there.HasValue || !planet.HasValue ? null
                : MoonCarriedTurn.TryRead(orbits.ReadBodyOrbit(moon), there.Value, planet.Value, crossingUT, request.Bodies.SoiRadius(moon));
            if (turn == null)
            {
                decline = LegDeclineNoTurn + moon;
                return null;
            }
            StationOverhead leaves = StationOverhead.TryBuild(
                start.Meeting, geometry.ReadStationOrbit(first.Pid, first.Guid), turn.TurnsAs, start.Match.BiasSeconds,
                MissionPeriodicity.ComputeStationToleranceSeconds(start.Match.PeriodSeconds, 0.0), 0.0, out string why, turnRadians: turn.Radians);
            if (leaves == null)
            {
                decline = ClimbDeclinePasses + why;
                return null;
            }
            Func<StationOverhead, AimedLeg> aim = null;
            if (request.Settings.AimsBetweenItsStations)
            {
                LaunchPlanRequest asked = request;
                double fromUT = first.UndockUT, untilUT = on.StartDockUT;
                aim = comesTo => ReadAimedLeg(asked, moon, turn, outOfTheMoon ? comesTo : leaves, outOfTheMoon ? leaves : comesTo, fromUT, untilUT);
            }
            return ReadClimb(request, geometry, plan, outOfTheMoon ? plan.LaunchBody : moon, station, on, transferMemberIndex, out decline, turn, first, leaves, aim);
        }

        // The same way with one burn between the moon and its planet for every ship of the flight; null, with a log line, when one of
        // them cannot be aimed.
        private static AimedLeg ReadAimedLeg(
            in LaunchPlanRequest request, string moon, MoonCarriedTurn turn, StationOverhead atPlanet, StationOverhead atMoon, double fromUT, double untilUT)
        {
            List<MoonTrip.Piece> pieces = MoonTripPieces.DrawnPieces(request.MemberWindowByIndex, request.Committed,
                CollectLoopRiders(request.Committed, request.MemberIndices, request.Tree), fromUT);
            for (int i = 0; i < pieces.Count; i++)
            {
                MoonTrip.Piece piece = pieces[i];
                piece.ToUT = Math.Min(piece.ToUT, untilUT);
                pieces[i] = piece;
            }
            pieces.RemoveAll(p => p.Recording == null || !(Math.Max(p.FromUT, p.Recording.StartUT) < Math.Min(p.ToUT, p.Recording.EndUT)));
            StationLiveOrbit orbit = ((IMoonOrbitSource)request.Bodies).ReadBodyOrbit(moon);
            double lap = Math.Abs(turn.TurnsAs.RotationPeriod);
            void PlaceOnLap(double crossingUT, double share, out Vector3d position, out Vector3d velocity, out double turned)
            {
                turn.StateAt(crossingUT + share * lap, out position, out velocity);
                turned = turn.Radians(share * lap);
            }
            MoonBends bends = MoonBends.TryRead(
                MoonTrip.ReadNear(pieces, turn.Planet.BodyName, moon), pieces, turn.Planet.GravParameter, _ => turn.Moon.GravParameter,
                request.Bodies.SoiRadius(moon),
                new MoonBend.Limits(MoonBends.BurnLimitFor(orbit.Elements.inclination, 2.0 * Math.PI * orbit.Elements.semiMajorAxis / lap, request.Limits)),
                PlaceOnLap, out string reason, ways: new MoonBends.Ways { GoesOn = true, GroundRadius = (request.Bodies as ITourBodies)?.Find(turn.Planet.BodyName)?.ClearRadius }, lapSeconds: lap);
            if (bends == null && !SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "leg-not-aimed|" + request.Mission.Id + "|" + reason,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' the way between {turn.Planet.BodyName} and {moon} is not aimed: {reason}", 60.0);
            AimedLeg leg = bends == null ? null : new AimedLeg(atPlanet, atMoon, turn, bends);
            return leg == null || double.IsInfinity(leg.LongestGapSeconds) ? null : leg;
        }

        // When a ship of the flight goes from one body's space to the other's between two instants; NaN when none was recorded.
        private static double CrossingBetween(in LaunchPlanRequest request, string from, string to, double fromUT, double untilUT)
        {
            var orbits = new List<KeyValuePair<Recording, OrbitSegment>>();
            foreach (int m in request.MemberIndices)
                if (m >= 0 && m < request.Committed.Count && request.Committed[m]?.OrbitSegments != null)
                    foreach (OrbitSegment o in request.Committed[m].OrbitSegments)
                        if (!o.isPredicted && o.endUT > fromUT && o.startUT < untilUT)
                            orbits.Add(new KeyValuePair<Recording, OrbitSegment>(request.Committed[m], o));
            foreach (KeyValuePair<Recording, OrbitSegment> a in orbits.Where(o => o.Value.bodyName == from))
                foreach (KeyValuePair<Recording, OrbitSegment> b in orbits.Where(o => o.Value.bodyName == to))
                    if (Math.Abs(b.Value.startUT - a.Value.endUT) <= 1.0
                        && (ReferenceEquals(a.Key, b.Key) || OrbitArrivalTurn.IsSameVesselLine(a.Key, b.Key)))
                        return a.Value.endUT;
            return double.NaN;
        }

        /// <summary>The way down from a real station round <paramref name="shape"/>'s launch moon to that moon's ground, for a
        /// flight that lifts off again for another planet: it goes down when the station passes over the landing place, and
        /// waits landed for its window. Null when the flight is none, or with a log line that says why it is not timed so;
        /// the flight on from the ground then leaves as it would, and the station is not met.</summary>
        private static ClimbToStation ReadWayDownAtTheMoon(
            in LaunchPlanRequest request, in MoonLaunchShape shape, in ReaimMissionPlan plan, int transferMemberIndex, MoonOrbits orbits, bool turnsUnderIt)
        {
            if (shape.OuterMoon != null || !(request.Bodies is IStationGeometrySource geometry)
                || !TryReadStartStation(request, geometry, out StationLockResult start) || start.Meeting.BodyName != shape.LaunchMoon)
                return null;
            string moon = shape.LaunchMoon;
            double moonExitUT = shape.MoonExitUT;
            MissionTrip trip = (request.Trip ?? request.ReadTrip)?.FromFirstStation();
            GoOnByTheRecordedOne(request, ref geometry, trip, ref start);
            ClimbToStation down = null;
            string decline = trip == null || trip.StartDocks > 1 || trip.Stops.Exists(s => !s.OnGround && s.DockUT < moonExitUT) ? ClimbDeclineStops
                : !start.HaveMeeting || start.Match.Class != StationOrbitClass.Match ? StationLaunchDeclineMoved : null;
            LaunchStation station = null;
            if (decline == null && (station = ReadLaunchStation(geometry, start, moon, request.Settings.FollowsTimingOf106)) == null)
                decline = StationLaunchDeclineOrbit;
            if (decline == null)
                decline = ReadStayOnTheGround(request, moon, station.UndockUT, moonExitUT, transferMemberIndex, out StayOnTheGround stay)
                    ?? TryMake(stay);
            if (decline != null)
                LogStationAtTheMoon(request, start, moon, decline);
            return down;

            string TryMake(in StayOnTheGround stay)
            {
                TrajectoryMath.BoundaryFrame.BodyRotation ground = geometry.BodyRotationOf(moon).Value;
                StationOverhead passes = StationOverhead.TryBuild(
                    start.Meeting, geometry.ReadStationOrbit(start.Candidate.StationPid, start.Candidate.StationGuid), ground,
                    start.Match.BiasSeconds, MissionPeriodicity.ComputeStationToleranceSeconds(start.Match.PeriodSeconds, 0.0), 0.0, out string why);
                double gap = passes?.LongestGapSeconds() ?? double.PositiveInfinity;
                if (double.IsInfinity(gap))
                    return ClimbDeclinePasses + (why ?? "[" + passes + "]");
                down = new ClimbToStation(
                    ground, stay.IdleFromUT, stay.HoldUT, stay.LiftoffUT,
                    Math.Max(0.0, stay.HoldUT - StandSeconds - StayDrawnSeconds - stay.IdleFromUT), gap, passes.PeriodSeconds, passes.BiasSeconds,
                    passes.LastPassBefore, first: station, waitsOnTheGround: true);
                return null;
            }
        }

        // A stay on the ground a ship lifts off from again.
        private struct StayOnTheGround
        {
            // From when on nothing of the flight moves; the clock waits at; the ship lifts off.
            internal double IdleFromUT, HoldUT, LiftoffUT;
        }

        // The last stay on the moon's ground before the ship leaves the moon, or why there is none to wait in: the ship's own
        // recordings, or those of the stack it parted from as it lifted off.
        private static string ReadStayOnTheGround(
            in LaunchPlanRequest request, string moon, double fromUT, double moonExitUT, int transferMemberIndex, out StayOnTheGround stay)
        {
            stay = default(StayOnTheGround);
            IReadOnlyList<Recording> committed = request.Committed;
            Recording transfer = committed[transferMemberIndex];
            var members = request.MemberIndices.Where(m => m >= 0 && m < committed.Count && committed[m] != null).Select(m => committed[m]).ToList();
            List<Recording> ship = members.FindAll(r => ReferenceEquals(r, transfer) || OrbitArrivalTurn.IsSameVesselLine(transfer, r));
            bool Lands(TrackSection s) => (s.environment == SegmentEnvironment.SurfaceStationary || s.environment == SegmentEnvironment.SurfaceMobile)
                && s.startUT >= fromUT && s.endUT < moonExitUT && string.Equals(GhostPlaybackLogic.SectionBody(s), moon, StringComparison.Ordinal);
            List<TrackSection> landed = SectionsOf(ship).Where(Lands).ToList();
            if (landed.Count == 0)
            {
                double partsUT = ship.Min(r => r.StartUT);
                landed = SectionsOf(members.FindAll(r => !r.IsDebris)).Where(s => Lands(s) && Math.Abs(s.endUT - partsUT) <= 1.0).ToList();
            }
            if (landed.Count == 0)
                return WayDownDeclineNoStay;
            stay.LiftoffUT = landed.Max(s => s.endUT);
            // On a ship that taxies or drives before it lifts off, where it last stood.
            double liftoff = stay.LiftoffUT;
            double stood = landed.Where(s => s.environment == SegmentEnvironment.SurfaceStationary).Select(s => s.endUT - StandSeconds)
                .DefaultIfEmpty(liftoff).Max();
            double hold = stay.HoldUT = Math.Min(liftoff - StayDrawnSeconds, stood);
            if (!landed.Exists(s => s.startUT <= hold && s.endUT >= hold))
                return WayDownDeclineNoStay;
            // Only what stands idle is left out.
            var drawn = new List<Recording>(CollectLoopRiders(committed, request.MemberIndices, request.Tree));
            drawn.AddRange(members);
            double idleFrom = landed.Where(s => s.startUT <= hold).Min(s => s.startUT);
            foreach (TrackSection s in SectionsOf(drawn))
                if (s.startUT < hold && s.environment != SegmentEnvironment.SurfaceStationary && s.referenceFrame != ReferenceFrame.OrbitalCheckpoint)
                    idleFrom = Math.Max(idleFrom, Math.Min(s.endUT, hold));
            foreach (BranchPoint bp in request.Tree.BranchPoints)
                if (bp.UT < hold)
                    idleFrom = Math.Max(idleFrom, bp.UT);
            stay.IdleFromUT = idleFrom;
            // One recording cannot be flown at two times.
            return ship.Exists(r => r.StartUT < hold && (ReferenceEquals(r, transfer) || r.OrbitSegments.Exists(o => o.endUT > liftoff)))
                ? ClimbDeclineOneRecording : null;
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
            {
                var stoodOn = new HashSet<string>(StringComparer.Ordinal);
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(rec, stoodOn, request.Committed, fromUT, untilUT);
                if (stoodOn.Contains(planet))
                    return rec.RecordingId;
            }
            return null;
        }

        // Which of two bodies something of the unit stands on, or flies in the air of, at any time; null for neither. A way up
        // that turns with a moon needs both to be drawn in space alone.
        private static string StandsOnEither(in LaunchPlanRequest request, string planet, string moon)
        {
            IReadOnlyList<Recording> committed = request.Committed;
            HashSet<string> coupled = SurfaceCoupledBodiesOf(
                request.MemberIndices.Where(m => m >= 0 && m < committed.Count && committed[m] != null).Select(m => committed[m]).ToList(),
                CollectLoopRiders(committed, request.MemberIndices, request.Tree), request.MemberIndices, committed);
            return coupled.Contains(planet) ? planet : coupled.Contains(moon) ? moon : null;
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
