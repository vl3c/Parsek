using System;
using System.Collections.Generic;
using System.Globalization;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The last coast before a dock, made to reach the orbit the station has now.
    //
    // A launch is timed so that the station passes the recorded meeting point when the ship gets there. It
    // still passes some way beside it: its orbit is tilted or stretched and the flight is turned with the
    // planet, or the flight itself pushed it while they were docked. On the recorded path the ship would
    // arrive at an empty place and slide over to the station in the last two kilometres. So the coast before
    // the approach is aimed: it starts where it was recorded and ends as far from the station as it was
    // recorded to end, and what was flown between it and the dock (a braking burn, the approach) moves along
    // with the station. Coasting paths may be made anew (owner, 2026-12-24 11:11); a burn, a pass and a dock
    // keep their shape. When the last coast is too short to turn that much, an earlier one starts it and those
    // after it are aimed between their moved ends.
    //
    // Frame: the stored element frame of StationMeetingPoint, about the UNTURNED planet: whoever draws a
    // turned launch turns these orbits with the rest of the recorded path. Pure.

    /// <summary>One station approach's coasts, aimed anew for each launch
    /// (<see cref="LoopStationApproachPlan.Coast"/>).</summary>
    internal sealed class StationApproachCoast : IStationCoast
    {
        /// <summary>The most the aimed coasts may change the ship's speed by, all burns and the arrival
        /// together: the small rule for aiming at ground and directions (owner, 2026-12-24 11:15).</summary>
        internal const double MaxCostMetersPerSecond = 100.0;

        /// <summary>A station this close to its recorded place needs no other coast: the hand-over beside it
        /// takes up less than a port's length of a second.</summary>
        internal const double SmallestGapMeters = 30.0;

        // An earlier coast is only asked when the last one costs more than this.
        private const double CheapMetersPerSecond = 30.0;
        private const int MostCoasts = 4;
        private const double ShortestCoastSeconds = 30.0;
        private const int StartsPerCoast = 4;
        // Two recorded orbits that meet closer than this are one coast.
        private const double SameCoastMeters = 500.0;
        private const double SameCoastMetersPerSecond = 0.5;
        private const int SolverSteps = 20;
        private const double SolvedMeters = 0.01;
        private const int PathSamples = 48;
        private const int LaunchesKept = 16;

        private struct ShipCoast
        {
            internal double StartUT, EndUT;
            internal TwoBodyOrbit First, Last;
        }

        private readonly LoopStationApproachPlan plan;
        private readonly BodyRotation body;
        private readonly double lowestRadius;
        private readonly StationMeetingPoint meeting;
        private readonly TwoBodyOrbit station;
        private readonly TwoBodyOrbit stationThen;
        // The station's recorded place less stationThen's, where the recording gave it no speed of its own.
        private readonly Vector3d thenOffset;
        private readonly List<ShipCoast> coasts;
        private readonly Dictionary<long, AimedApproach> launches = new Dictionary<long, AimedApproach>();

        private StationApproachCoast(
            LoopStationApproachPlan plan, in BodyRotation body, double lowestRadius, in StationMeetingPoint meeting,
            in TwoBodyOrbit station, in TwoBodyOrbit stationThen, Vector3d thenOffset, List<ShipCoast> coasts)
        {
            this.plan = plan;
            this.body = body;
            this.lowestRadius = lowestRadius;
            this.meeting = meeting;
            this.station = station;
            this.stationThen = stationThen;
            this.thenOffset = thenOffset;
            this.coasts = coasts;
        }

        /// <summary>
        /// The coasts of <paramref name="carrier"/> that can be aimed for the approach <paramref name="plan"/>,
        /// or null with <paramref name="reason"/>. <paramref name="fromUT"/> is where the drawn part of the
        /// carrier begins; a ship that left something behind on the way is aimed from there on, so that the
        /// two part at one place. Pure.
        /// </summary>
        internal static StationApproachCoast TryBuild(
            LoopStationApproachPlan plan, in StationMeetingPoint meeting, in StationLiveOrbit live, in BodyRotation body,
            Recording carrier, double fromUT, RecordingTree tree, out string reason)
        {
            reason = null;
            if (plan == null || plan.AsRecorded || (plan.IsReanchored && !plan.IsTurnedRound) || plan.IsStartDock || carrier?.OrbitSegments == null)
                return Refuse("the approach is not drawn at a real station on the ship's own path", out reason);
            if (!live.Found || live.OnSurface || !(live.Elements.eccentricity < 1.0)
                || !string.Equals(live.Elements.bodyName, meeting.BodyName, StringComparison.Ordinal)
                || !string.Equals(body.BodyName, meeting.BodyName, StringComparison.Ordinal)
                || !TrajectoryMath.BoundaryFrame.IsUsable(body)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(live.Elements, body.GravParameter, out TwoBodyOrbit station)
                || !(station.Period > 0.0))
                return Refuse("the station's orbit does not propagate", out reason);
            if (!(plan.MeetingUT > fromUT) || !(plan.DockUT >= plan.MeetingUT))
                return Refuse("the ship's recording starts beside the station", out reason);

            Vector3d thenOffset = Vector3d.zero;
            TwoBodyOrbit then;
            if (!meeting.HasVelocity || !TwoBodyOrbit.TryCreate(
                    meeting.Inertial, meeting.HasSettledVelocity ? meeting.SettledVelocity : meeting.InertialVelocity,
                    body.GravParameter, meeting.UT, out then) || !(then.Eccentricity < 1.0))
            {
                if (!StationOrbitMatch.TryNearestPoint(station, meeting.Inertial, out double at, out _, out _))
                    return Refuse("the station does not pass the meeting point", out reason);
                station.GetStateAtUT(StationOrbitMatch.PassUTNearest(station, at, meeting.UT), out Vector3d p, out Vector3d v);
                if (!TwoBodyOrbit.TryCreate(p, v, body.GravParameter, meeting.UT, out then))
                    return Refuse("the station does not pass the meeting point", out reason);
                thenOffset = meeting.Inertial - p;
            }

            double from = Math.Max(fromUT, LastPartingUT(carrier, plan.MeetingUT, tree));
            List<ShipCoast> coasts = ReadCoasts(carrier.OrbitSegments, meeting.BodyName, body.GravParameter, from, plan.MeetingUT);
            if (coasts.Count == 0)
                return Refuse("no coast before the approach", out reason);
            return new StationApproachCoast(
                plan, body, live.BodyRadius + (live.BodyHasAtmosphere ? live.BodyAtmosphereDepth : 0.0),
                meeting, station, then, thenOffset, coasts);
        }

        private static StationApproachCoast Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        // The last instant before the approach at which the drawn path is not the ship's alone: it was beside
        // another vessel (drawn relative to that one), or something left it.
        private static double LastPartingUT(Recording carrier, double meetingUT, RecordingTree tree)
        {
            double last = double.NegativeInfinity;
            for (int i = 0; carrier.TrackSections != null && i < carrier.TrackSections.Count; i++)
            {
                TrackSection s = carrier.TrackSections[i];
                if (s.referenceFrame == ReferenceFrame.Relative && s.startUT < meetingUT - LoopStationAnchor.RunGapToleranceSeconds)
                    last = Math.Max(last, Math.Min(s.endUT, meetingUT));
            }
            for (int i = 0; tree?.BranchPoints != null && i < tree.BranchPoints.Count; i++)
            {
                BranchPoint b = tree.BranchPoints[i];
                if (b.UT < meetingUT && b.ParentRecordingIds != null && b.ParentRecordingIds.Contains(carrier.RecordingId))
                    last = Math.Max(last, b.UT);
            }
            return last;
        }

        private static List<ShipCoast> ReadCoasts(
            IReadOnlyList<OrbitSegment> segments, string bodyName, double mu, double fromUT, double untilUT)
        {
            var sorted = new List<OrbitSegment>(segments);
            sorted.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            var coasts = new List<ShipCoast>();
            foreach (OrbitSegment s in sorted)
            {
                double start = Math.Max(s.startUT, fromUT), end = Math.Min(s.endUT, untilUT);
                if (!(end > start) || !string.Equals(s.bodyName, bodyName, StringComparison.Ordinal)
                    || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, mu, out TwoBodyOrbit orbit))
                    continue;
                if (coasts.Count > 0)
                {
                    ShipCoast last = coasts[coasts.Count - 1];
                    if (start < last.EndUT)
                        start = last.EndUT;
                    if (!(end > start))
                        continue;
                    last.Last.GetStateAtUT(start, out Vector3d p, out Vector3d v);
                    orbit.GetStateAtUT(start, out Vector3d q, out Vector3d w);
                    if ((p - q).magnitude < SameCoastMeters && (v - w).magnitude < SameCoastMetersPerSecond)
                    {
                        last.EndUT = end;
                        last.Last = orbit;
                        coasts[coasts.Count - 1] = last;
                        continue;
                    }
                }
                coasts.Add(new ShipCoast { StartUT = start, EndUT = end, First = orbit, Last = orbit });
            }
            return coasts;
        }

        // ------------------------------------------------------------------ one launch

        IStationCoastLaunch IStationCoast.ForLaunch(
            double offsetSeconds, double turnedSeconds, double leftoverSeconds, IAimedLaunch onTheWay)
            => ForLaunch(offsetSeconds, turnedSeconds, leftoverSeconds, onTheWay);

        internal AimedApproach ForLaunch(
            double offsetSeconds, double turnedSeconds, double leftoverSeconds, IAimedLaunch onTheWay = null)
        {
            if (double.IsNaN(offsetSeconds) || double.IsNaN(turnedSeconds) || double.IsNaN(leftoverSeconds))
                return null;
            long key = BitConverter.DoubleToInt64Bits(offsetSeconds);
            if (!launches.TryGetValue(key, out AimedApproach launch) || launch.Leftover != leftoverSeconds)
            {
                if (launches.Count >= LaunchesKept)
                    launches.Clear();
                launch = new AimedApproach(this, offsetSeconds, body.Rotates ? 2.0 * Math.PI * (turnedSeconds / body.RotationPeriod % 1.0) : 0.0, leftoverSeconds,
                    onTheWay?.TiltAt(body.BodyName));
                launch.Solve();
                launches[key] = launch;
                launch.Log();
            }
            return launch.Aimed == null ? null : launch;
        }

        internal sealed class AimedApproach : IStationCoastLaunch
        {
            private readonly StationApproachCoast owner;
            private readonly double offset, turn;
            // The path it is aimed from already has its part here turned into the station's orbit.
            private readonly TrajectoryMath.AxisTurn? tilt;
            private double passUT;
            internal readonly double Leftover;
            internal List<OrbitSegment> Aimed;
            public bool OnTime { get; private set; }
            private double fromUT;
            private double cost = double.NaN;
            private double gap = double.NaN;
            private List<OrbitSegment> recordedSegments, segments;
            private IPlaybackTrajectory inner, trajectory;

            internal AimedApproach(StationApproachCoast owner, double offset, double turn, double leftover, TrajectoryMath.AxisTurn? tilt)
            {
                this.tilt = tilt;
                this.owner = owner;
                this.offset = offset;
                this.turn = turn;
                Leftover = leftover;
            }

            private static Vector3d Turned(Vector3d v, double angle)
            {
                double c = Math.Cos(angle), s = Math.Sin(angle);
                return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
            }

            private Vector3d Tilted(Vector3d v) => tilt?.Rotate(v) ?? v;

            // How far the station stands from its recorded place when the ship is drawn at recorded time ut,
            // about the unturned planet.
            private Vector3d Shift(double ut)
                => Turned(owner.station.GetPositionAtUT(passUT + (ut - owner.meeting.UT)), -turn)
                    - Tilted(owner.stationThen.GetPositionAtUT(ut) + owner.thenOffset);

            private Vector3d ShiftRate(double ut) => (Shift(ut + 0.5) - Shift(ut - 0.5));

            internal void Solve()
            {
                if (!StationOrbitMatch.TryNearestPoint(
                        owner.station, Turned(Tilted(owner.meeting.Inertial), turn), out double at, out _, out _))
                    return;
                double pass = StationOrbitMatch.PassUTNearest(owner.station, at, owner.meeting.UT);
                // First to the place the station has at that very second. The approach's own clock cannot
                // give a time error back on a short last stretch: the ship would stop short of the port.
                if (SolveFor(pass + Leftover))
                {
                    OnTime = Aimed != null;
                    return;
                }
                // Too much for the coasts: the clock takes up what it can, and the station has flown on by the rest.
                LoopStationApproachPlan plan = owner.plan;
                double lead = plan.MeetingUT - plan.RampStartUT;
                double taken = lead > 0.0 ? LoopStationAnchor.ClampLeftoverToRate(Leftover, lead, out _) : 0.0;
                if (taken != 0.0 && !double.IsNaN(taken))
                    SolveFor(pass + Leftover - taken);
            }

            // Aims at the station as it stands when it passes the meeting point at passAtUT. False when no
            // coast reaches it within the limit; true without orbits when it stands where it was recorded.
            private bool SolveFor(double passAtUT)
            {
                passUT = passAtUT;
                Aimed = null;
                cost = double.NaN;
                gap = Shift(owner.plan.MeetingUT).magnitude;
                if (!(gap > SmallestGapMeters))
                    return true;
                List<ShipCoast> all = owner.coasts;
                for (int first = all.Count - 1; first >= 0 && first >= all.Count - MostCoasts; first--)
                {
                    for (int k = 0; k < StartsPerCoast; k++)
                    {
                        double start = all[first].StartUT + (all[first].EndUT - all[first].StartUT) * k / StartsPerCoast;
                        if (all[first].EndUT - start < ShortestCoastSeconds)
                            break;
                        if (TrySolveFrom(first, start, out List<OrbitSegment> aimed, out double costs) && !(costs >= cost))
                        {
                            Aimed = aimed;
                            fromUT = start;
                            cost = costs;
                        }
                    }
                    if (cost <= CheapMetersPerSecond)
                        break;
                }
                return Aimed != null;
            }

            private bool TrySolveFrom(int first, double startUT, out List<OrbitSegment> aimed, out double costs)
            {
                aimed = new List<OrbitSegment>();
                costs = 0.0;
                for (int i = first; i < owner.coasts.Count; i++)
                {
                    ShipCoast coast = owner.coasts[i];
                    double start = i == first ? startUT : coast.StartUT;
                    coast.First.GetStateAtUT(start, out Vector3d p0, out Vector3d v0);
                    coast.Last.GetStateAtUT(coast.EndUT, out Vector3d p1, out Vector3d v1);
                    p0 = Tilted(p0);
                    v0 = Tilted(v0);
                    p1 = Tilted(p1);
                    v1 = Tilted(v1);
                    if (i > first)
                    {
                        p0 += Shift(start);
                        v0 += ShiftRate(start);
                    }
                    p1 += Shift(coast.EndUT);
                    v1 += ShiftRate(coast.EndUT);
                    if (!TryAim(p0, v0, start, p1, coast.EndUT, owner.body.GravParameter, out TwoBodyOrbit orbit))
                        return false;
                    orbit.GetStateAtUT(start, out _, out Vector3d from);
                    orbit.GetStateAtUT(coast.EndUT, out _, out Vector3d to);
                    costs += (from - v0).magnitude + (to - v1).magnitude;
                    if (!(costs <= MaxCostMetersPerSecond) || !StaysUp(coast, orbit, start))
                        return false;
                    aimed.Add(BallisticExtrapolator.CreateSegmentStoredFrame(orbit, owner.body.BodyName, start, coast.EndUT));
                }
                return aimed.Count > 0;
            }

            // An aimed coast goes no lower than the recorded one did, or than the air or the ground.
            private bool StaysUp(in ShipCoast coast, in TwoBodyOrbit orbit, double startUT)
            {
                double recorded = double.PositiveInfinity, now = double.PositiveInfinity;
                for (int k = 0; k <= PathSamples; k++)
                {
                    double ut = startUT + (coast.EndUT - startUT) * k / PathSamples;
                    recorded = Math.Min(recorded, coast.First.GetPositionAtUT(ut).magnitude);
                    now = Math.Min(now, orbit.GetPositionAtUT(ut).magnitude);
                }
                return now >= Math.Min(recorded, owner.lowestRadius) - 100.0;
            }

            // Whether the approach plan's ship flies this recorded time on an aimed coast (its orbit), beside
            // the station, or as recorded.
            private bool TryPlace(double ut, Vector3d recorded, out Vector3d place)
            {
                place = recorded;
                if (!(ut >= fromUT - TrajectoryMath.EdgeHoleSeconds) || !(ut <= owner.plan.DockUT + TrajectoryMath.EdgeHoleSeconds))
                    return false;
                for (int c = 0; c < Aimed.Count; c++)
                    if (ut >= Aimed[c].startUT - TrajectoryMath.EdgeHoleSeconds && ut <= Aimed[c].endUT + TrajectoryMath.EdgeHoleSeconds
                        && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(Aimed[c], owner.body.GravParameter, out TwoBodyOrbit orbit))
                    {
                        place = orbit.GetPositionAtUT(ut);
                        return true;
                    }
                if (ut < fromUT)
                    return false;
                place = recorded + Shift(ut);
                return true;
            }

            private List<TrajectoryPoint> Place(List<TrajectoryPoint> recorded, List<TrackSection> flatSections)
            {
                List<TrajectoryPoint> result = null;
                BodyRotation body = owner.body;
                for (int i = 0; recorded != null && i < recorded.Count; i++)
                {
                    TrajectoryPoint p = recorded[i];
                    // A flat sample can hold metres beside the anchor, not a place.
                    if (!string.Equals(p.bodyName, body.BodyName, StringComparison.Ordinal)
                        || FlatPointFrameDispatch.Classify(flatSections, p, out _) != FlatPointFrame.BodyFixed)
                        continue;
                    double lon = p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, p.ut);
                    if (!TryPlace(p.ut, TrajectoryMath.BoundaryFrame.BodyFixedCartesian(p.latitude, lon, p.altitude, body.Radius),
                            out Vector3d place)
                        || !TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                            place, body, p.ut, out double lat, out double at, out double alt))
                        continue;
                    p.latitude = lat;
                    p.longitude = at;
                    p.altitude = alt;
                    result = result ?? new List<TrajectoryPoint>(recorded);
                    result[i] = p;
                }
                return result;
            }

            private List<TrackSection> Place(List<TrackSection> recorded)
            {
                List<TrackSection> result = null;
                for (int i = 0; recorded != null && i < recorded.Count; i++)
                {
                    TrackSection s = recorded[i];
                    if (s.endUT < fromUT || s.startUT > owner.plan.DockUT)
                        continue;
                    if (s.referenceFrame == ReferenceFrame.Relative)
                        s.bodyFixedFrames = Place(s.bodyFixedFrames, null) ?? s.bodyFixedFrames;
                    else
                    {
                        s.frames = Place(s.frames, null) ?? s.frames;
                        if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.checkpoints != null)
                            s.checkpoints = AimedCoast.Replace(s.checkpoints, Aimed, s.startUT, s.endUT);
                    }
                    result = result ?? new List<TrackSection>(recorded);
                    result[i] = s;
                }
                return result;
            }

            /// <summary>How <see cref="Place"/> moves a sample of recorded time <paramref name="ut"/>: onto an aimed coast, or
            /// with the station from where it was recorded (<paramref name="stationThen"/> with
            /// <paramref name="stationThenOffset"/>, before <see cref="Tilt"/>) to where it is. False for one that stays. Pure.</summary>
            internal bool TryTellMove(double ut, out OrbitSegment? coast, out OrbitSegment stationThen, out Vector3d stationThenOffset)
            {
                coast = null;
                stationThen = BallisticExtrapolator.CreateSegmentStoredFrame(owner.stationThen, owner.body.BodyName, fromUT, owner.plan.DockUT);
                stationThenOffset = owner.thenOffset;
                if (Aimed == null || !TryPlace(ut, Vector3d.zero, out _))
                    return false;
                foreach (OrbitSegment aimed in Aimed)
                    if (!coast.HasValue && ut >= aimed.startUT - TrajectoryMath.EdgeHoleSeconds && ut <= aimed.endUT + TrajectoryMath.EdgeHoleSeconds)
                        coast = aimed;
                return true;
            }

            /// <summary>The approach among what aims a launch; null for none.</summary>
            internal static AimedApproach Of(IAimedLaunch aim) => aim as AimedApproach ?? (aim as AfterAMoon)?.Then;

            /// <summary>How what was recorded on the way is turned into the station's orbit first; null for nothing.</summary>
            internal TrajectoryMath.AxisTurn? Tilt => tilt;

            public bool TryGetAimedSegments(
                string recordingId, List<OrbitSegment> recorded, double offsetSeconds,
                out List<OrbitSegment> segmentsNow, out List<OrbitSegment> coastsNow)
            {
                segmentsNow = coastsNow = null;
                if (Aimed == null || recorded == null
                    || !string.Equals(recordingId, owner.plan.CarrierRecordingId, StringComparison.Ordinal))
                    return false;
                if (segments == null || (!ReferenceEquals(recordedSegments, recorded) && !ReferenceEquals(segments, recorded)))
                {
                    recordedSegments = recorded;
                    segments = AimedCoast.Replace(recorded, Aimed, fromUT, owner.plan.DockUT);
                }
                segmentsNow = segments;
                coastsNow = Aimed;
                return true;
            }

            public IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, double offsetSeconds)
            {
                if (recorded == null || !TryGetAimedSegments(
                        recorded.RecordingId, recorded.OrbitSegments, offsetSeconds, out List<OrbitSegment> now, out _))
                    return recorded;
                if (!ReferenceEquals(inner, recorded))
                {
                    inner = recorded;
                    trajectory = new Reaim.ReaimedPieceTrajectory(recorded, new Reaim.OrbitArrivalTurn.TurnedPieceSurface
                    {
                        Segments = now,
                        Sections = Place(recorded.TrackSections),
                        Points = Place(recorded.Points, recorded.TrackSections),
                    }, 0.0, new TurnedBodies { Tilts = Reaim.ReaimedPieceTrajectory.TurnedConicBodiesOf(recorded).Tilts }) { CoastBridges = (recorded as Reaim.ReaimedPieceTrajectory)?.CoastBridges };
                }
                return trajectory;
            }

            public TrajectoryMath.AxisTurn? TiltAt(string bodyName)
                => string.Equals(bodyName, owner.body.BodyName, StringComparison.Ordinal) ? tilt : null;

            private readonly UnrecordedCoastBridgeCache bridges = new UnrecordedCoastBridgeCache();

            public Recording DrawnRecording(Recording recorded, double offsetSeconds)
            {
                if (recorded == null || recorded.ViewPathKey != 0)
                    return recorded;
                IPlaybackTrajectory aimed = AimedTrajectory(recorded, offsetSeconds);
                return ReferenceEquals(aimed, recorded) ? recorded : ViewOf(recorded, aimed);
            }

            private Recording ViewOf(Recording recorded, IPlaybackTrajectory aimed)
                => recorded.CreateReadViewWithPath(
                    aimed.Points, aimed.OrbitSegments, aimed.TrackSections, bridges,
                    BitConverter.DoubleToInt64Bits(offset) ^ BitConverter.DoubleToInt64Bits(passUT) | 1L);

            private AfterAMoon afterAMoon;

            public IAimedLaunch After(IAimedLaunch onTheWay)
            {
                if (onTheWay == null)
                    return this;
                if (!ReferenceEquals(afterAMoon?.First, onTheWay))
                    afterAMoon = new AfterAMoon(onTheWay, this);
                return afterAMoon;
            }

            // A flight to a station round a moon: its ships are aimed at the moon first, and round it at the station.
            private sealed class AfterAMoon : IAimedLaunch
            {
                internal readonly IAimedLaunch First;
                internal AimedApproach Then => then;
                private readonly AimedApproach then;
                // Of the one recording that docks.
                private List<OrbitSegment> recordedSegments, segments, coasts;

                internal AfterAMoon(IAimedLaunch first, AimedApproach then)
                {
                    First = first;
                    this.then = then;
                }

                public bool TryGetAimedSegments(
                    string recordingId, List<OrbitSegment> recorded, double offsetSeconds,
                    out List<OrbitSegment> segmentsNow, out List<OrbitSegment> coastsNow)
                {
                    bool docks = string.Equals(recordingId, then.owner.plan.CarrierRecordingId, StringComparison.Ordinal);
                    if (docks && segments != null && (ReferenceEquals(recordedSegments, recorded) || ReferenceEquals(segments, recorded)))
                    {
                        segmentsNow = segments;
                        coastsNow = coasts;
                        return true;
                    }
                    bool aimed = First.TryGetAimedSegments(recordingId, recorded, offsetSeconds, out segmentsNow, out coastsNow);
                    if (!docks || !then.TryGetAimedSegments(
                            recordingId, aimed ? segmentsNow : recorded, offsetSeconds, out List<OrbitSegment> last, out List<OrbitSegment> own))
                        return aimed;
                    recordedSegments = recorded;
                    segments = last;
                    coasts = new List<OrbitSegment>(aimed ? coastsNow : new List<OrbitSegment>());
                    coasts.AddRange(own);
                    segmentsNow = segments;
                    coastsNow = coasts;
                    return true;
                }

                public TrajectoryMath.AxisTurn? TiltAt(string bodyName) => First.TiltAt(bodyName);

                public IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, double offsetSeconds)
                    => then.AimedTrajectory(First.AimedTrajectory(recorded, offsetSeconds), offsetSeconds);

                public Recording DrawnRecording(Recording recorded, double offsetSeconds)
                {
                    if (recorded == null || recorded.ViewPathKey != 0)
                        return recorded;
                    IPlaybackTrajectory first = First.AimedTrajectory(recorded, offsetSeconds);
                    IPlaybackTrajectory aimed = then.AimedTrajectory(first, offsetSeconds);
                    return ReferenceEquals(aimed, first) ? First.DrawnRecording(recorded, offsetSeconds) : then.ViewOf(recorded, aimed);
                }
            }

            internal void Log()
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.InfoRateLimited(LoopStationAnchor.Tag,
                    "coast|" + owner.plan.CarrierRecordingId + "|" + offset.ToString("F0", ic),
                    $"coast to the station: rec={owner.plan.CarrierRecordingId} launched {offset.ToString("F1", ic)}s after the " +
                    $"recorded flight, station {gap.ToString("F0", ic)}m from its recorded place: " +
                    (Aimed == null
                        ? gap > SmallestGapMeters ? "no coast reaches it, flown as recorded" : "flown as recorded"
                        : $"aimed from ut={fromUT.ToString("F1", ic)} in {Aimed.Count.ToString(ic)} coast(s), " +
                            $"{cost.ToString("F1", ic)}m/s, " +
                            (OnTime ? "on time" : $"{Leftover.ToString("F1", ic)}s left to the approach")), 60.0);
            }
        }

        // Aims a coast that starts at p0 with about velocity v0 so that it is at p1 at the end: the change of
        // the start velocity is searched from the recorded one, so a coast of several laps stays the same one.
        private static bool TryAim(
            Vector3d p0, Vector3d v0, double startUT, Vector3d p1, double endUT, double mu, out TwoBodyOrbit orbit)
        {
            orbit = default(TwoBodyOrbit);
            const double h = 0.01;
            Vector3d v = v0;
            for (int step = 0; step < SolverSteps; step++)
            {
                if (!TryEnd(p0, v, startUT, endUT, mu, out orbit, out Vector3d end))
                    return false;
                Vector3d miss = p1 - end;
                if (miss.magnitude <= SolvedMeters)
                    return true;
                if (!TryEnd(p0, v + new Vector3d(h, 0, 0), startUT, endUT, mu, out _, out Vector3d ex)
                    || !TryEnd(p0, v + new Vector3d(0, h, 0), startUT, endUT, mu, out _, out Vector3d ey)
                    || !TryEnd(p0, v + new Vector3d(0, 0, h), startUT, endUT, mu, out _, out Vector3d ez))
                    return false;
                Vector3d a = (ex - end) / h, b = (ey - end) / h, c = (ez - end) / h;
                double det = Vector3d.Dot(a, Vector3d.Cross(b, c));
                if (!(Math.Abs(det) > 0.0))
                    return false;
                v += new Vector3d(
                    Vector3d.Dot(miss, Vector3d.Cross(b, c)) / det,
                    Vector3d.Dot(a, Vector3d.Cross(miss, c)) / det,
                    Vector3d.Dot(a, Vector3d.Cross(b, miss)) / det);
                if (!((v - v0).magnitude <= 2.0 * MaxCostMetersPerSecond))
                    return false;
            }
            return false;
        }

        private static bool TryEnd(
            Vector3d p0, Vector3d v, double startUT, double endUT, double mu, out TwoBodyOrbit orbit, out Vector3d end)
        {
            end = default(Vector3d);
            if (!TwoBodyOrbit.TryCreate(p0, v, mu, startUT, out orbit))
                return false;
            end = orbit.GetPositionAtUT(endUT);
            return !double.IsNaN(end.x + end.y + end.z);
        }
    }
}
