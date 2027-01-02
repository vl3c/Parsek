using System;
using System.Collections.Generic;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    /// <summary>
    /// The coasts to and from the moons of a flight round the Sun's target, aimed again on a path turned by some
    /// angle, and what each recording draws of them: the part that is the same for one moon
    /// (<see cref="MoonArrivalAim"/>) and for several (<see cref="MoonsArrivalAim"/>). Degrees about the planet's axis
    /// from the recorded flight. Pure.
    /// </summary>
    internal abstract class MoonArrivalCoasts : IMoonWindowAim
    {
        protected const int AnswersKept = 128;

        protected readonly BodyRotation Planet;
        protected readonly MoonBends Bends;
        private readonly Dictionary<Turned, Surface> surfaces = new Dictionary<Turned, Surface>();

        // One recording on one turned path. Looked up for every drawn ghost on every frame, so it hashes itself:
        // a KeyValuePair would be boxed each time.
        private readonly struct Turned : IEquatable<Turned>
        {
            private readonly string recordingId;
            private readonly double pathDeg;

            internal Turned(string recordingId, double pathDeg)
            {
                this.recordingId = recordingId;
                this.pathDeg = pathDeg;
            }

            public bool Equals(Turned other)
                => pathDeg.Equals(other.pathDeg) && string.Equals(recordingId, other.recordingId, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is Turned other && Equals(other);

            public override int GetHashCode() => unchecked(recordingId.GetHashCode() * 397 ^ pathDeg.GetHashCode());
        }

        private sealed class Surface
        {
            internal List<OrbitSegment> Coasts;
            internal IPlaybackTrajectory Recorded, Aimed;
            // Of a ship let go on another one's coast: that coast.
            internal MoonBends.Rider Rider;
            internal MoonBend.Aim CarrierAim;
        }

        protected MoonArrivalCoasts(in BodyRotation planet, MoonBends bends)
        {
            Planet = planet;
            Bends = bends;
        }

        public abstract IReadOnlyList<double> OnlyTurns { get; }

        public virtual bool Meets(double pathDeg) => Reaches(pathDeg);

        public virtual bool Reaches(double pathDeg) => AimsAt(pathDeg) != null;

        public double SharpestEdgeStep(double pathDeg)
        {
            MoonBend.Aim[] aimed = AimsAt(pathDeg);
            if (aimed == null)
                return double.PositiveInfinity;
            double sharpest = 0.0;
            foreach (MoonBend.Aim a in aimed)
                sharpest = Math.Max(sharpest, a.EdgeStep);
            return sharpest;
        }

        public double OverTheLimit(double pathDeg)
        {
            double over = 0.0;
            foreach (MoonBend.Aim a in AimsAt(pathDeg) ?? new[] { new MoonBend.Aim { BurnMetersPerSecond = double.PositiveInfinity } })
                over = Math.Max(over, Math.Max(a.BurnMetersPerSecond / Bends.Limit.BurnMetersPerSecond, a.EdgeStep / Bends.Limit.EdgeStep));
            return over;
        }

        public abstract TurnedBodies BodiesAt(string planet, double pathDeg);

        // Nothing waits on the way: the path turns by one angle up to the moon.
        public double WayOnExtraDegrees(double pathDeg, out double fromUT)
        {
            fromUT = double.NaN;
            return 0.0;
        }

        /// <summary>How many degrees further than <paramref name="pathDeg"/> the path is turned at a recorded instant, where the
        /// ship waits docked on the way (<see cref="IMoonWaysOn"/>).</summary>
        protected virtual double FurtherAt(double pathDeg, double recordedUT) => 0.0;

        /// <summary>A coast as the path turned by <paramref name="deg"/> has it.</summary>
        protected virtual OrbitSegment TurnedWithThePath(OrbitSegment coast, double deg) => ReaimSegmentAssembler.RotateLanForParkRephase(coast, deg);

        public bool MissesTheStation(double pathDeg) => false;

        public abstract string Describe(double pathDeg);

        /// <summary>Every coast on a path turned by <paramref name="pathDeg"/>, in the order of
        /// <see cref="Bends"/>; null when one leads nowhere.</summary>
        protected abstract MoonBend.Aim[] AimsAt(double pathDeg);

        /// <summary>The coast of the ship that the one on coast <paramref name="bend"/> was let go by, out of those already aimed;
        /// null for every other one.</summary>
        protected MoonBend.Aim? CarrierOf(int bend, MoonBend.Aim[] aimed)
            => Bends.All[bend].Carrier == null ? (MoonBend.Aim?)null : aimed[Bends.IndexOf(Bends.All[bend].Carrier)];

        /// <summary>
        /// The orbits <paramref name="turned"/> of recording <paramref name="recordingId"/>, already turned by
        /// <paramref name="pathDeg"/>, with its coasts to and from the moon aimed again; or the list itself.
        /// </summary>
        public virtual List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double pathDeg)
        {
            List<OrbitSegment> coasts = CoastsOf(recordingId, pathDeg)?.Coasts;
            return turned == null || coasts == null ? turned
                : AimedCoast.Replace(turned, coasts.ConvertAll(c => TurnedWithThePath(c, pathDeg + FurtherAt(pathDeg, c.startUT))),
                    double.NegativeInfinity, double.PositiveInfinity);
        }

        // The map does not read its samples beside the ship that let it go: there it is on its own coast from the parting on, metres off.
        private static OrbitSegment FromTheParting(OrbitSegment coast, MoonBends.Rider rider)
        {
            if (rider?.Coast != null && Math.Abs(coast.startUT - rider.FromUT) <= TrajectoryMath.EdgeHoleSeconds)
                coast.startUT = rider.PartsUT;
            return coast;
        }

        /// <summary>The recording as it is before that turn, its samples on those coasts moved onto them; or
        /// itself.</summary>
        public virtual IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg)
        {
            Surface surface = recorded == null ? null : CoastsOf(recorded.RecordingId, pathDeg);
            if (surface?.Coasts == null)
                return recorded;
            if (!ReferenceEquals(surface.Recorded, recorded))
            {
                surface.Recorded = recorded;
                List<TrackSection> sections = AimedCoast.Replace(recorded.TrackSections, surface.Coasts, Planet);
                List<TrajectoryPoint> points = AimedCoast.Replace(recorded.Points, surface.Coasts, Planet);
                if (surface.Rider != null)
                {
                    points = surface.Rider.BesideTheCarrier(points ?? recorded.Points, recorded.TrackSections, surface.CarrierAim, Planet);
                    sections = surface.Rider.BesideTheCarrier(sections ?? recorded.TrackSections, surface.CarrierAim, Planet);
                }
                surface.Aimed = new ReaimedPieceTrajectory(recorded, new OrbitArrivalTurn.TurnedPieceSurface
                {
                    Segments = AimedCoast.Replace(recorded.OrbitSegments, surface.Coasts.ConvertAll(c => FromTheParting(c, surface.Rider)),
                        double.NegativeInfinity, double.PositiveInfinity),
                    Sections = sections,
                    Points = points,
                }, 0.0, default(TurnedBodies));
            }
            return surface.Aimed;
        }

        /// <summary>
        /// How a sample <see cref="TrajectoryOf"/> hands out for recorded time <paramref name="ut"/> got to its place, before the
        /// turn. On a coast: <paramref name="coast"/>. Beside the ship that let it go: moved as that ship is, from the orbit it was
        /// recorded on (<paramref name="then"/>) to the one it is on now (<paramref name="now"/>), up to
        /// <paramref name="untilUT"/>; neither where that ship was on no orbit then. False for one that stays where it was recorded.
        /// </summary>
        /// <param name="besideAShip">The sample is of a section recorded beside another ship.</param>
        internal bool TryTellMove(string recordingId, double pathDeg, double ut, bool besideAShip,
            out OrbitSegment? coast, out OrbitSegment? now, out OrbitSegment? then, out double untilUT)
        {
            coast = now = then = null;
            untilUT = double.NaN;
            Surface surface = CoastsOf(recordingId, pathDeg);
            if (surface?.Coasts == null)
                return false;
            if (surface.Rider != null && surface.Rider.IsBefore(ut, besideAShip) && ut <= surface.Rider.On.EndUT)
            {
                untilUT = surface.Rider.FromUT;
                if (surface.Rider.TryTellCarrier(surface.CarrierAim, ut, Planet, out OrbitSegment flies, out OrbitSegment was))
                {
                    now = flies;
                    then = was;
                }
                return true;
            }
            foreach (OrbitSegment c in surface.Coasts)
                if (!besideAShip && ut >= c.startUT - TrajectoryMath.EdgeHoleSeconds && ut <= c.endUT + TrajectoryMath.EdgeHoleSeconds)
                    coast = c;
            return coast.HasValue;
        }

        // Null for a recording that draws none of them; no coasts when this window flies the recorded ones.
        private Surface CoastsOf(string recordingId, double pathDeg)
        {
            if (recordingId == null || pathDeg == 0.0 || !Bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn))
                return null;
            var key = new Turned(recordingId, pathDeg);
            if (surfaces.TryGetValue(key, out Surface surface))
                return surface;
            if (surfaces.Count >= AnswersKept)
                surfaces.Clear();
            surface = new Surface();
            MoonBend.Aim[] aimed = AimsAt(pathDeg);
            if (aimed != null)
            {
                var coasts = new List<OrbitSegment>();
                foreach (int b in drawn.Bends)
                    if (Bends.All[b].TryWriteSegment(aimed[b], Planet.BodyName, out OrbitSegment coast))
                    {
                        coast.startUT = Math.Max(coast.startUT, drawn.StartUT);
                        coast.endUT = Math.Min(coast.endUT, drawn.EndUT);
                        coasts.Add(coast);
                    }
                if (coasts.Count == drawn.Bends.Count)
                    surface.Coasts = coasts;
                if (drawn.Rider != null)
                {
                    surface.Rider = drawn.Rider;
                    surface.CarrierAim = aimed[Bends.IndexOf(drawn.Rider.On)];
                }
            }
            return surfaces[key] = surface;
        }
    }
}
