using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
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
    // A ship with no coast before the approach, or with none that reaches the station within the limit, keeps its
    // path and slides over to the station in the last five minutes before the dock (owner, 2026-12-29).
    //
    // Frame: the stored element frame of StationMeetingPoint, about the UNTURNED planet: whoever draws a
    // turned launch turns these orbits with the rest of the recorded path. Pure.

    /// <summary>One station approach's coasts, aimed anew for each launch
    /// (<see cref="LoopStationApproachPlan.Coast"/>).</summary>
    internal sealed class StationApproachCoast : IStationCoast
    {
        /// <summary>A station this close to its recorded place needs no other coast: the hand-over beside it
        /// takes up less than a port's length of a second.</summary>
        internal const double SmallestGapMeters = 30.0;

        // An earlier coast is only asked when the last one costs more than this.
        internal const double CheapMetersPerSecond = 30.0;
        internal const int MostCoasts = 4;
        internal const double ShortestCoastSeconds = 30.0;
        internal const int StartsPerCoast = 4;
        internal const int PathSamples = 48;

        /// <summary>A ship that slides over to its station starts this long before the dock, and earlier when it would slide
        /// faster than <see cref="SlideMetersPerSecond"/> (owner, 2026-12-29).</summary>
        internal const double SlideSeconds = 300.0;
        internal const double SlideMetersPerSecond = 30.0;
        // The steepest a slide gets, over its mean.
        private const double SlideSteepness = 1.5;
        // An orbit the ship slides off is drawn as so many arcs: its speed changes at every joint, most on a slide of seconds.
        private const int SlideArcCount = 40;
        internal const double SlideArcMetersPerSecond = 5000.0;
        // The longest of them, as a share of a lap: near a whole one no arc joins its ends.
        private const double SlideArcLap = 0.125;
        // So near it a ship that slides keeps the side of the station it was recorded on, as a share of how far that is from the
        // middle of its body. It costs the ship at most a hundredth of its height above that middle.
        private const double BesideShare = 0.01;
        // A ship that circles on while the clock waits is drawn on the orbit it is on at that very instant.
        private const double JustAfterSeconds = 0.05;
        private const int LaunchesKept = 16;

        private readonly LoopStationApproachPlan plan;
        private readonly BodyRotation body;
        private readonly double lowestRadius;
        // The most the aimed coasts may change the ship's speed by, all burns and the arrival together.
        private readonly double mostMetersPerSecond;
        private readonly StationMeetingPoint meeting;
        private readonly TwoBodyOrbit station;
        private readonly TwoBodyOrbit stationThen;
        // The station's recorded place less stationThen's, where the recording gave it no speed of its own.
        private readonly Vector3d thenOffset;
        private readonly List<ShipCoast> coasts;
        // The recorded orbits of the ship, and the first instant at which its path is its own alone.
        private readonly List<OrbitSegment> orbits;
        private readonly double ownPathUT;
        private readonly Dictionary<long, AimedApproach> launches = new Dictionary<long, AimedApproach>();

        private StationApproachCoast(
            LoopStationApproachPlan plan, in BodyRotation body, double lowestRadius, in StationMeetingPoint meeting,
            in TwoBodyOrbit station, in TwoBodyOrbit stationThen, Vector3d thenOffset, List<ShipCoast> coasts,
            List<OrbitSegment> orbits, double ownPathUT, double mostMetersPerSecond)
        {
            this.orbits = new List<OrbitSegment>(orbits);
            this.orbits.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            this.ownPathUT = ownPathUT;
            this.mostMetersPerSecond = mostMetersPerSecond;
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
            Recording carrier, double fromUT, RecordingTree tree, out string reason, SpeedLimits limits = default)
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

            List<ShipCoast> coasts = CoastsBefore(carrier, meeting.BodyName, body.GravParameter, fromUT, plan.MeetingUT, tree);
            double ownPathUT = Math.Max(fromUT, LastPartingUT(carrier, plan.MeetingUT, tree));
            if (coasts.Count == 0 && !(plan.MeetingUT - ownPathUT >= ShortestCoastSeconds))
                return Refuse("neither a coast nor a path of its own before the approach", out reason);
            return new StationApproachCoast(
                plan, body, live.BodyRadius + (live.BodyHasAtmosphere ? live.BodyAtmosphereDepth : 0.0),
                meeting, station, then, thenOffset, coasts, carrier.OrbitSegments, ownPathUT, limits.Aiming);
        }

        /// <summary>The coasts of <paramref name="carrier"/> from <paramref name="fromUT"/> on up to its meeting with the station
        /// that may be aimed anew. Pure.</summary>
        internal static List<ShipCoast> CoastsBefore(
            Recording carrier, string bodyName, double mu, double fromUT, double meetingUT, RecordingTree tree)
            => ShipCoast.ReadCoasts(
                carrier.OrbitSegments, bodyName, mu, Math.Max(fromUT, LastPartingUT(carrier, meetingUT, tree)), meetingUT);

        /// <summary>
        /// The coasts that bring the ship to a station that is <paramref name="shift"/> (of the recorded time) off its recorded place:
        /// the last one of <paramref name="all"/> from one of four places on, or an earlier one and those after it. The cheapest within
        /// <paramref name="mostMetersPerSecond"/> that stays up (<see cref="StaysUp"/>), null when none does. The recorded path is
        /// turned by <paramref name="tilted"/> first, and kept up to <paramref name="notBeforeUT"/>. Pure.
        /// </summary>
        internal static List<OrbitSegment> Aim(
            List<ShipCoast> all, Func<double, Vector3d> shift, Func<Vector3d, Vector3d> tilted, double mu, double mostMetersPerSecond,
            double lowestRadius, string bodyName, out double fromUT, out double cost, double notBeforeUT = double.NegativeInfinity)
        {
            List<OrbitSegment> best = null;
            fromUT = cost = double.NaN;
            for (int first = all.Count - 1; first >= 0 && first >= all.Count - MostCoasts; first--)
            {
                for (int k = 0; k < StartsPerCoast; k++)
                {
                    double begins = Math.Max(all[first].StartUT, notBeforeUT);
                    double start = begins + (all[first].EndUT - begins) * k / StartsPerCoast;
                    if (all[first].EndUT - start < ShortestCoastSeconds)
                        break;
                    if (TryAimFrom(all, first, start, shift, tilted, mu, mostMetersPerSecond, lowestRadius, bodyName,
                            out List<OrbitSegment> aimed, out double costs) && !(costs >= cost))
                    {
                        best = aimed;
                        fromUT = start;
                        cost = costs;
                    }
                }
                if (cost <= CheapMetersPerSecond || all[first].StartUT <= notBeforeUT)
                    break;
            }
            return best;
        }

        private static bool TryAimFrom(
            List<ShipCoast> all, int first, double startUT, Func<double, Vector3d> shift, Func<Vector3d, Vector3d> tilted, double mu,
            double mostMetersPerSecond, double lowestRadius, string bodyName, out List<OrbitSegment> aimed, out double costs)
        {
            aimed = new List<OrbitSegment>();
            costs = 0.0;
            for (int i = first; i < all.Count; i++)
            {
                ShipCoast coast = all[i];
                double start = i == first ? startUT : coast.StartUT;
                coast.First.GetStateAtUT(start, out Vector3d p0, out Vector3d v0);
                coast.Last.GetStateAtUT(coast.EndUT, out Vector3d p1, out Vector3d v1);
                p0 = tilted(p0);
                v0 = tilted(v0);
                p1 = tilted(p1) + shift(coast.EndUT);
                v1 = tilted(v1) + ShiftRate(shift, coast.EndUT);
                if (i > first)
                {
                    p0 += shift(start);
                    v0 += ShiftRate(shift, start);
                }
                if (!ShipCoast.TryAim(p0, v0, start, p1, coast.EndUT, mu, mostMetersPerSecond, out TwoBodyOrbit orbit))
                    return false;
                orbit.GetStateAtUT(start, out _, out Vector3d from);
                orbit.GetStateAtUT(coast.EndUT, out _, out Vector3d to);
                costs += (from - v0).magnitude + (to - v1).magnitude;
                if (!(costs <= mostMetersPerSecond) || !StaysUp(coast.First, orbit, start, coast.EndUT, lowestRadius))
                    return false;
                aimed.Add(BallisticExtrapolator.CreateSegmentStoredFrame(orbit, bodyName, start, coast.EndUT));
            }
            return aimed.Count > 0;
        }

        /// <summary>How long a ship slides that has <paramref name="gapMeters"/> to go. Pure.</summary>
        internal static double SlideSecondsFor(double gapMeters)
            => Math.Max(SlideSeconds, SlideSteepness * gapMeters / SlideMetersPerSecond);

        /// <summary>When a ship that docks at <paramref name="dockUT"/> begins to slide, to be there at <paramref name="untilUT"/>:
        /// <paramref name="notBeforeUT"/> at the earliest, and it is faster then. Pure.</summary>
        internal static double SlideStartUT(double gapMeters, double dockUT, double untilUT, double notBeforeUT)
            => Math.Max(notBeforeUT, Math.Min(dockUT - SlideSeconds, untilUT - SlideSecondsFor(gapMeters)));

        /// <summary>The fastest it slides. Pure.</summary>
        internal static double SlideSpeed(double gapMeters, double seconds) => SlideSteepness * gapMeters / seconds;

        /// <summary>0 to 1 for <paramref name="x"/> from 0 to 1, starting and ending at rest. Pure.</summary>
        internal static double Eased(double x)
        {
            x = Math.Max(0.0, Math.Min(1.0, x));
            return x * x * (3.0 - 2.0 * x);
        }

        /// <summary>Where a ship recorded at <paramref name="place"/>, beside a station at <paramref name="then"/>, is when it has
        /// slid <paramref name="share"/> of the way to the station's place <paramref name="now"/>, from 0 (its own place) to 1 (moved
        /// as far as the station). It goes round the body and keeps its height: straight across, a long slide would lead through
        /// the ground. With <paramref name="round"/> it keeps the way round it began, <paramref name="ut"/> being the time. Pure.</summary>
        internal static Vector3d SlidOver(Vector3d place, Vector3d then, Vector3d now, double share, WayRound round = null, double ut = double.NaN)
        {
            Vector3d axis = Vector3d.Cross(then, now);
            double degrees = Math.Atan2(axis.magnitude, Vector3d.Dot(then, now)) * (180.0 / Math.PI);
            axis = axis.magnitude > 0.0 ? axis.normalized : new Vector3d(0.0, 0.0, 1.0);
            if (round != null)
            {
                axis = round.Axis;
                degrees = round.DegreesAt(ut, then, now);
            }
            TrajectoryMath.AxisTurn whole = TrajectoryMath.AxisTurn.About(axis, degrees);
            // Turned with the station, a ship beside it would stand on another side of it: made good there, and only there.
            Vector3d beside = then - place;
            return TrajectoryMath.AxisTurn.About(axis, share * degrees).Rotate(place) + (now - whole.Rotate(then)) * share + (whole.Rotate(beside) - beside) * (share * NearShare(beside, then));
        }

        /// <summary>How far round a body a pushed station is from its recorded place, followed from the undock on: the shorter way
        /// round changes sides where the two stand half a lap apart, and the ship would be on the other side of the body at once.</summary>
        internal sealed class WayRound
        {
            private readonly TwoBodyOrbit then, now;
            private readonly double fromUT, startDegrees;
            private readonly Vector3d thenFrom, nowFrom;

            internal readonly Vector3d Axis;

            internal WayRound(in TwoBodyOrbit then, in TwoBodyOrbit now, double fromUT)
            {
                this.then = then;
                this.now = now;
                this.fromUT = fromUT;
                then.GetStateAtUT(fromUT, out thenFrom, out Vector3d speed);
                nowFrom = now.GetPositionAtUT(fromUT);
                Axis = Vector3d.Cross(thenFrom, speed).normalized;
                startDegrees = Round(thenFrom, nowFrom);
            }

            // About Axis, from -180 to 180.
            private double Round(Vector3d from, Vector3d to)
                => Math.Atan2(Vector3d.Dot(Axis, Vector3d.Cross(from, to)), Vector3d.Dot(from, to) - Vector3d.Dot(Axis, from) * Vector3d.Dot(Axis, to))
                    * (180.0 / Math.PI);

            // How far a station has gone round since the undock. A lap brings it back to the very place, whatever its orbit.
            private double Flown(in TwoBodyOrbit orbit, Vector3d from, Vector3d at, double ut)
            {
                double laps = (ut - fromUT) / orbit.Period, whole = Math.Floor(laps), degrees = Round(from, at);
                if (degrees < 0.0)
                    degrees += 360.0;
                double part = laps - whole;
                if (part < AtTheLap && degrees > 180.0)
                    degrees -= 360.0;
                else if (part > 1.0 - AtTheLap && degrees < 180.0)
                    degrees += 360.0;
                return degrees + 360.0 * whole;
            }

            // Rounding puts a place at the end of a lap on either side of it.
            private const double AtTheLap = 1e-6;

            /// <summary>From the one place to the other then, with every whole lap gained or lost since.</summary>
            internal double DegreesAt(double ut, Vector3d thenPlace, Vector3d nowPlace)
                => startDegrees + Flown(now, nowFrom, nowPlace, ut) - Flown(then, thenFrom, thenPlace, ut);
        }

        /// <summary>1 beside the station, going to 0 away from it. Pure.</summary>
        internal static double NearShare(Vector3d beside, Vector3d place)
        {
            double near = beside.sqrMagnitude / (BesideShare * BesideShare * place.sqrMagnitude);
            return 1.0 / (1.0 + near * near);
        }

        /// <summary>What <paramref name="orbits"/>, sorted by time, are between the two times on a path that
        /// <paramref name="moved"/> makes of each place and its time: <paramref name="count"/> arcs or a few more between places of that path. Empty where
        /// it has no orbits, null when one cannot be drawn. Pure.</summary>
        internal static List<OrbitSegment> SlideArcs(
            List<OrbitSegment> orbits, double fromUT, double toUT, string bodyName, double mu,
            Func<Vector3d, double, Vector3d> moved, int count = SlideArcCount)
        {
            double longest = (toUT - fromUT) / count;
            var arcs = new List<OrbitSegment>();
            for (int i = 0; i < orbits.Count; i++)
            {
                OrbitSegment s = orbits[i];
                double from = Math.Max(s.startUT, fromUT), to = Math.Min(s.endUT, toUT);
                if (arcs.Count > 0)
                    from = Math.Max(from, arcs[arcs.Count - 1].endUT);
                if (!(to > from) || !string.Equals(s.bodyName, bodyName, StringComparison.Ordinal))
                    continue;
                if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, mu, out TwoBodyOrbit orbit))
                    return null;
                Vector3d At(double ut) => moved(orbit.GetPositionAtUT(ut), ut);
                double most = orbit.Period > 0.0 ? Math.Min(longest, orbit.Period * SlideArcLap) : longest;
                int parts = Math.Max(1, (int)Math.Ceiling((to - from) / most));
                for (int k = 0; k < parts; k++)
                {
                    double a = from + (to - from) * k / parts, b = k + 1 < parts ? from + (to - from) * (k + 1) / parts : to;
                    if (!ShipCoast.TryAim(
                            At(a), At(a + 0.5) - At(a - 0.5), a, At(b), b, mu, SlideArcMetersPerSecond, out TwoBodyOrbit arc))
                        return null;
                    arcs.Add(BallisticExtrapolator.CreateSegmentStoredFrame(arc, bodyName, a, b));
                }
            }
            return arcs;
        }

        private static Vector3d ShiftRate(Func<double, Vector3d> shift, double ut) => shift(ut + 0.5) - shift(ut - 0.5);

        private static StationApproachCoast Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        // The last instant before the approach at which the drawn path is not the ship's alone: it was beside
        // another vessel (drawn relative to that one), or something left it.
        internal static double LastPartingUT(Recording carrier, double meetingUT, RecordingTree tree)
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

        /// <summary>Whether an aimed coast goes no lower than the recorded one did, or than the air or the ground
        /// (<paramref name="lowestRadius"/>). Pure.</summary>
        internal static bool StaysUp(
            in TwoBodyOrbit recordedOrbit, in TwoBodyOrbit orbit, double startUT, double endUT, double lowestRadius)
        {
            double recorded = double.PositiveInfinity, now = double.PositiveInfinity;
            for (int k = 0; k <= PathSamples; k++)
            {
                double ut = startUT + (endUT - startUT) * k / PathSamples;
                recorded = Math.Min(recorded, recordedOrbit.GetPositionAtUT(ut).magnitude);
                now = Math.Min(now, orbit.GetPositionAtUT(ut).magnitude);
            }
            return now >= Math.Min(recorded, lowestRadius) - 100.0;
        }

        // ------------------------------------------------------------------ one launch

        IStationCoastLaunch IStationCoast.ForLaunch(
            double offsetSeconds, double turnedSeconds, double leftoverSeconds, IAimedLaunch onTheWay)
            => ForLaunch(offsetSeconds, turnedSeconds, leftoverSeconds, onTheWay);

        public string BodyName => body.BodyName;

        public IStationCoastLaunch ForLaunchAtLaterDock(
            double offsetSeconds, double turnedSeconds, double changedUntilUT, IAimedLaunch onTheWay)
        {
            double turn = TurnOf(turnedSeconds), ut = meeting.UT + offsetSeconds, notBeforeUT = changedUntilUT + JustAfterSeconds;
            // Asked for on every read of every frame, so a launch that is known is not looked up on the station's orbit again.
            if (launches.TryGetValue(BitConverter.DoubleToInt64Bits(offsetSeconds), out AimedApproach known) && known.IsFor(turn, notBeforeUT))
                return known.Aimed == null ? null : known;
            PassesLookedUp++;
            Vector3d met = AimedApproach.Turned(onTheWay?.TiltAt(body.BodyName)?.Rotate(meeting.Inertial) ?? meeting.Inertial, turn);
            return StationOrbitMatch.TryNearestPoint(station, met, out double at, out _, out _)
                ? ForLaunch(offsetSeconds, turnedSeconds, ut - StationOrbitMatch.PassUTNearest(station, at, ut), onTheWay,
                    notBeforeUT) : null;
        }

        /// <summary>How often a launch was looked up on the station's orbit (tests).</summary>
        internal int PassesLookedUp { get; private set; }

        private double TurnOf(double turnedSeconds)
            => body.Rotates ? 2.0 * Math.PI * (turnedSeconds / body.RotationPeriod % 1.0) : 0.0;

        internal AimedApproach ForLaunch(
            double offsetSeconds, double turnedSeconds, double leftoverSeconds, IAimedLaunch onTheWay = null,
            double notBeforeUT = double.NegativeInfinity)
        {
            if (double.IsNaN(offsetSeconds) || double.IsNaN(turnedSeconds) || double.IsNaN(leftoverSeconds))
                return null;
            long key = BitConverter.DoubleToInt64Bits(offsetSeconds);
            if (!launches.TryGetValue(key, out AimedApproach launch) || launch.Leftover != leftoverSeconds || launch.NotBeforeUT != notBeforeUT)
            {
                if (launches.Count >= LaunchesKept)
                    launches.Clear();
                launch = new AimedApproach(this, offsetSeconds, TurnOf(turnedSeconds), leftoverSeconds,
                    onTheWay?.TiltAt(body.BodyName)) { NotBeforeUT = notBeforeUT };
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
            /// <summary>The ship keeps its own path up to here.</summary>
            internal double NotBeforeUT;
            internal List<OrbitSegment> Aimed;
            public bool OnTime { get; private set; }
            private double fromUT;
            // Until when the ship slides over to the station from fromUT on; not a number when a coast brings it there.
            private double slidesUntilUT = double.NaN;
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

            internal bool IsFor(double turnNow, double notBeforeUT) => turn == turnNow && NotBeforeUT == notBeforeUT;

            internal static Vector3d Turned(Vector3d v, double angle)
            {
                double c = Math.Cos(angle), s = Math.Sin(angle);
                return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
            }

            private Vector3d Tilted(Vector3d v) => tilt?.Rotate(v) ?? v;

            // How far the station stands from its recorded place when the ship is drawn at recorded time ut,
            // about the unturned planet.
            private Vector3d Shift(double ut) => StationNow(ut) - StationThen(ut);

            private Vector3d StationNow(double ut) => Turned(owner.station.GetPositionAtUT(passUT + (ut - owner.meeting.UT)), -turn);

            private Vector3d StationThen(double ut) => Tilted(owner.stationThen.GetPositionAtUT(ut) + owner.thenOffset);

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
                // At a dock back at the station the launch is timed by, the clock takes up nothing.
                LoopStationApproachPlan plan = owner.plan;
                double lead = plan.MeetingUT - plan.RampStartUT;
                double taken = lead > 0.0 && (plan.IsLaterDock || !plan.ReadsItsOwnTurn)
                    ? LoopStationAnchor.ClampLeftoverToRate(Leftover, lead, out _) : 0.0;
                if (double.IsNaN(taken))
                    taken = 0.0;
                if (taken != 0.0 && SolveFor(pass + Leftover - taken))
                    return;
                if (TrySlide())
                    OnTime = taken == 0.0;
            }

            // Keeps the ship on its own path and moves that over to the station before the dock.
            private bool TrySlide()
            {
                LoopStationApproachPlan plan = owner.plan;
                double until = plan.HandOverEndUT > plan.MeetingUT ? plan.HandOverEndUT : plan.MeetingUT;
                double from = SlideStartUT(gap, plan.DockUT, until, Math.Max(owner.ownPathUT, NotBeforeUT));
                if (!(plan.MeetingUT - from >= ShortestCoastSeconds))
                    return false;
                fromUT = from;
                slidesUntilUT = until;
                List<OrbitSegment> arcs = SlideArcs(
                    owner.orbits, fromUT, plan.DockUT, owner.body.BodyName, owner.body.GravParameter,
                    (place, ut) => Moved(Tilted(place), ut));
                if (arcs == null)
                    return false;
                Aimed = arcs;
                cost = SlideSpeed(gap, until - from);
                return true;
            }

            // A place of the ship's own path at recorded time ut, moved with the station or as far as the ship has slid.
            private Vector3d Moved(Vector3d place, double ut)
                => double.IsNaN(slidesUntilUT) ? place + Shift(ut)
                    : SlidOver(place, StationThen(ut), StationNow(ut), Eased((ut - fromUT) / (slidesUntilUT - fromUT)));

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
                Aimed = Aim(
                    owner.coasts, Shift, Tilted, owner.body.GravParameter, owner.mostMetersPerSecond, owner.lowestRadius,
                    owner.body.BodyName, out fromUT, out cost, NotBeforeUT);
                return Aimed != null;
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
                place = Moved(recorded, ut);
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

            public OrbitSegment? OrbitLeftOn(string recordingId, double waitUT) => null;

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

                public OrbitSegment? OrbitLeftOn(string recordingId, double waitUT) => null;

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
                        : !double.IsNaN(slidesUntilUT)
                        ? $"no coast reaches it, slides over from ut={fromUT.ToString("F1", ic)} to {slidesUntilUT.ToString("F1", ic)}, " +
                            $"{cost.ToString("F1", ic)}m/s at most, " + (OnTime ? "on time" : $"{Leftover.ToString("F1", ic)}s left to the approach")
                        : $"aimed from ut={fromUT.ToString("F1", ic)} in {Aimed.Count.ToString(ic)} coast(s), " +
                            $"{cost.ToString("F1", ic)}m/s, " +
                            (OnTime ? "on time" : $"{Leftover.ToString("F1", ic)}s left to the approach")), 60.0);
            }
        }
    }
}
