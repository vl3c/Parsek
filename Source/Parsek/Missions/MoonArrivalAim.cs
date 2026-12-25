using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The moon a flight round the Sun ends at, when its orbit is so stretched or tilted that turning the
    /// recorded arrival does not lead to it (Ike, Bop, Pol, Gilly). The arrival is turned by one angle (the
    /// path's) while the moon goes on by another (the clock's): the moon stands over the turned path when it
    /// has come round as far as the path has turned, which its uneven way round makes a little more or less
    /// than its share of the lap. What is left, its height over the path and its distance, the ship makes up
    /// with one small burn on the way there and one on the way back (<see cref="MoonBends"/>).
    /// <para>All angles are degrees about the planet's axis from the recorded flight. Plain numbers in the
    /// stored element frame; nothing here names a body. Pure but for its log lines.</para>
    /// </summary>
    internal sealed class MoonArrivalAim : IMoonAim
    {
        /// <summary>What the part of the flight at the moon turns by.</summary>
        internal enum MoonPart
        {
            /// <summary>By as much as the path.</summary>
            TurnsWithPath,
            /// <summary>With the ground of a moon that keeps one side to its planet: by the moon's own way
            /// round.</summary>
            TurnsWithGround,
            /// <summary>Not at all: the station it meets keeps its orbit among the stars.</summary>
            StaysWithStation,
        }

        // The path into the moon's space then turns against the part inside it. A right angle, and where no turn of the
        // path has that, 120 degrees: the ship is then drawn across a part of the moon's space, which is far less than
        // a jump at the planet's edge. As shares of its speed there.
        private static readonly double StationEdgeStep = Math.Sqrt(2.0), WidestStationEdgeStep = Math.Sqrt(3.0);

        private const double TwoPi = 2.0 * Math.PI, Degree = Math.PI / 180.0;
        // Nearer to the axis than this the moon has no side of the planet it stands on.
        private const double OverThePolesDeg = 5.0;
        private const int AnswersKept = 128;

        private readonly TwoBodyOrbit moon;
        private readonly double eccentricity, cosInclination, argumentOfPeriapsis, recordedMean, recordedRound;
        private readonly int direction;
        private readonly BodyRotation planet;
        private readonly MoonPart part;
        private readonly MoonBends bends;
        private readonly Dictionary<Turned, MoonBend.Aim[]> aims = new Dictionary<Turned, MoonBend.Aim[]>();
        private readonly Dictionary<Turned, Surface> surfaces = new Dictionary<Turned, Surface>();

        internal string MoonName { get; }
        internal double LapSeconds => moon.Period;

        /// <summary>How fast the moon goes round where it is nearest its planet, as a share of its mean rate.</summary>
        internal double FastestShareOfItsRate => (1.0 + eccentricity) * (1.0 + eccentricity) / Math.Pow(1.0 - eccentricity * eccentricity, 1.5);

        /// <summary>1 where the moon goes round with the planet's spin axis, -1 against it.</summary>
        internal int Direction => direction;

        /// <summary>When the ships meet the moon on a path (the shift of the window's arrival, the turn of the path; how
        /// much later than recorded), where something else has a say in it too
        /// (<see cref="MoonOfAMoonArrivalAim"/>). Null: when the moon stands over the path.</summary>
        internal Func<double, double, double> MetLaterBy { private get; set; }

        // One recording (null for all of them) on one turned path, met so much later. Looked up for every drawn ghost on every frame, so it hashes itself:
        // a KeyValuePair would be boxed each time.
        private readonly struct Turned : IEquatable<Turned>
        {
            private readonly string recordingId;
            private readonly double laterSeconds, pathDeg;

            internal Turned(string recordingId, double laterSeconds, double pathDeg)
            {
                this.recordingId = recordingId;
                this.laterSeconds = laterSeconds;
                this.pathDeg = pathDeg;
            }

            public bool Equals(Turned other)
                => pathDeg.Equals(other.pathDeg) && laterSeconds.Equals(other.laterSeconds)
                    && string.Equals(recordingId, other.recordingId, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is Turned other && Equals(other);

            public override int GetHashCode() => unchecked(
                ((recordingId?.GetHashCode() ?? 0) * 397 ^ pathDeg.GetHashCode()) * 397 ^ laterSeconds.GetHashCode());
        }

        private sealed class Surface
        {
            internal List<OrbitSegment> Coasts;
            internal IPlaybackTrajectory Recorded, Aimed;
        }

        private MoonArrivalAim(
            string moonName, in TwoBodyOrbit moon, in OrbitSegment elements, in BodyRotation planet, MoonPart part,
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, double moonGravParameter, double moonReachMeters,
            out string reason)
        {
            MoonName = moonName;
            this.moon = moon;
            this.planet = planet;
            this.part = part;
            eccentricity = elements.eccentricity;
            cosInclination = Math.Abs(Math.Cos(elements.inclination * Degree));
            direction = Math.Cos(elements.inclination * Degree) < 0.0 ? -1 : 1;
            argumentOfPeriapsis = elements.argumentOfPeriapsis * Degree;
            recordedMean = elements.meanAnomalyAtEpoch + TwoPi * ((trip.CrossingUTs[0] - elements.epoch) / moon.Period % 1.0);
            recordedRound = RoundAt(recordedMean);
            bends = MoonBends.TryRead(trip, pieces, planet.GravParameter,
                name => string.Equals(name, moonName, StringComparison.Ordinal) ? moonGravParameter : double.NaN,
                moonReachMeters,
                new MoonBends.Limits(
                    MoonBends.BurnLimitFor(elements.inclination, TwoPi * elements.semiMajorAxis / moon.Period),
                    part == MoonPart.StaysWithStation ? StationEdgeStep : MoonBends.MaxEdgeStep),
                PlaceOnLap, out reason, ways: new MoonBends.Ways { MoonPartStays = part == MoonPart.StaysWithStation });
        }

        /// <summary>
        /// The aim at the moon on <paramref name="moonOrbit"/> for the flight whose ships pass its edge as
        /// <paramref name="trip"/> says, or null with <paramref name="reason"/>. <paramref name="pieces"/> is
        /// every recording drawn after the arrival. Pure.
        /// </summary>
        internal static MoonArrivalAim TryRead(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, in StationLiveOrbit moonOrbit, in BodyRotation planet,
            double moonGravParameter, double moonReachMeters, MoonPart part, out string reason)
        {
            if (trip.CrossingUTs == null || trip.CrossingUTs.Length == 0)
            {
                reason = "the flight's way to the moon is not known";
                return null;
            }
            if (!moonOrbit.Found || !string.Equals(moonOrbit.Elements.bodyName, planet.BodyName, StringComparison.Ordinal)
                || !(moonOrbit.Elements.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(moonOrbit.Elements, planet.GravParameter, out TwoBodyOrbit moon)
                || !(moon.Period > 0.0))
            {
                reason = "the moon's orbit does not propagate";
                return null;
            }
            if (Math.Abs(moonOrbit.Elements.inclination - 90.0) < OverThePolesDeg)
            {
                reason = "the moon goes round over the planet's poles";
                return null;
            }
            var aim = new MoonArrivalAim(trip.MoonName, moon, moonOrbit.Elements, planet, part, trip, pieces,
                moonGravParameter, moonReachMeters, out reason);
            return aim.bends == null ? null : aim;
        }

        public IEnumerable<double> TellsApart
        {
            get
            {
                yield return (double)part;
                foreach (MoonBend bend in bends.All)
                {
                    yield return bend.CrossingUT;
                    yield return bend.JointUT;
                }
            }
        }

        // ------------------------------------------------------------------ the two angles

        /// <summary>How far the clock lets the moon go on (its share of a lap, in degrees) for it to stand over
        /// a path turned by <paramref name="pathDeg"/>. 0 for 0. Pure.</summary>
        internal double ClockDegrees(double pathDeg)
        {
            if (pathDeg == 0.0 || double.IsNaN(pathDeg) || double.IsInfinity(pathDeg))
                return 0.0;
            double round = recordedRound + direction * pathDeg * Degree;
            double node = round + Near(Math.Atan2(Math.Sin(round), cosInclination * Math.Cos(round)) - round);
            double from = node - argumentOfPeriapsis;
            double ecc = from + Near(2.0 * Math.Atan2(
                Math.Sqrt(1.0 - eccentricity) * Math.Sin(from / 2.0), Math.Sqrt(1.0 + eccentricity) * Math.Cos(from / 2.0)) - from);
            return Near(ecc - eccentricity * Math.Sin(ecc) - recordedMean) / Degree;
        }

        /// <summary>The other way round: the turn of the path that has the moon over it once the clock has let
        /// it go on by <paramref name="clockDeg"/>, in (-180, 180]. Pure.</summary>
        internal double PathDegrees(double clockDeg)
            => clockDeg == 0.0 || double.IsNaN(clockDeg) || double.IsInfinity(clockDeg)
                ? 0.0 : direction * Near(RoundAt(recordedMean + clockDeg * Degree) - recordedRound) / Degree;

        /// <summary>How many degrees further than the path the part at the moon turns: the ground of a moon that
        /// keeps its side has turned as long as the clock ran; every other flight turns along with the path, and
        /// one down to a moon that turns by itself takes a turn its ground has made. At a station the turn is
        /// taken back whole. Pure.</summary>
        internal double MoonExtraDegrees(double pathDeg)
            => part == MoonPart.TurnsWithGround ? Math.IEEERemainder(ClockDegrees(pathDeg) - pathDeg, 360.0)
                : part == MoonPart.StaysWithStation && !double.IsNaN(pathDeg) && !double.IsInfinity(pathDeg) ? -pathDeg : 0.0;

        double IMoonAim.MoonExtraDegrees(double arrivalShiftSeconds, double pathDeg) => MoonExtraDegrees(pathDeg);

        // Nothing waits on the way: the path turns by one angle up to the moon.
        double IMoonAim.WayOnExtraDegrees(double arrivalShiftSeconds, double pathDeg, out double fromUT)
        {
            fromUT = double.NaN;
            return 0.0;
        }

        // How far round the planet's axis the moon stands from its node, counted its own way (radians).
        private double RoundAt(double mean)
        {
            // Newton from a start that converges for every ellipse.
            double m = Near(mean), e = m + 0.85 * eccentricity * Math.Sign(m);
            for (int i = 0; i < 50; i++)
            {
                double step = (e - eccentricity * Math.Sin(e) - m) / (1.0 - eccentricity * Math.Cos(e));
                e -= step;
                if (Math.Abs(step) < 1e-15)
                    break;
            }
            double node = argumentOfPeriapsis + 2.0 * Math.Atan2(
                Math.Sqrt(1.0 + eccentricity) * Math.Sin(e / 2.0), Math.Sqrt(1.0 - eccentricity) * Math.Cos(e / 2.0));
            return Math.Atan2(cosInclination * Math.Sin(node), Math.Cos(node));
        }

        private static double Near(double radians) => Math.IEEERemainder(radians, TwoPi);

        private void PlaceOnLap(
            double crossingUT, double shareOfLap, out Vector3d position, out Vector3d velocity, out double turnRadians)
        {
            moon.GetStateAtUT(crossingUT + shareOfLap * moon.Period, out position, out velocity);
            turnRadians = PathDegrees(shareOfLap * 360.0) * Degree;
        }

        // ------------------------------------------------------------------ the aimed coasts

        /// <summary>Whether every ship can be aimed at the moon on a path turned by
        /// <paramref name="pathDeg"/>, for a burn it may make.</summary>
        public bool Meets(double arrivalShiftSeconds, double pathDeg)
        {
            MoonBend.Aim[] aimed = AimsAt(LaterSeconds(arrivalShiftSeconds, pathDeg), pathDeg);
            return aimed != null && Array.TrueForAll(aimed, a => bends.Limit.Allow(a));
        }

        public bool Reaches(double arrivalShiftSeconds, double pathDeg)
        {
            MoonBend.Aim[] aimed = AimsAt(LaterSeconds(arrivalShiftSeconds, pathDeg), pathDeg);
            return aimed != null && (part != MoonPart.StaysWithStation || Array.TrueForAll(aimed, a => a.EdgeStep <= WidestStationEdgeStep));
        }

        private double LaterSeconds(double arrivalShiftSeconds, double pathDeg)
            => MetLaterBy != null ? MetLaterBy(arrivalShiftSeconds, pathDeg) : ClockDegrees(pathDeg) / 360.0 * moon.Period;

        private MoonBend.Aim[] AimsAt(double later, double pathDeg)
        {
            if (double.IsNaN(pathDeg) || double.IsInfinity(pathDeg) || double.IsNaN(later) || double.IsInfinity(later))
                return null;
            var key = new Turned(null, later, pathDeg);
            if (aims.TryGetValue(key, out MoonBend.Aim[] known))
                return known;
            if (aims.Count >= AnswersKept)
                aims.Clear();
            var found = new MoonBend.Aim[bends.All.Count];
            for (int i = 0; found != null && i < bends.All.Count; i++)
            {
                moon.GetStateAtUT(bends.All[i].CrossingUT + later, out Vector3d position, out Vector3d velocity);
                if (!bends.All[i].TryAim(pathDeg * Degree, (pathDeg + MoonExtraDegrees(pathDeg)) * Degree,
                        position, velocity, out found[i]))
                    found = null;
            }
            return aims[key] = found;
        }

        /// <summary>
        /// The orbits <paramref name="turned"/> of recording <paramref name="recordingId"/>, already turned by
        /// <paramref name="pathDeg"/>, with its coasts to and from the moon aimed again; or the list itself.
        /// </summary>
        public List<OrbitSegment> PutInto(
            List<OrbitSegment> turned, string recordingId, double arrivalShiftSeconds, double pathDeg)
        {
            List<OrbitSegment> coasts = CoastsOf(recordingId, arrivalShiftSeconds, pathDeg)?.Coasts;
            return turned == null || coasts == null ? turned
                : AimedCoast.Replace(turned, coasts.ConvertAll(c => ReaimSegmentAssembler.RotateLanForParkRephase(c, pathDeg)),
                    double.NegativeInfinity, double.PositiveInfinity);
        }

        /// <summary>The recording as it is before that turn, its samples on those coasts moved onto them; or
        /// itself.</summary>
        public IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double arrivalShiftSeconds, double pathDeg)
        {
            Surface surface = recorded == null ? null : CoastsOf(recorded.RecordingId, arrivalShiftSeconds, pathDeg);
            if (surface?.Coasts == null)
                return recorded;
            if (!ReferenceEquals(surface.Recorded, recorded))
            {
                surface.Recorded = recorded;
                surface.Aimed = new ReaimedPieceTrajectory(recorded, new OrbitArrivalTurn.TurnedPieceSurface
                {
                    Segments = AimedCoast.Replace(
                        recorded.OrbitSegments, surface.Coasts, double.NegativeInfinity, double.PositiveInfinity),
                    Sections = AimedCoast.Replace(recorded.TrackSections, surface.Coasts, planet),
                    Points = AimedCoast.Replace(recorded.Points, surface.Coasts, planet),
                }, 0.0, default(TurnedBodies));
            }
            return surface.Aimed;
        }

        // Null for a recording that draws none of them; no coasts when this window flies the recorded ones.
        private Surface CoastsOf(string recordingId, double arrivalShiftSeconds, double pathDeg)
        {
            if (recordingId == null || pathDeg == 0.0 || !bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn))
                return null;
            double later = LaterSeconds(arrivalShiftSeconds, pathDeg);
            var key = new Turned(recordingId, later, pathDeg);
            if (surfaces.TryGetValue(key, out Surface surface))
                return surface;
            if (surfaces.Count >= AnswersKept)
                surfaces.Clear();
            surface = new Surface();
            MoonBend.Aim[] aimed = AimsAt(later, pathDeg);
            if (aimed != null)
            {
                var coasts = new List<OrbitSegment>();
                foreach (int b in drawn.Bends)
                    if (bends.All[b].TryWriteSegment(aimed[b], planet.BodyName, out OrbitSegment coast))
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

        /// <summary>The words that say what a window turned by <paramref name="pathDeg"/> asks of its ships.</summary>
        public string Describe(double arrivalShiftSeconds, double pathDeg)
        {
            var ic = CultureInfo.InvariantCulture;
            double later = LaterSeconds(arrivalShiftSeconds, pathDeg);
            MoonBend.Aim[] aimed = AimsAt(later, pathDeg);
            var parts = new List<string>();
            for (int i = 0; aimed != null && i < aimed.Length; i++)
                parts.Add((bends.All[i].Arrives ? "to" : "from") + " burn=" + aimed[i].BurnMetersPerSecond.ToString("F1", ic)
                    + "m/s edgeStep=" + aimed[i].EdgeStep.ToString("F2", ic));
            return "moon=" + MoonName + " psi=" + pathDeg.ToString("F3", ic) + " clock=" + (later / moon.Period * 360.0).ToString("F3", ic)
                + " partThere=" + part
                + " aimed=[" + string.Join("; ", parts.ToArray()) + "]" + (aimed == null ? " out-of-reach" : "");
        }

        public override string ToString() => MoonName + " aimed=[" + bends + "]";
    }
}
