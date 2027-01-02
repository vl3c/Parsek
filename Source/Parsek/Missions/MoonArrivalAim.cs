using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    internal sealed class MoonArrivalAim : IMoonAim, IWaitedFor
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

        private readonly TwoBodyOrbit moon;
        private readonly double eccentricity, cosInclination, argumentOfPeriapsis, recordedMean, recordedRound;
        private readonly int direction;
        private readonly BodyRotation planet;
        private readonly MoonPart part;
        private readonly Vector3d? stationAxis, pathAxis;
        private readonly MoonBends bends;
        private readonly Dictionary<double, Window> windows = new Dictionary<double, Window>();
        private const int WindowsKept = 64;

        public string MoonName { get; }
        public double LapSeconds => moon.Period;

        /// <summary>How fast the moon goes round where it is nearest its planet, as a share of its mean rate.</summary>
        public double FastestShareOfItsRate => (1.0 + eccentricity) * (1.0 + eccentricity) / Math.Pow(1.0 - eccentricity * eccentricity, 1.5);

        // Some launches would find no moment to leave at from a ship that comes by the moon's path less than once in a lap of it.
        public double LeastLapsGained => FastestShareOfItsRate;
        public double LapsGainedToSettle => 0.0;

        /// <summary>1 where the moon goes round with the planet's spin axis, -1 against it.</summary>
        public int Direction => direction;

        /// <summary>When the ships meet the moon on a path (the shift of the window's arrival, the turn of the path; how
        /// much later than recorded), where something else has a say in it too
        /// (<see cref="MoonOfAMoonArrivalAim"/>). Null: when the moon stands over the path.</summary>
        internal Func<double, double, double> MetLaterBy { private get; set; }

        /// <summary>With <see cref="MetLaterBy"/>: the moon need not stand over the path then, so its ground has turned by what the clock
        /// says, not by what the path does.</summary>
        internal bool GroundTurnsByTheClock { private get; set; }

        private double GroundExtraDegrees(double arrivalShiftSeconds, double pathDeg)
            => !GroundTurnsByTheClock || part != MoonPart.TurnsWithGround ? 0.0
                : Math.IEEERemainder(MetLaterBy(arrivalShiftSeconds, pathDeg) / moon.Period * 360.0 - ClockDegrees(pathDeg), 360.0);

        /// <summary>On a landing that passes a moon with a lap of its own: the turns of a window (by the shift of its arrival)
        /// that have the moon on the path as well as the landing place under it (<see cref="PassedMoonClock.Turns"/>). With
        /// any other turn the path is flown as it is, past where the moon was. Null for every other flight.</summary>
        internal Func<double, IReadOnlyList<double>> PassedWithTurns { get; set; }

        /// <summary>How a landing passes the moon on its way in.</summary>
        internal struct Passing
        {
            /// <summary><see cref="MoonBend.ClearRadius"/>: the path comes down there anyway.</summary>
            public double ClearRadius;
            /// <summary>The path is turned by as much as the planet, which goes round once with the moon: the moon then
            /// stands off by its uneven way round alone.</summary>
            public bool TurnsWithThePlanet;
            /// <summary>What a ship lets go on its way from the moon goes along on the new coast (<see cref="MoonBends.Rider"/>).</summary>
            public bool TakesRiders;
            /// <summary>The ship of a recording, by its id; the one a rider parted from may be recorded from before the arrival on.</summary>
            public Func<string, uint> ShipOf;
        }

        private MoonArrivalAim(
            string moonName, in TwoBodyOrbit moon, in OrbitSegment elements, in BodyRotation planet, MoonPart part,
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, double moonGravParameter, double moonReachMeters,
            double? groundRadius, bool goesOn, Vector3d? stationAxis, Passing? passing, in SpeedLimits limits, Vector3d? pathAxis, bool turnsForItself, out string reason)
        {
            MoonName = moonName;
            this.planet = planet;
            this.moon = moon;
            this.part = part;
            this.stationAxis = stationAxis;
            this.pathAxis = pathAxis;
            eccentricity = elements.eccentricity;
            cosInclination = Math.Abs(Math.Cos(elements.inclination * Degree));
            direction = Math.Cos(elements.inclination * Degree) < 0.0 ? -1 : 1;
            argumentOfPeriapsis = elements.argumentOfPeriapsis * Degree;
            recordedMean = elements.meanAnomalyAtEpoch + TwoPi * ((trip.CrossingUTs[0] - elements.epoch) / moon.Period % 1.0);
            recordedRound = RoundAt(recordedMean);
            bends = MoonBends.TryRead(trip, pieces, planet.GravParameter,
                name => string.Equals(name, moonName, StringComparison.Ordinal) ? moonGravParameter : double.NaN,
                moonReachMeters,
                new MoonBend.Limits(
                    MoonBends.BurnLimitFor(elements.inclination + (pathAxis is Vector3d axis ? Vector3d.Angle(TourAimer.Pole, axis) : 0.0), TwoPi * elements.semiMajorAxis / moon.Period, limits),
                    part == MoonPart.StaysWithStation || turnsForItself ? StationEdgeStep : MoonBend.MaxEdgeStep),
                passing?.TurnsWithThePlanet == true ? PlaceInTheDay : (MoonBends.PlaceOnLap)PlaceOnLap, out reason,
                passing?.ClearRadius ?? double.PositiveInfinity, ways: new MoonBends.Ways { MoonPartStays = part == MoonPart.StaysWithStation, GroundRadius = groundRadius, GoesOn = goesOn,
                    TakesRiders = passing?.TakesRiders == true, RidersComeDown = passing?.TakesRiders == true, ShipOf = passing?.ShipOf, Planet = planet },
                tilt: stationAxis.HasValue ? (later, turn) => TiltAt(turn / Degree) : (Func<double, double, TrajectoryMath.AxisTurn?>)null, lapSeconds: moon.Period);
        }

        /// <summary>
        /// The aim at the moon on <paramref name="moonOrbit"/> for the flight whose ships pass its edge as
        /// <paramref name="trip"/> says, or null with <paramref name="reason"/>. <paramref name="pieces"/> is
        /// every recording drawn after the arrival, <paramref name="groundRadius"/> the planet's <see cref="MoonBend.GroundRadius"/>,
        /// <paramref name="goesOn"/> as <see cref="MoonBends.Ways.GoesOn"/>; with <paramref name="stationAxis"/> the part at the
        /// moon turns by as much as the path, but about that, <paramref name="passing"/> for a landing that only passes it. With
        /// <paramref name="pathAxis"/> the path itself is turned about that, a station's round the planet. <paramref name="turnsForItself"/>:
        /// the part at the moon is turned by an angle of its own (<see cref="MetAt(Func{double, double}, double)"/>), as at a station that keeps its orbit. Pure.
        /// </summary>
        internal static MoonArrivalAim TryRead(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, in StationLiveOrbit moonOrbit, in BodyRotation planet,
            double moonGravParameter, double moonReachMeters, MoonPart part, out string reason, double? groundRadius = null, bool goesOn = false, Vector3d? stationAxis = null, Passing? passing = null,
            SpeedLimits limits = default, Vector3d? pathAxis = null, bool turnsForItself = false)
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
                moonGravParameter, moonReachMeters, groundRadius, goesOn, stationAxis, passing, limits, pathAxis, turnsForItself, out reason);
            return aim.bends == null ? null : aim;
        }

        /// <summary>The aim at <paramref name="moon"/> read from everything the unit draws from the arrival on, for its ships' ways to and
        /// from it; <paramref name="goesOn"/> when the flight goes on past what is drawn. <paramref name="passesWithThePlanet"/> is for a landing that
        /// passes the moon (<see cref="Passing.TurnsWithThePlanet"/>), null for every other flight, <paramref name="takesRiders"/> is
        /// <see cref="Passing.TakesRiders"/>.</summary>
        internal static MoonArrivalAim AimAtTheMoon(
            string planet, string moon, double arrivalUT, MoonPart part,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices,
            IBodyInfo bodies, SpeedLimits limits, out string reason, string moonOfTheMoon = null, bool goesOn = false, Vector3d? stationAxis = null, bool? passesWithThePlanet = null,
            bool takesRiders = false, Vector3d? pathAxis = null, bool turnsForItself = false)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation? planetBody = (bodies as IStationGeometrySource)?.BodyRotationOf(planet);
            if (!(bodies is IMoonOrbitSource orbits) || !planetBody.HasValue)
            {
                reason = "the moons' orbits are not known";
                return null;
            }
            List<MoonTrip.Piece> pieces = MoonTripPieces.DrawnFrom(arrivalUT, memberWindows, committed, riders, memberIndices);
            double? clearRadius = (bodies as ITourBodies)?.Find(planet)?.ClearRadius;
            return TryRead(
                MoonTrip.ReadNear(pieces, planet, moon, moonOfTheMoon: moonOfTheMoon), pieces, orbits.ReadBodyOrbit(moon), planetBody.Value,
                bodies.GravParameter(moon), bodies.SoiRadius(moon), part, out reason, clearRadius, goesOn, stationAxis,
                passesWithThePlanet.HasValue && clearRadius.HasValue
                    ? new Passing { ClearRadius = clearRadius.Value, TurnsWithThePlanet = passesWithThePlanet.Value, TakesRiders = takesRiders,
                        ShipOf = id => committed.FirstOrDefault(r => r?.RecordingId == id)?.VesselPersistentId ?? 0 } : (Passing?)null, limits, pathAxis, turnsForItself);
        }

        // One moon stands over a turned path at the same place of its lap in every window.
        public IMoonWindowAim InWindow(double arrivalShiftSeconds)
        {
            double key = MetLaterBy == null ? 0.0 : arrivalShiftSeconds;
            if (windows.TryGetValue(key, out Window known))
                return known;
            if (windows.Count >= WindowsKept)
                windows.Clear();
            return windows[key] = new Window(this, key);
        }

        /// <summary>The coasts where something else says when the ships pass the moon's edge: a recorded time so many seconds
        /// later. Null: when the moon stands over the path.</summary>
        internal IMoonWindowAim MetAt(Func<double, double> laterAt) => laterAt == null ? InWindow(0.0) : new Window(this, 0.0, laterAt);

        /// <summary>The same with the part at the moon turned by <paramref name="extraDeg"/> more than the path.</summary>
        internal IMoonWindowAim MetAt(Func<double, double> laterAt, double extraDeg) => extraDeg == 0.0 ? MetAt(laterAt) : new Window(this, 0.0, laterAt, extraDeg);

        /// <summary>True when a ship is on an aimed coast at some time between the two.</summary>
        internal bool AimsBetween(double fromUT, double untilUT)
        {
            foreach (MoonBend bend in bends.All)
                if (bend.StartUT < untilUT && bend.EndUT > fromUT)
                    return true;
            return false;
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
        public double ClockDegrees(double pathDeg)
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
        public double PathDegrees(double clockDeg)
            => clockDeg == 0.0 || double.IsNaN(clockDeg) || double.IsInfinity(clockDeg)
                ? 0.0 : direction * Near(RoundAt(recordedMean + clockDeg * Degree) - recordedRound) / Degree;

        /// <summary>How many degrees further than the path the part at the moon turns: the ground of a moon that
        /// keeps its side has turned as long as the clock ran; every other flight turns along with the path, and
        /// one down to a moon that turns by itself takes a turn its ground has made. At a station the turn is
        /// taken back whole. Pure.</summary>
        public double MoonExtraDegrees(double pathDeg)
            => part == MoonPart.TurnsWithGround ? Math.IEEERemainder(ClockDegrees(pathDeg) - pathDeg, 360.0)
                : part == MoonPart.StaysWithStation && !double.IsNaN(pathDeg) && !double.IsInfinity(pathDeg) ? -pathDeg : 0.0;

        // What brings the part at the moon, turned about the pole after it, to where a turn about the station's axis has it.
        private TrajectoryMath.AxisTurn? TiltAt(double partDeg) => FromThePoleTo(stationAxis, partDeg);

        private static TrajectoryMath.AxisTurn? FromThePoleTo(Vector3d? axis, double deg)
            => axis.HasValue ? TrajectoryMath.AxisTurn.About(TourAimer.Pole, -deg)
                .After(TrajectoryMath.AxisTurn.About(axis.Value, deg)) : (TrajectoryMath.AxisTurn?)null;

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

        private void PlaceInTheDay(
            double crossingUT, double shareOfLap, out Vector3d position, out Vector3d velocity, out double turnRadians)
        {
            PlaceOnLap(crossingUT, shareOfLap, out position, out velocity, out _);
            turnRadians = TwoPi * shareOfLap;
        }

        // ------------------------------------------------------------------ the aimed coasts

        public override string ToString() => MoonName + " aimed=[" + bends + "]";

        /// <summary>The coasts of one window, or of every one where they are the same.</summary>
        private sealed class Window : MoonArrivalCoasts
        {
            private readonly MoonArrivalAim owner;
            private readonly double arrivalShiftSeconds;
            private readonly Func<double, double> laterAt;
            private readonly Dictionary<double, MoonBend.Aim[]> aims = new Dictionary<double, MoonBend.Aim[]>();

            private readonly double extraDeg;

            internal Window(MoonArrivalAim owner, double arrivalShiftSeconds, Func<double, double> laterAt = null, double extraDeg = 0.0) : base(owner.planet, owner.bends)
            {
                this.extraDeg = extraDeg;
                this.laterAt = laterAt;
                this.owner = owner;
                this.arrivalShiftSeconds = arrivalShiftSeconds;
            }

            public override IReadOnlyList<double> OnlyTurns => owner.PassedWithTurns?.Invoke(arrivalShiftSeconds);

            public override TurnedBodies BodiesAt(string planet, double pathDeg)
                => new TurnedBodies(planet, owner.MoonName, owner.MoonExtraDegrees(pathDeg) + ExtraAt(pathDeg));

            private double ExtraAt(double pathDeg) => extraDeg + owner.GroundExtraDegrees(arrivalShiftSeconds, pathDeg);

            private double LaterSeconds(double pathDeg, int bend = 0)
                => laterAt != null ? laterAt(Bends.All[bend].CrossingUT) : owner.MetLaterBy != null ? owner.MetLaterBy(arrivalShiftSeconds, pathDeg)
                    : owner.ClockDegrees(pathDeg) / 360.0 * owner.moon.Period;

            protected override OrbitSegment TurnedWithThePath(OrbitSegment coast, double deg)
                => owner.pathAxis.HasValue ? TrajectoryMath.AxisTurn.About(owner.pathAxis.Value, deg).Turn(coast) : base.TurnedWithThePath(coast, deg);

            public override bool Meets(double pathDeg)
            {
                MoonBend.Aim[] aimed = AimsAt(pathDeg);
                return aimed != null && Array.TrueForAll(aimed, a => Bends.Limit.Allow(a));
            }

            public override bool Reaches(double pathDeg)
            {
                MoonBend.Aim[] aimed = AimsAt(pathDeg);
                return aimed != null && (owner.part != MoonPart.StaysWithStation
                    || Array.TrueForAll(aimed, a => a.EdgeStep <= WidestStationEdgeStep));
            }

            protected override MoonBend.Aim[] AimsAt(double pathDeg)
            {
                if (double.IsNaN(pathDeg) || double.IsInfinity(pathDeg))
                    return null;
                if (aims.TryGetValue(pathDeg, out MoonBend.Aim[] known))
                    return known;
                if (aims.Count >= AnswersKept)
                    aims.Clear();
                if (OnlyTurns != null && !Holds(OnlyTurns, pathDeg))
                    return aims[pathDeg] = null;
                var found = new MoonBend.Aim[Bends.All.Count];
                double extraDeg = ExtraAt(pathDeg);
                for (int i = 0; found != null && i < Bends.All.Count; i++)
                {
                    double later = LaterSeconds(pathDeg, i);
                    if (double.IsNaN(later) || double.IsInfinity(later))
                        return null;
                    owner.moon.GetStateAtUT(Bends.All[i].CrossingUT + later, out Vector3d position, out Vector3d velocity);
                    if (!Bends.All[i].TryAim(pathDeg * Degree, (pathDeg + owner.MoonExtraDegrees(pathDeg) + extraDeg) * Degree,
                            position, velocity, out found[i], tilt: owner.TiltAt(pathDeg + extraDeg), planetTilt: FromThePoleTo(owner.pathAxis, pathDeg), carrier: CarrierOf(i, found)))
                        found = null;
                }
                return aims[pathDeg] = found;
            }

            private static bool Holds(IReadOnlyList<double> turns, double pathDeg)
            {
                foreach (double turn in turns)
                    if (Math.Abs(turn - pathDeg) <= PassedMoonClock.SameTurnDeg)
                        return true;
                return false;
            }

            /// <summary>The words that say what a window turned by <paramref name="pathDeg"/> asks of its ships.</summary>
            public override string Describe(double pathDeg)
            {
                var ic = CultureInfo.InvariantCulture;
                MoonBend.Aim[] aimed = AimsAt(pathDeg);
                var parts = new List<string>();
                for (int i = 0; aimed != null && i < aimed.Length; i++)
                    parts.Add((Bends.All[i].Arrives ? "to" : Bends.All[i].Carrier != null ? "letGo" : "from") + " burn=" + aimed[i].BurnMetersPerSecond.ToString("F1", ic)
                        + "m/s edgeStep=" + aimed[i].EdgeStep.ToString("F2", ic));
                return "moon=" + owner.MoonName + " psi=" + pathDeg.ToString("F3", ic) + " clock="
                    + (LaterSeconds(pathDeg) / owner.moon.Period * 360.0).ToString("F3", ic) + " partThere=" + owner.part
                    + " aimed=[" + string.Join("; ", parts.ToArray()) + "]" + (aimed == null ? " out-of-reach" : "");
            }
        }
    }
}
