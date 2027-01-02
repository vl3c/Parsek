using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The way of one ship from the path it was drawn on to the one it is drawn on since its station was moved: from where it
    /// was at that moment it goes over bit by bit, round the body and at the height between the two, and is on the new path
    /// before anything else happens to it. No launch, dock or payment changes.
    ///
    /// Frame: that of the list of orbits the launch flies on the map without this. Another list of the same launch may be
    /// turned against it, and is told by its own orbit at the moment the ship begins to go over. Pure.
    /// </summary>
    internal sealed class PathCrossOver : LaunchPathChange
    {
        /// <summary>A step no camera sees on a map or beside the ship.</summary>
        internal const double SmallestMeters = 5.0;
        /// <summary>With less time than this left on the same orbit the ship is on its new path at once.</summary>
        internal const double ShortestSeconds = 10.0;
        // The flight scene, the map and a read between two frames have the ship a moment apart: up to here before the moment it
        // begins at it is as far over as then.
        private const double ReadApartSeconds = 5.0;

        internal struct Ask
        {
            /// <summary>The orbits the launch flies without this, and the body the ship goes round.</summary>
            internal List<OrbitSegment> Orbits;
            internal BodyRotation Body;
            /// <summary>The recorded times between which the ship goes over.</summary>
            internal double FromUT, UntilUT;
            /// <summary>Where the new path has the ship, and where it was drawn, at <see cref="FromUT"/> in the frame of
            /// <see cref="Orbits"/>.</summary>
            internal Vector3d Now, Drawn;
            /// <summary>Its recorded time stands on the way over, for the ship to fly on along this orbit: how far ahead of that time
            /// it is at <see cref="FromUT"/> and at <see cref="UntilUT"/>, where this orbit ends. It then goes over on one coast. Zero
            /// for neither.</summary>
            internal double LeadSeconds, EndLeadSeconds;
            /// <summary>Its recorded time stands here for whole laps of the orbit it also flies on by. It keeps beside its new path
            /// until then, on an orbit of the same length, or the end of the wait would find it elsewhere, and goes over after.
            /// Zero for no such wait.</summary>
            internal double StandsAtUT;
        }

        private readonly Ask ask;
        // What the save has: the ask itself, or the one from before a wait of whole laps.
        private Ask asked;
        private readonly Vector3d axis;
        private readonly double degrees, stretch;
        // An orbit of the list around FromUT, by which other lists are told, and its state at ToldUT.
        private readonly double startUT, toldUT;
        private readonly Vector3d toldPlace, toldSpeed;
        private List<OrbitSegment> arcs;

        /// <summary>The recorded times its path is another one between.</summary>
        internal double StartUT => startUT;
        internal double UntilUT => ask.UntilUT;
        internal double GapMeters => (ask.Drawn - ask.Now).magnitude;

        private PathCrossOver(in Ask ask, double startUT, double toldUT, Vector3d toldPlace, Vector3d toldSpeed)
        {
            this.ask = asked = ask;
            this.startUT = startUT;
            this.toldUT = toldUT;
            this.toldPlace = toldPlace;
            this.toldSpeed = toldSpeed;
            Vector3d a = Vector3d.Cross(ask.Now, ask.Drawn);
            degrees = Math.Atan2(a.magnitude, Vector3d.Dot(ask.Now, ask.Drawn)) * (180.0 / Math.PI);
            axis = a.magnitude > 0.0 ? a.normalized : new Vector3d(0.0, 0.0, 1.0);
            stretch = ask.Drawn.magnitude / ask.Now.magnitude - 1.0;
        }

        /// <summary>The way over, or null with <paramref name="reason"/>.</summary>
        internal static PathCrossOver TryMake(in Ask ask, out string reason)
        {
            reason = "too little time is left on this orbit";
            if (!(ask.UntilUT + ask.EndLeadSeconds - ask.FromUT - ask.LeadSeconds >= ShortestSeconds))
                return null;
            reason = "it flies no orbit";
            if (!TryNearestOrbit(ask.Orbits, ask.Body.BodyName, ask.FromUT, out OrbitSegment segment, out double at)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, ask.Body.GravParameter, out TwoBodyOrbit orbit))
            {
                if (ask.EndLeadSeconds > 0.0 || (ask.Orbits?.Count ?? 0) > 0)
                    return null;
                reason = null;
                return new PathCrossOver(ask, ask.FromUT, double.NaN, default(Vector3d), default(Vector3d)) { arcs = new List<OrbitSegment>() };
            }
            orbit.GetStateAtUT(at, out Vector3d place, out Vector3d speed);
            // Never into what it flew before this orbit.
            double startUT = Math.Max(ask.FromUT - ReadApartSeconds, Math.Min(ask.FromUT, segment.startUT));
            if (ask.EndLeadSeconds > 0.0)
                return OnOneCoast(ask, segment, orbit, at, place, speed, out reason);
            if (ask.StandsAtUT > 0.0)
                return AfterWholeLaps(ask, segment, orbit, at, place, speed, out reason);
            var over = new PathCrossOver(ask, startUT, at, place, speed);
            var sorted = new List<OrbitSegment>(ask.Orbits);
            sorted.SortCounted((x, y) => x.startUT.CompareTo(y.startUT));
            over.arcs = StationApproachCoast.SlideArcs(
                sorted, ask.FromUT, ask.UntilUT, ask.Body.BodyName, ask.Body.GravParameter, over.Moved);
            // An arc is on the path at its ends alone, so the moment the ship begins is one.
            if (over.arcs != null && startUT < ask.FromUT)
            {
                List<OrbitSegment> before = StationApproachCoast.SlideArcs(
                    sorted, startUT, ask.FromUT, ask.Body.BodyName, ask.Body.GravParameter, over.Moved, count: 1);
                over.arcs = before == null ? null : before.Concat(over.arcs).ToList();
            }
            reason = over.arcs == null ? "no arcs between its places" : null;
            return over.arcs == null ? null : over;
        }

        // The ship is read off the orbit at its recorded time, as far ahead as it waits by then, so one orbit serves all of it. The
        // line shows that orbit from its start on.
        private static PathCrossOver OnOneCoast(
            in Ask ask, in OrbitSegment segment, in TwoBodyOrbit orbit, double toldUT, Vector3d toldPlace, Vector3d toldSpeed, out string reason)
        {
            reason = "no coast joins its places";
            double fromUT = ask.FromUT + ask.LeadSeconds, untilUT = ask.UntilUT + ask.EndLeadSeconds;
            orbit.GetStateAtUT(fromUT, out _, out Vector3d speed);
            if (!ShipCoast.TryAim(ask.Drawn, speed, fromUT, orbit.GetPositionAtUT(untilUT), untilUT, ask.Body.GravParameter,
                    StationApproachCoast.SlideArcMetersPerSecond, out TwoBodyOrbit coast))
                return null;
            reason = null;
            return new PathCrossOver(ask, Math.Min(segment.startUT, ask.FromUT), toldUT, toldPlace, toldSpeed)
            {
                arcs = new List<OrbitSegment>
                {
                    BallisticExtrapolator.CreateSegmentStoredFrame(coast, ask.Body.BodyName, Math.Min(segment.startUT, ask.FromUT), ask.UntilUT),
                },
            };
        }

        // A share of the distance to the middle of the body.
        private const double MostAsideShare = 0.1;
        // An orbit as long as the ship's own, from a place above or below it, comes lower somewhere: by this share of its lowest height.
        private const double MostLowerShare = 0.1;
        // The recorded time stands at the very instant, so the orbit it waits on ends a moment after it.
        private const double PastTheStandSeconds = 2e-6;

        /// <summary>An orbit as long as <paramref name="orbit"/>, that of <paramref name="segment"/>, from <paramref name="aside"/> on at <paramref name="ut"/>. False where that comes lower by more than
        /// <paramref name="mostLowerShare"/> of the lowest height. Pure.</summary>
        internal static bool TryOrbitAside(
            in OrbitSegment segment, in TwoBodyOrbit orbit, double ut, Vector3d aside, in BodyRotation body, double mostLowerShare, out TwoBodyOrbit beside)
        {
            beside = default(TwoBodyOrbit);
            orbit.GetStateAtUT(ut, out Vector3d now, out Vector3d speed);
            double squared = body.GravParameter * (2.0 / aside.magnitude - 1.0 / segment.semiMajorAxis);
            if (!(segment.semiMajorAxis > 0.0) || !(squared > 0.0) || !TwoBodyOrbit.TryCreate(
                    aside, TrajectoryMath.AxisTurn.Shortest(now, aside).Rotate(speed).normalized * Math.Sqrt(squared),
                    body.GravParameter, ut, out beside))
                return false;
            double lowest = segment.semiMajorAxis * (1.0 - segment.eccentricity);
            return beside.SemiMajorAxis * (1.0 - beside.Eccentricity) >= lowest - mostLowerShare * Math.Max(0.0, lowest - body.Radius);
        }

        private static PathCrossOver AfterWholeLaps(
            in Ask ask, in OrbitSegment segment, in TwoBodyOrbit orbit, double toldUT, Vector3d toldPlace, Vector3d toldSpeed, out string reason)
        {
            reason = "it cannot wait beside its new path";
            double onUT = ask.FromUT + ask.LeadSeconds, standsUT = ask.StandsAtUT + PastTheStandSeconds, mu = ask.Body.GravParameter;
            if (!(ask.UntilUT - standsUT >= ShortestSeconds)
                || !((ask.Drawn - orbit.GetPositionAtUT(onUT)).magnitude <= MostAsideShare * ask.Drawn.magnitude)
                || !TryOrbitAside(segment, orbit, onUT, ask.Drawn, ask.Body, MostLowerShare, out TwoBodyOrbit beside))
                return null;
            OrbitSegment waitsOn = BallisticExtrapolator.CreateSegmentStoredFrame(beside, ask.Body.BodyName, Math.Min(segment.startUT, ask.FromUT), standsUT);
            var after = new Ask
            {
                Orbits = ask.Orbits, Body = ask.Body, FromUT = standsUT, UntilUT = ask.UntilUT,
                Now = orbit.GetPositionAtUT(standsUT), Drawn = beside.GetPositionAtUT(standsUT),
            };
            var over = new PathCrossOver(after, waitsOn.startUT, toldUT, toldPlace, toldSpeed) { asked = ask };
            var sorted = new List<OrbitSegment>(ask.Orbits);
            sorted.SortCounted((x, y) => x.startUT.CompareTo(y.startUT));
            List<OrbitSegment> arcs = StationApproachCoast.SlideArcs(sorted, standsUT, ask.UntilUT, ask.Body.BodyName, mu, over.Moved);
            reason = arcs == null ? "no arcs between its places" : null;
            if (arcs == null)
                return null;
            arcs.Insert(0, waitsOn);
            over.arcs = arcs;
            return over;
        }

        protected override bool MovesSamplesAlone => arcs.Count == 0;

        internal void SaveInto(ConfigNode node)
        {
            var ic = CultureInfo.InvariantCulture;
            void Vector(string key, Vector3d v) => node.AddValue(key, string.Join(",", v.x.ToString("R", ic), v.y.ToString("R", ic), v.z.ToString("R", ic)));
            Ask ask = asked;
            node.AddValue("body", ask.Body.BodyName);
            node.AddValue("fromUT", ask.FromUT.ToString("R", ic));
            node.AddValue("untilUT", ask.UntilUT.ToString("R", ic));
            Vector("now", ask.Now);
            Vector("drawn", ask.Drawn);
            if (ask.EndLeadSeconds > 0.0 || ask.StandsAtUT > 0.0)
            {
                node.AddValue("lead", ask.LeadSeconds.ToString("R", ic));
                node.AddValue("endLead", ask.EndLeadSeconds.ToString("R", ic));
                node.AddValue("standsAtUT", ask.StandsAtUT.ToString("R", ic));
            }
            node.AddValue("toldUT", toldUT.ToString("R", ic));
            Vector("toldPlace", toldPlace);
            Vector("toldSpeed", toldSpeed);
        }

        /// <summary>The way over that <see cref="SaveInto"/> wrote, on <paramref name="orbits"/>, those the launch flies by now; null
        /// with <paramref name="reason"/> where they are other ones.</summary>
        internal static PathCrossOver TryLoad(ConfigNode node, List<OrbitSegment> orbits, in BodyRotation body, out string reason)
        {
            var ic = CultureInfo.InvariantCulture;
            bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, ic, out value);
            bool Vector(string key, out Vector3d v)
            {
                v = default;
                string[] at = (node.GetValue(key) ?? "").Split(',');
                return at.Length == 3 && Number(at[0], out v.x) && Number(at[1], out v.y) && Number(at[2], out v.z);
            }
            reason = "it cannot be read";
            if (!Number(node.GetValue("fromUT"), out double fromUT) || !Number(node.GetValue("untilUT"), out double untilUT)
                || !Number(node.GetValue("toldUT"), out double toldUT) || double.IsNaN(fromUT + untilUT) || !Vector("now", out Vector3d now) || !Vector("drawn", out Vector3d drawn)
                || !Vector("toldPlace", out Vector3d toldPlace) || !Vector("toldSpeed", out Vector3d toldSpeed))
                return null;
            reason = "it flies another orbit";
            TrajectoryMath.AxisTurn turn = NoTurn;
            if (double.IsNaN(toldUT) ? (orbits?.Count ?? 0) > 0 : !TryTurnOf(orbits, body, toldUT, toldPlace, toldSpeed, out turn))
                return null;
            Number(node.GetValue("lead"), out double lead);
            Number(node.GetValue("endLead"), out double endLead);
            Number(node.GetValue("standsAtUT"), out double standsAtUT);
            return TryMake(new Ask
            {
                Orbits = orbits, Body = body, FromUT = fromUT, UntilUT = untilUT, Now = turn.Rotate(now), Drawn = turn.Rotate(drawn),
                LeadSeconds = lead, EndLeadSeconds = endLead, StandsAtUT = standsAtUT,
            }, out reason);
        }

        /// <summary>The orbit round <paramref name="bodyName"/> at <paramref name="ut"/>, or the one that ended or begins nearest
        /// to it, and the time on it. Pure.</summary>
        internal static bool TryNearestOrbit(List<OrbitSegment> orbits, string bodyName, double ut, out OrbitSegment nearest, out double at)
        {
            nearest = default(OrbitSegment);
            at = double.NaN;
            for (int i = 0; orbits != null && i < orbits.Count; i++)
            {
                if (bodyName != null && !string.Equals(orbits[i].bodyName, bodyName, StringComparison.Ordinal))
                    continue;
                double on = Math.Max(orbits[i].startUT, Math.Min(orbits[i].endUT, ut));
                if (Math.Abs(on - ut) >= Math.Abs(at - ut))
                    continue;
                nearest = orbits[i];
                at = on;
            }
            return !double.IsNaN(at);
        }

        // A place of the new path at recorded time ut, as far over from the old one as the ship is then.
        private Vector3d Moved(Vector3d place, double ut)
        {
            double left = 1.0 - StationApproachCoast.Eased((ut - ask.FromUT) / (ask.UntilUT - ask.FromUT));
            return TrajectoryMath.AxisTurn.About(axis, degrees * left).Rotate(place) * (1.0 + stretch * left);
        }

        private bool TryTurnOf(List<OrbitSegment> drawn, out TrajectoryMath.AxisTurn turn)
        {
            turn = NoTurn;
            return ReferenceEquals(drawn, ask.Orbits) || MovesSamplesAlone || TryTurnOf(drawn, ask.Body, toldUT, toldPlace, toldSpeed, out turn);
        }

        // The turn that takes the orbit told by its state at toldUT onto the one `drawn` has then; false where that is another orbit.
        internal static bool TryTurnOf(
            List<OrbitSegment> drawn, in BodyRotation body, double toldUT, Vector3d toldPlace, Vector3d toldSpeed, out TrajectoryMath.AxisTurn turn)
        {
            turn = NoTurn;
            if (!TryNearestOrbit(drawn, body.BodyName, toldUT, out OrbitSegment segment, out double at) || Math.Abs(at - toldUT) > 1.0
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, body.GravParameter, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(toldUT, out Vector3d place, out Vector3d speed);
            if (StationLeaveCoast.Mismatch(toldPlace, toldSpeed, place, speed) >= 1.0)
                return false;
            if (!StationLeaveCoast.IsSamePlace(toldPlace, toldSpeed, place, speed))
                turn = TrajectoryMath.AxisTurn.Onto(toldPlace, toldSpeed, place, speed);
            return true;
        }

        private List<OrbitSegment> Turned(TrajectoryMath.AxisTurn turn) => arcs.ConvertAll(arc => turn.Turn(arc));

        protected override List<OrbitSegment> Changed(List<OrbitSegment> drawn)
            => arcs.Count > 0 && TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn)
                ? AimedCoast.Replace(drawn, Turned(turn), startUT, ask.UntilUT) : null;

        protected override List<OrbitSegment> OwnCoasts(List<OrbitSegment> drawn) => arcs;

        /// <summary>The recorded times at which the ship comes to another orbit on its way over. Pure.</summary>
        internal IEnumerable<double> Changes()
            => new[] { startUT, asked.StandsAtUT > 0.0 ? asked.StandsAtUT : ask.FromUT, ask.UntilUT }.Concat(arcs.SelectMany(a => new[] { a.startUT, a.endUT }));

        /// <summary>The orbit the ship is on at recorded time <paramref name="ut"/> of its way over, in the frame of
        /// <paramref name="drawn"/>, the orbits of the launch without this. Null for another time, or on none. Pure.</summary>
        internal OrbitSegment? OrbitAt(List<OrbitSegment> drawn, double ut)
        {
            int i = ut >= startUT && ut <= ask.UntilUT ? arcs.FindLastIndex(a => ut >= a.startUT && ut <= a.endUT) : -1;
            return i >= 0 && TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn) ? turn.Turn(arcs[i]) : (OrbitSegment?)null;
        }

        protected override long PathKey
        {
            get
            {
                unchecked
                {
                    long key = BitConverter.DoubleToInt64Bits(ask.FromUT) * 1000003L ^ BitConverter.DoubleToInt64Bits(degrees);
                    key = key * 1000003L ^ BitConverter.DoubleToInt64Bits(asked.FromUT + asked.LeadSeconds);
                    return key * 1000003L ^ BitConverter.DoubleToInt64Bits(ask.UntilUT + ask.EndLeadSeconds + stretch);
                }
            }
        }

        protected override void Place(
            List<TrackSection> flown, List<TrajectoryPoint> flat, List<OrbitSegment> orbits,
            out List<TrackSection> sections, out List<TrajectoryPoint> points)
        {
            sections = null;
            points = null;
            if (!TryTurnOf(orbits, out TrajectoryMath.AxisTurn turn))
                return;
            List<OrbitSegment> own = Turned(turn);
            // The ship is on its orbit while its recorded time stands: no sample draws it.
            bool movesSamples = !(ask.EndLeadSeconds > 0.0);
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrackSection s = flown[i];
                if (s.endUT < startUT || s.startUT > ask.UntilUT)
                    continue;
                if (movesSamples && s.referenceFrame == ReferenceFrame.Relative)
                    s.bodyFixedFrames = Place(s.bodyFixedFrames, null, turn) ?? s.bodyFixedFrames;
                else if (s.referenceFrame != ReferenceFrame.Relative)
                {
                    if (movesSamples)
                        s.frames = Place(s.frames, null, turn) ?? s.frames;
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.checkpoints != null)
                        s.checkpoints = AimedCoast.Replace(s.checkpoints, own, s.startUT, s.endUT);
                }
                sections = sections ?? new List<TrackSection>(flown);
                sections[i] = s;
            }
            points = movesSamples ? Place(flat, flown, turn) : null;
        }

        private List<TrajectoryPoint> Place(
            List<TrajectoryPoint> flown, List<TrackSection> flatSections, in TrajectoryMath.AxisTurn turn)
        {
            List<TrajectoryPoint> result = null;
            TrajectoryMath.AxisTurn back = turn.Inverse();
            // Before a wait of whole laps only its orbit is another one.
            double fromUT = Math.Max(startUT, asked.StandsAtUT);
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrajectoryPoint p = flown[i];
                // The ship is drawn between two samples: the last one before it begins to go over is moved with it.
                bool isLastBefore = p.ut < fromUT && i + 1 < flown.Count && flown[i + 1].ut > fromUT;
                // A flat sample can hold metres beside the anchor, not a place.
                if (!(p.ut >= fromUT || isLastBefore) || !(p.ut <= ask.UntilUT)
                    || !string.Equals(p.bodyName, ask.Body.BodyName, StringComparison.Ordinal)
                    || FlatPointFrameDispatch.Classify(flatSections, p, out _) != FlatPointFrame.BodyFixed
                    || !TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        turn.Rotate(Moved(back.Rotate(StationLeaveCoast.Lift(p, ask.Body)), p.ut)), ask.Body, p.ut,
                        out double lat, out double lon, out double alt))
                    continue;
                p.latitude = lat;
                p.longitude = lon;
                p.altitude = alt;
                result = result ?? new List<TrajectoryPoint>(flown);
                result[i] = p;
            }
            return result;
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            double takes = ask.UntilUT + ask.EndLeadSeconds - ask.FromUT - ask.LeadSeconds;
            string wait = asked.StandsAtUT > 0.0 ? $"after its wait at {asked.StandsAtUT.ToString("F1", ic)} " : "";
            return $"{wait}gap={GapMeters.ToString("F0", ic)}m, goes over in {takes.ToString("F0", ic)}s round {ask.Body.BodyName}, "
                + $"{StationApproachCoast.SlideSpeed(GapMeters, takes).ToString("F1", ic)}m/s at most";
        }
    }
}
