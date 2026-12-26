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

        /// <summary>How many times its limit the dearest burn on such a path is, or the sharpest corner, to choose the least
        /// of several that are over it.</summary>
        internal double OverTheLimit(double pathDeg)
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

        public bool MissesTheStation(double pathDeg) => false;

        public abstract string Describe(double pathDeg);

        /// <summary>Every coast on a path turned by <paramref name="pathDeg"/>, in the order of
        /// <see cref="Bends"/>; null when one leads nowhere.</summary>
        protected abstract MoonBend.Aim[] AimsAt(double pathDeg);

        /// <summary>
        /// The orbits <paramref name="turned"/> of recording <paramref name="recordingId"/>, already turned by
        /// <paramref name="pathDeg"/>, with its coasts to and from the moon aimed again; or the list itself.
        /// </summary>
        public List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double pathDeg)
        {
            List<OrbitSegment> coasts = CoastsOf(recordingId, pathDeg)?.Coasts;
            return turned == null || coasts == null ? turned
                : AimedCoast.Replace(turned, coasts.ConvertAll(c => ReaimSegmentAssembler.RotateLanForParkRephase(c, pathDeg)),
                    double.NegativeInfinity, double.PositiveInfinity);
        }

        /// <summary>The recording as it is before that turn, its samples on those coasts moved onto them; or
        /// itself.</summary>
        public IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg)
        {
            Surface surface = recorded == null ? null : CoastsOf(recorded.RecordingId, pathDeg);
            if (surface?.Coasts == null)
                return recorded;
            if (!ReferenceEquals(surface.Recorded, recorded))
            {
                surface.Recorded = recorded;
                surface.Aimed = new ReaimedPieceTrajectory(recorded, new OrbitArrivalTurn.TurnedPieceSurface
                {
                    Segments = AimedCoast.Replace(
                        recorded.OrbitSegments, surface.Coasts, double.NegativeInfinity, double.PositiveInfinity),
                    Sections = AimedCoast.Replace(recorded.TrackSections, surface.Coasts, Planet),
                    Points = AimedCoast.Replace(recorded.Points, surface.Coasts, Planet),
                }, 0.0, default(TurnedBodies));
            }
            return surface.Aimed;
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
            }
            return surfaces[key] = surface;
        }
    }
}
