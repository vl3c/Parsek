using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The way down after a wait in a stretched or tilted orbit, made to begin where the ship is.
    //
    // A ship waits in its last orbit until the place its way down began is back under it, within 2% of that
    // place's distance (LandingWait). A turn about the body's pole then puts the way down over its ground, but
    // it cannot turn the tilt or the stretch of the orbit along, so the recorded way down begins up to 14 km
    // beside the ship. The first coast of the way down takes that up: it starts where the ship comes from and
    // ends where it was recorded to end, so the air, the last burns and the landing are flown on their
    // recorded places. Coasting paths may be made anew (owner, 2026-12-24 11:11); a burn between the wait and
    // that coast keeps its shape and moves along with the ship. Where the coast was recorded as samples and
    // not as an orbit, the step is spread over them up to the air. Launches and times stay as they are.
    //
    // Frame: the stored element frame, about the UNTURNED body as the way down is flown: whoever draws it
    // turns it with the rest of the recorded path. Pure.

    /// <summary>One wait before a landing and the way down after it, as each launch flies them.</summary>
    internal sealed class WayDownCoast : IWayDown
    {
        /// <summary>A step no larger than this is not seen, and the recorded path is flown.</summary>
        internal const double SmallestGapMeters = 1.0;

        /// <summary>A step larger than any wait allows (<see cref="LandingWait.MaxGapShare"/>) is another fault, which
        /// no coast may hide.</summary>
        private const double MaxGapShare = 1.25 * LandingWait.MaxGapShare;

        private const double ShortestSeconds = 30.0;
        private const double SameInstantSeconds = 1e-3;
        private const int PathSamples = 48;
        private const int LaunchesKept = 16;

        private readonly BodyRotation body;
        private readonly TwoBodyOrbit last;
        private readonly HashSet<string> rows;
        private readonly List<Recording> pieces;
        private readonly double airRadius;
        // Without an orbit of its own the way down is a stretch of samples, up to endUT.
        private readonly ShipCoast? coast;
        private readonly double endUT;
        private readonly double lowestRadius;
        private readonly double mostMetersPerSecond;
        private readonly Dictionary<long, WayDown> launches = new Dictionary<long, WayDown>();

        public double WaitUT { get; }
        public double EndUT => endUT;
        public string RecordingId { get; }
        public string BodyName => body.BodyName;

        private WayDownCoast(
            in BodyRotation body, in TwoBodyOrbit last, double waitUT, string recordingId, HashSet<string> rows, List<Recording> pieces,
            double airRadius, ShipCoast? coast, double endUT, double lowestRadius,
            double mostMetersPerSecond)
        {
            this.mostMetersPerSecond = mostMetersPerSecond;
            this.body = body;
            this.last = last;
            this.rows = rows;
            this.pieces = pieces;
            this.airRadius = airRadius;
            this.coast = coast;
            this.endUT = endUT;
            this.lowestRadius = lowestRadius;
            WaitUT = waitUT;
            RecordingId = recordingId;
        }

        /// <summary>
        /// The way down of <paramref name="ship"/> after its wait at <paramref name="waitUT"/> over
        /// <paramref name="body"/>, whose air ends at <paramref name="airRadius"/> (0: it has none); null with
        /// <paramref name="reason"/> when it has no stretch that can take up a step. <paramref name="flown"/>: the
        /// recordings the launches draw; <paramref name="splits"/> and <paramref name="all"/>: where the ships of the
        /// flight part, and every recording of it. Pure.
        /// </summary>
        internal static WayDownCoast TryBuild(
            double waitUT, uint ship, in BodyRotation body, double airRadius, IReadOnlyList<Recording> flown,
            IReadOnlyList<BranchPoint> splits, IEnumerable<Recording> all, out string reason, SpeedLimits limits = default)
        {
            if (!TrajectoryMath.BoundaryFrame.IsUsable(body) || !body.Rotates)
                return Refuse("the body is not known", out reason);
            var rows = new HashSet<string>(StringComparer.Ordinal);
            var pieces = new List<Recording>();
            var segments = new List<OrbitSegment>();
            var sections = new List<TrackSection>();
            OrbitSegment? before = null;
            string first = null;
            double firstUT = double.PositiveInfinity;
            foreach (Recording rec in flown)
            {
                if (rec == null || rec.VesselPersistentId != ship || rec.IsDebris || !(rec.EndUT >= waitUT))
                    continue;
                foreach (OrbitSegment s in rec.OrbitSegments ?? new List<OrbitSegment>())
                {
                    if (s.startUT < waitUT && s.endUT >= waitUT - SameInstantSeconds && s.endUT <= waitUT + SameInstantSeconds
                        && string.Equals(s.bodyName, body.BodyName, StringComparison.Ordinal))
                        before = s;
                    else if (s.endUT > waitUT + SameInstantSeconds)
                        segments.Add(s);
                }
                if (!(rec.EndUT > waitUT + SameInstantSeconds))
                    continue;
                rows.Add(rec.RecordingId);
                pieces.Add(rec);
                if (rec.StartUT < firstUT)
                {
                    firstUT = rec.StartUT;
                    first = rec.RecordingId;
                }
                foreach (TrackSection s in rec.TrackSections ?? new List<TrackSection>())
                    if (s.endUT > waitUT + SameInstantSeconds)
                        sections.Add(s);
            }
            if (before == null || rows.Count == 0
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(before.Value, body.GravParameter, out TwoBodyOrbit last))
                return Refuse("the ship does not go on from its last orbit", out reason);

            double alone = FliesAloneUntil(waitUT, rows, sections, splits, all);
            double low = LowFromUT(sections);
            ShipCoast? found = null;
            foreach (ShipCoast c in ShipCoast.ReadCoasts(
                         segments, body.BodyName, body.GravParameter, waitUT, Math.Min(alone, low)))
            {
                ShipCoast above = c;
                above.EndUT = AboveTheAirUntil(c, airRadius);
                if (above.EndUT - above.StartUT < ShortestSeconds)
                    continue;
                found = above;
                break;
            }
            // An orbit before the coast is drawn where it was recorded, so the ship would step onto it and off it again.
            if (found != null && segments.Exists(s => s.startUT < found.Value.StartUT - SameInstantSeconds))
                return Refuse("a short coast between two burns comes before the one that is long enough", out reason);
            double end = found?.EndUT ?? Math.Min(alone, low);
            if (double.IsInfinity(end) || !(end - waitUT >= ShortestSeconds)
                || (found == null && segments.Exists(s => s.startUT < end)))
                return Refuse("no coast between the wait and the ground is long enough", out reason);
            double lowest = found == null ? LowestOf(sections, waitUT, end, body.Radius) : LowestOf(found.Value);
            if (double.IsInfinity(lowest))
                return Refuse("nothing was recorded on the way down", out reason);
            reason = null;
            return new WayDownCoast(body, last, waitUT, first, rows, pieces, airRadius, found, end, lowest, limits.Aiming);
        }

        private static WayDownCoast Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        // The first instant after the wait at which something else is drawn by the ship's recorded place: a vessel it
        // is beside or that is beside it, or a stage that leaves it.
        private static double FliesAloneUntil(
            double waitUT, HashSet<string> rows, List<TrackSection> own, IReadOnlyList<BranchPoint> splits, IEnumerable<Recording> all)
        {
            double until = double.PositiveInfinity;
            foreach (TrackSection s in own)
                if (s.referenceFrame == ReferenceFrame.Relative)
                    until = Math.Min(until, Math.Max(waitUT, s.startUT));
            foreach (BranchPoint b in splits ?? new BranchPoint[0])
                if (b.UT > waitUT + SameInstantSeconds && b.ParentRecordingIds != null && b.ParentRecordingIds.Exists(rows.Contains))
                    until = Math.Min(until, b.UT);
            if (all != null)
                foreach (Recording other in all)
                    foreach (TrackSection s in other?.TrackSections ?? new List<TrackSection>())
                        if (s.referenceFrame == ReferenceFrame.Relative && s.endUT > waitUT + SameInstantSeconds
                            && s.anchorRecordingId != null && rows.Contains(s.anchorRecordingId))
                            until = Math.Min(until, Math.Max(waitUT, s.startUT));
            return until;
        }

        // Where the ship was in the air, near the ground or on it for the first time.
        private static double LowFromUT(List<TrackSection> sections)
        {
            double from = double.PositiveInfinity;
            foreach (TrackSection s in sections)
                if (s.environment != SegmentEnvironment.ExoPropulsive && s.environment != SegmentEnvironment.ExoBallistic)
                    from = Math.Min(from, s.startUT);
            return from;
        }

        private static double AboveTheAirUntil(in ShipCoast coast, double airRadius)
        {
            double above = coast.StartUT, step = (coast.EndUT - coast.StartUT) / PathSamples;
            for (int k = 0; k <= PathSamples; k++)
            {
                double ut = coast.StartUT + k * step;
                if (coast.Last.GetPositionAtUT(ut).magnitude >= airRadius)
                {
                    above = ut;
                    continue;
                }
                double inside = ut;
                for (int i = 0; i < 40; i++)
                {
                    double middle = 0.5 * (above + inside);
                    if (coast.Last.GetPositionAtUT(middle).magnitude >= airRadius)
                        above = middle;
                    else
                        inside = middle;
                }
                return above;
            }
            return coast.EndUT;
        }

        private static double LowestOf(in ShipCoast coast)
        {
            double lowest = double.PositiveInfinity;
            for (int k = 0; k <= PathSamples; k++)
                lowest = Math.Min(lowest, coast.Last.GetPositionAtUT(
                    coast.StartUT + (coast.EndUT - coast.StartUT) * k / PathSamples).magnitude);
            return lowest;
        }

        private static double LowestOf(List<TrackSection> sections, double fromUT, double toUT, double bodyRadius)
        {
            double lowest = double.PositiveInfinity;
            foreach (TrackSection s in sections)
                foreach (TrajectoryPoint p in s.frames ?? new List<TrajectoryPoint>())
                    if (p.ut >= fromUT && p.ut <= toUT)
                        lowest = Math.Min(lowest, bodyRadius + p.altitude);
            return lowest;
        }

        // ------------------------------------------------------------------ one launch

        /// <summary>True when a launch that waits for <paramref name="waitSeconds"/>, its path turned by what the body turns in
        /// <paramref name="turnedSeconds"/> from then on, comes onto its recorded path without a step. Pure.</summary>
        internal bool Joins(double waitSeconds, double turnedSeconds) => new WayDown(this, 0.0, waitSeconds, turnedSeconds, null).Joins;

        /// <inheritdoc/>
        public IAimedLaunch ForLaunch(double offsetSeconds, double waitSeconds, double turnedSeconds, IAimedLaunch onTheWay)
        {
            if (!(waitSeconds > 0.0) || double.IsInfinity(waitSeconds) || double.IsNaN(offsetSeconds) || double.IsNaN(turnedSeconds))
                return onTheWay;
            long key = BitConverter.DoubleToInt64Bits(offsetSeconds);
            if (!launches.TryGetValue(key, out WayDown launch) || !launch.Is(waitSeconds, turnedSeconds, onTheWay))
            {
                if (launches.Count >= LaunchesKept)
                    launches.Clear();
                launch = new WayDown(this, offsetSeconds, waitSeconds, turnedSeconds, onTheWay);
                launches[key] = launch;
                launch.Log();
            }
            return launch.IsMoved ? launch : onTheWay;
        }

        /// <summary>What a launch is aimed by before its way down; <paramref name="aim"/> itself for one without.</summary>
        internal static IAimedLaunch OnTheWay(IAimedLaunch aim) => aim is WayDown down ? down.First : aim;

        /// <summary>
        /// How a sample of recorded time <paramref name="ut"/> is moved by the way down of a launch, before the turn of the
        /// launch: from the orbit the ship waited in as it was recorded (<paramref name="then"/>) to the same orbit as the ship
        /// comes from it now (<paramref name="now"/>). False for one that stays, or that lies on the coast, which the orbits of the
        /// launch have. <paramref name="isSpread"/>: it is moved by less and less of that up to the air. Pure.
        /// </summary>
        internal static bool TryTellMove(IAimedLaunch aim, string recordingId, double ut, out OrbitSegment now, out OrbitSegment then, out bool isSpread)
        {
            now = then = default(OrbitSegment);
            isSpread = false;
            return aim is WayDown down && down.TryTellMove(recordingId, ut, out now, out then, out isSpread);
        }

        private sealed class WayDown : IAimedLaunch
        {
            private sealed class Drawn
            {
                internal List<OrbitSegment> Recorded, Segments, Coasts;
                internal IPlaybackTrajectory Inner, Trajectory;
                internal readonly UnrecordedCoastBridgeCache Bridges = new UnrecordedCoastBridgeCache();
            }

            private readonly WayDownCoast owner;
            private readonly double offset, wait, turned;
            private readonly IAimedLaunch first;
            private readonly TwoBodyOrbit ship;
            private readonly OrbitSegment? aimed;
            private readonly TwoBodyOrbit aimedOrbit;
            private readonly Vector3d step, stepRate;
            private readonly double gap;
            private readonly double cost = double.NaN;
            private readonly Dictionary<string, Drawn> drawn = new Dictionary<string, Drawn>(StringComparer.Ordinal);

            internal bool IsMoved { get; }

            internal bool Joins => IsMoved || gap <= SmallestGapMeters;

            internal IAimedLaunch First => first;

            internal bool TryTellMove(string recordingId, double ut, out OrbitSegment now, out OrbitSegment then, out bool isSpread)
            {
                now = then = default(OrbitSegment);
                isSpread = owner.coast == null;
                if (!IsMoved || recordingId == null || !owner.rows.Contains(recordingId) || !(ut >= owner.WaitUT) || !(ut < (aimed?.startUT ?? owner.endUT)))
                    return false;
                now = BallisticExtrapolator.CreateSegmentStoredFrame(ship, owner.BodyName, owner.WaitUT, owner.EndUT);
                then = BallisticExtrapolator.CreateSegmentStoredFrame(owner.last, owner.BodyName, owner.WaitUT, owner.EndUT);
                return true;
            }

            internal WayDown(WayDownCoast owner, double offset, double wait, double turned, IAimedLaunch first)
            {
                this.owner = owner;
                this.offset = offset;
                this.wait = wait;
                this.turned = turned;
                this.first = first;
                double angle = -2.0 * Math.PI * (turned / owner.body.RotationPeriod % 1.0);
                owner.last.GetStateAtUT(owner.WaitUT + wait, out Vector3d p, out Vector3d v);
                owner.last.GetStateAtUT(owner.WaitUT, out Vector3d was, out Vector3d wasRate);
                p = Turn(p, angle);
                v = Turn(v, angle);
                step = p - was;
                stepRate = v - wasRate;
                gap = step.magnitude;
                // A flight turned into a station's own orbit is not on the orbit the wait was read from.
                if (!(gap > SmallestGapMeters) || !(gap <= MaxGapShare * was.magnitude) || first?.TiltAt(owner.BodyName) != null
                    || !TwoBodyOrbit.TryCreate(p, v, owner.body.GravParameter, owner.WaitUT, out ship))
                    return;
                if (owner.coast == null)
                {
                    cost = FastestOfTheSpread();
                    IsMoved = cost <= owner.mostMetersPerSecond;
                    return;
                }
                ShipCoast coast = AimedBefore(owner.coast.Value);
                Shift(coast.StartUT, out Vector3d off, out Vector3d offRate);
                coast.First.GetStateAtUT(coast.StartUT, out Vector3d p0, out Vector3d v0);
                coast.Last.GetStateAtUT(coast.EndUT, out Vector3d p1, out Vector3d v1);
                p0 += off;
                v0 += offRate;
                if (!ShipCoast.TryAim(
                        p0, v0, coast.StartUT, p1, coast.EndUT, owner.body.GravParameter, owner.mostMetersPerSecond, out aimedOrbit))
                    return;
                aimedOrbit.GetStateAtUT(coast.StartUT, out _, out Vector3d from);
                aimedOrbit.GetStateAtUT(coast.EndUT, out _, out Vector3d to);
                cost = (from - v0).magnitude + (to - v1).magnitude;
                aimed = BallisticExtrapolator.CreateSegmentStoredFrame(aimedOrbit, owner.BodyName, coast.StartUT, coast.EndUT);
                IsMoved = cost <= owner.mostMetersPerSecond && StaysUp(coast);
            }

            // The coast as the launch flies it without this: to where its station is now, when that is what it leads to.
            private ShipCoast AimedBefore(ShipCoast coast)
            {
                if (first == null)
                    return coast;
                foreach (Recording rec in owner.pieces)
                    if (first.TryGetAimedSegments(rec.RecordingId, rec.OrbitSegments, offset, out List<OrbitSegment> now, out _))
                        foreach (OrbitSegment s in now)
                        {
                            bool begins = Covers(s, coast.StartUT + SameInstantSeconds), ends = Covers(s, coast.EndUT - SameInstantSeconds);
                            if ((begins || ends) && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, owner.body.GravParameter, out TwoBodyOrbit orbit))
                            {
                                coast.First = begins ? orbit : coast.First;
                                coast.Last = ends ? orbit : coast.Last;
                            }
                        }
                return coast;
            }

            private bool Covers(in OrbitSegment s, double ut)
                => s.startUT <= ut && ut <= s.endUT && string.Equals(s.bodyName, owner.BodyName, StringComparison.Ordinal);

            internal bool Is(double waitSeconds, double turnedSeconds, IAimedLaunch onTheWay)
                => wait == waitSeconds && turned == turnedSeconds && ReferenceEquals(first, onTheWay);

            private static Vector3d Turn(Vector3d v, double angle)
            {
                double c = Math.Cos(angle), s = Math.Sin(angle);
                return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
            }

            // How far the ship is beside its recorded path at a recorded instant before its coast.
            private void Shift(double ut, out Vector3d off, out Vector3d rate)
            {
                if (owner.coast == null)
                {
                    // The step and its rate at the wait, neither at the end.
                    double length = owner.endUT - owner.WaitUT, u = Math.Max(0.0, Math.Min(1.0, (ut - owner.WaitUT) / length));
                    off = step * ((1.0 + 2.0 * u) * (1.0 - u) * (1.0 - u)) + stepRate * (length * u * (1.0 - u) * (1.0 - u));
                    rate = step * (-6.0 * u * (1.0 - u) / length) + stepRate * ((1.0 - u) * (1.0 - 3.0 * u));
                    return;
                }
                ship.GetStateAtUT(ut, out Vector3d p, out Vector3d v);
                owner.last.GetStateAtUT(ut, out Vector3d q, out Vector3d w);
                off = p - q;
                rate = v - w;
            }

            private double FastestOfTheSpread()
            {
                double fastest = 0.0;
                for (int k = 0; k <= PathSamples; k++)
                {
                    Shift(owner.WaitUT + (owner.endUT - owner.WaitUT) * k / PathSamples, out _, out Vector3d rate);
                    fastest = Math.Max(fastest, rate.magnitude);
                }
                return fastest;
            }

            // No lower than the recorded coast went, whatever ground is under it.
            private bool StaysUp(in ShipCoast coast)
            {
                for (int k = 0; k <= PathSamples; k++)
                    if (aimedOrbit.GetPositionAtUT(coast.StartUT + (coast.EndUT - coast.StartUT) * k / PathSamples).magnitude
                        < Math.Max(owner.lowestRadius, owner.airRadius) - 100.0)
                        return false;
                return true;
            }

            private bool TryPlace(double ut, Vector3d recorded, out Vector3d place)
            {
                place = recorded;
                if (!(ut >= owner.WaitUT) || !(ut < owner.endUT))
                    return false;
                if (aimed.HasValue && ut >= aimed.Value.startUT)
                {
                    place = aimedOrbit.GetPositionAtUT(ut);
                    return true;
                }
                Shift(ut, out Vector3d off, out _);
                place = recorded + off;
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
                    if (!(p.ut >= owner.WaitUT) || !(p.ut < owner.endUT) || !string.Equals(p.bodyName, body.BodyName, StringComparison.Ordinal)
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
                    if (s.endUT <= owner.WaitUT + SameInstantSeconds || s.startUT >= owner.endUT || s.referenceFrame == ReferenceFrame.Relative)
                        continue;
                    s.frames = Place(s.frames, null) ?? s.frames;
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && Coasts(s.checkpoints) is List<OrbitSegment> coasts)
                        s = s.WithLaunchOrbits(AimedCoast.Replace(s.checkpoints, coasts, s.startUT, s.endUT));
                    result = result ?? new List<TrackSection>(recorded);
                    result[i] = s;
                }
                return result;
            }

            // The aimed coast where these orbits have the recorded one; null where they have none of it.
            private List<OrbitSegment> Coasts(List<OrbitSegment> recorded)
            {
                if (!aimed.HasValue || recorded == null)
                    return null;
                double from = double.PositiveInfinity, to = double.NegativeInfinity;
                foreach (OrbitSegment s in recorded)
                    if (s.endUT > aimed.Value.startUT && s.startUT < aimed.Value.endUT
                        && string.Equals(s.bodyName, owner.BodyName, StringComparison.Ordinal))
                    {
                        from = Math.Min(from, Math.Max(s.startUT, aimed.Value.startUT));
                        to = Math.Max(to, Math.Min(s.endUT, aimed.Value.endUT));
                    }
                if (!(to > from))
                    return null;
                OrbitSegment part = aimed.Value;
                part.startUT = from;
                part.endUT = to;
                return new List<OrbitSegment> { part };
            }

            private Drawn Of(string recordingId)
            {
                if (recordingId == null || !owner.rows.Contains(recordingId))
                    return null;
                if (!drawn.TryGetValue(recordingId, out Drawn one))
                    drawn[recordingId] = one = new Drawn();
                return one;
            }

            public bool TryGetAimedSegments(
                string recordingId, List<OrbitSegment> recorded, double offsetSeconds,
                out List<OrbitSegment> segmentsNow, out List<OrbitSegment> coastsNow)
            {
                Drawn one = Of(recordingId);
                if (one?.Segments != null && (ReferenceEquals(one.Recorded, recorded) || ReferenceEquals(one.Segments, recorded)))
                {
                    segmentsNow = one.Segments;
                    coastsNow = one.Coasts;
                    return true;
                }
                segmentsNow = coastsNow = null;
                bool before = first != null && first.TryGetAimedSegments(recordingId, recorded, offsetSeconds, out segmentsNow, out coastsNow);
                List<OrbitSegment> flown = before ? segmentsNow : recorded, own = one == null ? null : Coasts(flown);
                if (own == null)
                    return before;
                one.Recorded = recorded;
                one.Segments = segmentsNow = AimedCoast.Replace(flown, own, own[0].startUT, own[0].endUT);
                if (before && coastsNow != null)
                    own.InsertRange(0, coastsNow);
                one.Coasts = coastsNow = own;
                return true;
            }

            public IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, double offsetSeconds)
            {
                IPlaybackTrajectory flown = first?.AimedTrajectory(recorded, offsetSeconds) ?? recorded;
                Drawn one = recorded == null ? null : Of(recorded.RecordingId);
                if (one == null)
                    return flown;
                if (!ReferenceEquals(one.Inner, flown))
                {
                    one.Inner = flown;
                    var before = flown as Reaim.ReaimedPieceTrajectory;
                    one.Trajectory = new Reaim.ReaimedPieceTrajectory(flown, new Reaim.OrbitArrivalTurn.TurnedPieceSurface
                    {
                        Segments = TryGetAimedSegments(
                            recorded.RecordingId, recorded.OrbitSegments, offsetSeconds, out List<OrbitSegment> now, out _) ? now : null,
                        Sections = Place(flown.TrackSections),
                        Points = Place(flown.Points, flown.TrackSections),
                    }, 0.0, new TurnedBodies { Tilts = Reaim.ReaimedPieceTrajectory.TurnedConicBodiesOf(flown).Tilts })
                    { CoastBridges = before?.CoastBridges, LeftOn = LeftOn(before) };
                }
                return one.Trajectory;
            }

            // Those of the ways down before it, and its own.
            private List<OrbitSegment> LeftOn(Reaim.ReaimedPieceTrajectory before)
            {
                var leftOn = new List<OrbitSegment> { BallisticExtrapolator.CreateSegmentStoredFrame(ship, owner.BodyName, owner.WaitUT, owner.EndUT) };
                if (before?.LeftOn != null)
                    leftOn.InsertRange(0, before.LeftOn);
                return leftOn;
            }

            public Recording DrawnRecording(Recording recorded, double offsetSeconds)
            {
                if (recorded == null || recorded.ViewPathKey != 0)
                    return recorded;
                Recording before = first?.DrawnRecording(recorded, offsetSeconds) ?? recorded;
                Drawn one = Of(recorded.RecordingId);
                if (one == null)
                    return before;
                IPlaybackTrajectory now = AimedTrajectory(recorded, offsetSeconds);
                return recorded.CreateReadViewWithPath(
                    now.Points, now.OrbitSegments, now.TrackSections, one.Bridges,
                    (BitConverter.DoubleToInt64Bits(offset) * 31L ^ BitConverter.DoubleToInt64Bits(wait)) * 31L ^ before.ViewPathKey | 1L,
                    OrbitAcrossShortHole.LeftOnOf(now));
            }

            public TrajectoryMath.AxisTurn? TiltAt(string bodyName) => first?.TiltAt(bodyName);

            public OrbitSegment? OrbitLeftOn(string recordingId, double waitUT)
                => LoopPathTurn.IsAt(waitUT, owner.WaitUT) && recordingId != null && owner.rows.Contains(recordingId)
                    ? BallisticExtrapolator.CreateSegmentStoredFrame(ship, owner.BodyName, owner.WaitUT, owner.EndUT) : first?.OrbitLeftOn(recordingId, waitUT);

            internal void Log()
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.InfoRateLimited("MissionPeriodicity",
                    "waydown|" + owner.RecordingId + "|" + offset.ToString("F0", ic),
                    $"way down after the wait: rec={owner.RecordingId} body={owner.BodyName} launched {offset.ToString("F1", ic)}s after " +
                    $"the recorded flight, waited {wait.ToString("F1", ic)}s, {gap.ToString("F0", ic)}m beside its recorded place: " +
                    (!IsMoved ? gap > SmallestGapMeters
                            ? "no coast takes that up (" + cost.ToString("F1", ic) + "m/s), flown as recorded" : "flown as recorded"
                        : (owner.coast != null ? "taken up by the coast " + owner.coast.Value.StartUT.ToString("F1", ic) + ".."
                            : "spread over the samples until ") + owner.endUT.ToString("F1", ic) + ", " + cost.ToString("F1", ic) + "m/s"), 60.0);
            }
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "wait=" + WaitUT.ToString("F2", ic) + " rec=" + RecordingId + " body=" + BodyName
                + (coast != null ? " coast=" + coast.Value.StartUT.ToString("F1", ic) + ".." : " samples until ") + endUT.ToString("F1", ic);
        }
    }
}
