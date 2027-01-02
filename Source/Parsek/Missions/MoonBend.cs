using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// One coast of a ship between a planet and its moon, aimed again on every launch by one burn on the
    /// way (owner ruling 2026-12-23): the path is flown as recorded up to <see cref="JointUT"/>, from there
    /// to the edge of the moon's space on a new coast that takes as long as the recorded one, or a little
    /// longer or shorter (<see cref="MoonLaunch.Way"/>), and past the edge as recorded again. On the way back the other way round. Everything is worked out as if the path
    /// stood still and the moon had moved: the caller turns the result with the rest of the path. Pure.
    /// </summary>
    internal sealed partial class MoonBend
    {
        /// <summary>How far a ship's velocity against the moon may step at the edge of its space, as a share
        /// of it: about 45 degrees.</summary>
        internal const double MaxEdgeStep = 0.75;

        /// <summary>The ship, and whether it flies to the moon (true) or back from it.</summary>
        public readonly uint Ship;
        public readonly bool Arrives;
        /// <summary>Where the ship passes the edge of the moon's space.</summary>
        public readonly double CrossingUT;
        /// <summary>Where the new coast meets the recorded path on the planet's side: the burn.</summary>
        public readonly double JointUT;

        /// <summary>As far out as this from the planet a coast may dip lower than the recorded one.</summary>
        public double ClearRadius = double.PositiveInfinity;

        /// <summary>As far out as this from the planet a ship hits its ground or its air, infinite when that is not known.
        /// No coast goes lower than this and than the ship really was.</summary>
        public double GroundRadius = double.PositiveInfinity;

        /// <summary>The flight ends on this coast from the moon: nothing waits for the ship on the recorded path, so it burns
        /// nothing and goes on wherever it left the moon to.</summary>
        public bool GoesFree;

        /// <summary>The moon it is aimed at, and what a launch may ask of the ship there.</summary>
        public string Moon;
        public Limits Limit;

        /// <summary>Which part of the flight it is.</summary>
        public MoonLeg Leg;

        /// <summary>The path at the moon's end of this coast turns with the moon's ground, whatever the rest of it
        /// does.</summary>
        public bool EndsWithGround;

        /// <summary>The recorded instant on the coast the clock changes at when it is flown longer or shorter than
        /// recorded; not a number for one that is not.</summary>
        public double HoldUT = double.NaN;

        /// <summary>The largest burn over one lap of the moon (m/s), for the log.</summary>
        public double DearestBurn;

        private readonly double gravParameter;
        private readonly Vector3d jointPosition;
        private readonly Vector3d jointVelocity;
        // Against the moon, where the ship passes the edge.
        private readonly Vector3d edgePosition;
        private readonly Vector3d edgeVelocity;

        public double StartUT => Carrier != null ? Parted.UT : Arrives ? JointUT : CrossingUT;
        public double EndUT => Arrives ? CrossingUT : JointUT;
        /// <summary>The ship's speed against the moon at the edge.</summary>
        public double EdgeSpeed => edgeVelocity.magnitude;

        /// <summary>The new coast for one place of the moon.</summary>
        internal struct Aim
        {
            /// <summary>The ship's state at <see cref="StartUT"/>, about the planet.</summary>
            public Vector3d Position;
            public Vector3d Velocity;
            /// <summary>The burn where the coast meets the recorded path (m/s).</summary>
            public double BurnMetersPerSecond;
            /// <summary>How far the ship's velocity against the moon steps at the edge, as a share of it:
            /// the path there stays the recorded one.</summary>
            public double EdgeStep;
            /// <summary>How much longer than recorded the coast takes.</summary>
            public double ExtraSeconds;
            /// <summary>The ship's state at the moon's edge, of a coast with a <see cref="Burn"/> before it.</summary>
            public Vector3d EdgePosition, EdgeVelocity;
        }

        /// <summary>What a launch may cost a ship: its burn on the way (m/s), and its step at the moon's edge as
        /// a share of its speed there.</summary>
        internal readonly struct Limits
        {
            public readonly double BurnMetersPerSecond;
            public readonly double EdgeStep;

            internal Limits(double burnMetersPerSecond, double edgeStep = MaxEdgeStep)
            {
                BurnMetersPerSecond = burnMetersPerSecond;
                EdgeStep = edgeStep;
            }

            /// <summary>Whether a launch may fly this coast. Pure.</summary>
            internal bool Allow(in Aim aim)
                => aim.BurnMetersPerSecond <= BurnMetersPerSecond && aim.EdgeStep <= EdgeStep;
        }

        // The orbit after the changed clock begins this much past it, so that a ship that stands there while the
        // clock waits is still on the one before.
        private const double PastTheHoldSeconds = 1e-5;

        internal MoonBend(
            uint ship, bool arrives, double crossingUT, double jointUT, double gravParameter,
            Vector3d jointPosition, Vector3d jointVelocity, Vector3d edgePosition, Vector3d edgeVelocity)
        {
            Ship = ship;
            Arrives = arrives;
            CrossingUT = crossingUT;
            JointUT = jointUT;
            this.gravParameter = gravParameter;
            this.jointPosition = jointPosition;
            this.jointVelocity = jointVelocity;
            this.edgePosition = edgePosition;
            this.edgeVelocity = edgeVelocity;
        }

        /// <summary>
        /// The coast that meets the moon standing at <paramref name="moonPosition"/> when the ship passes its
        /// edge, on a path turned by <paramref name="pathTurnRadians"/> whose part at the moon is turned by
        /// <paramref name="moonSideTurnRadians"/>. False when there is none, or when it would dip lower over
        /// the planet than the recorded one, within <see cref="ClearRadius"/> of it. <paramref name="way"/> is how
        /// the coast itself and the planet's side of it differ from that, <paramref name="tilt"/> how the part at the moon
        /// is turned besides, before all of that (<see cref="StationOverhead.TiltAt"/>), <paramref name="planetTilt"/> how
        /// everything flown round the planet is, the coast with it: <paramref name="aim"/> is what that turn makes the coast of.
        /// <paramref name="carrier"/>: the coast of <see cref="Carrier"/> on that launch.
        /// </summary>
        internal bool TryAim(
            double pathTurnRadians, double moonSideTurnRadians, Vector3d moonPosition, Vector3d moonVelocity,
            out Aim aim, MoonLaunch.Way way = default, TrajectoryMath.AxisTurn? tilt = null, TrajectoryMath.AxisTurn? planetTilt = null, Aim? carrier = null)
        {
            aim = default;
            // One that could not be drawn is no launch.
            if (way.ExtraSeconds != 0.0 && !(HoldUT > AimedFromUT && ChangesAtUT(way.ExtraSeconds) < EndUT))
                return false;
            Vector3d edgePosition = tilt?.Rotate(this.edgePosition) ?? this.edgePosition;
            Vector3d edgeVelocity = tilt?.Rotate(this.edgeVelocity) ?? this.edgeVelocity;
            Vector3d jointPosition = Turn(planetTilt?.Rotate(this.jointPosition) ?? this.jointPosition, way.PlanetSideTurn);
            Vector3d jointVelocity = Turn(planetTilt?.Rotate(this.jointVelocity) ?? this.jointVelocity, way.PlanetSideTurn);
            aim.ExtraSeconds = way.ExtraSeconds;
            double sideTurn = moonSideTurnRadians - pathTurnRadians;
            Vector3d edge = Turn(moonPosition, -pathTurnRadians) + Turn(edgePosition, sideTurn);
            Vector3d wanted = Turn(moonVelocity, -pathTurnRadians) + Turn(edgeVelocity, sideTurn);
            if (Carrier != null)
                return TryAimFrom(carrier, edge, wanted, ref aim);
            Vector3d beforeTheBurn = default;
            if (Burn != null)
            {
                aim.EdgePosition = edge;
                aim.EdgeVelocity = wanted;
                if (!Burn.TryFly(aim.EdgePosition, aim.EdgeVelocity, CrossingUT, gravParameter, out edge, out beforeTheBurn))
                    return false;
                wanted = beforeTheBurn + Burn.Recorded;
            }
            Vector3d from = Arrives ? jointPosition : edge, to = Arrives ? edge : jointPosition;
            if (GoesFree)
                return TryGoFree(edge, wanted, ref aim);
            if (!UvLambert.Solve(gravParameter, from, to, EndUT - AimedFromUT + way.ExtraSeconds, true,
                    Vector3d.Cross(jointPosition, jointVelocity), out Vector3d leaving, out Vector3d arriving))
                return false;
            if (Vector3d.Dot(from, leaving) < 0.0 && Vector3d.Dot(to, arriving) > 0.0
                && LowPoint(from, leaving) < Math.Min(ClearRadius, 0.9 * LowPoint(jointPosition, jointVelocity)))
                return false;
            if (!double.IsPositiveInfinity(GroundRadius) && GoesTooLow(from, leaving, way.ExtraSeconds))
                return false;
            aim.Position = planetTilt?.Inverse().Rotate(from) ?? from;
            aim.Velocity = planetTilt?.Inverse().Rotate(leaving) ?? leaving;
            aim.BurnMetersPerSecond = ((Arrives ? leaving : arriving) - jointVelocity).magnitude;
            aim.EdgeStep = ((Arrives ? arriving : leaving) - wanted).magnitude / edgeVelocity.magnitude;
            // Of the burn that stays only what it takes more than the recorded one is a cost of the aim.
            if (Burn != null)
                aim.BurnMetersPerSecond += Math.Max(0.0, (leaving - beforeTheBurn).magnitude - Burn.Recorded.magnitude);
            return IsFinite(aim.BurnMetersPerSecond) && IsFinite(aim.EdgeStep);
        }

        /// <summary>How far two turns of the part at the moon take the ship's velocity at the edge apart, as a share of it. Pure.</summary>
        internal double EdgeStepBetween(in TrajectoryMath.AxisTurn a, in TrajectoryMath.AxisTurn b)
            => (a.Rotate(edgeVelocity) - b.Rotate(edgeVelocity)).magnitude / edgeVelocity.magnitude;

        private bool TryGoFree(Vector3d position, Vector3d velocity, ref Aim aim)
        {
            aim.Position = position;
            aim.Velocity = velocity;
            return !GoesTooLow(position, velocity, aim.ExtraSeconds);
        }

        // Where the recorded orbit would have come lowest says nothing when the ship was never there: a probe passes Pol on
        // its way down to Jool and its record ends long before.
        private bool GoesTooLow(Vector3d position, Vector3d velocity, double extraSeconds)
            => !(LowestOn(position, velocity, AimedFromUT, EndUT + extraSeconds)
                >= Math.Min(GroundRadius, 0.9 * LowestOn(jointPosition, jointVelocity, JointUT, EndUT)));

        // The lowest place from AimedFromUT to `untilUT` on the orbit the ship is on at `atUT`.
        private double LowestOn(Vector3d position, Vector3d velocity, double atUT, double untilUT)
        {
            if (!TwoBodyOrbit.TryCreate(position, velocity, gravParameter, atUT, out TwoBodyOrbit orbit))
                return 0.0;
            if (BallisticExtrapolator.TryGetNextPeriapsisUT(orbit, AimedFromUT, untilUT, out _))
                return orbit.PeriapsisRadius;
            orbit.GetStateAtUT(AimedFromUT, out Vector3d first, out _);
            orbit.GetStateAtUT(untilUT, out Vector3d last, out _);
            return Math.Min(first.magnitude, last.magnitude);
        }

        /// <summary>The coast as an orbit segment of the recorded path (stored element frame). Its epoch is the middle
        /// of the coast, which no neighbour has: the rest of the recorded coast keeps the epoch of the edge, and the
        /// map check tells which of two orbits is drawn by the epoch (<c>MapRenderProbe</c>, its prior-seed frame).</summary>
        internal bool TryWriteSegment(in Aim aim, string planetName, out OrbitSegment segment)
            => TryWriteSegment(aim, planetName, 0.0, AimedFromUT, EndUT, out segment);

        // `aheadSeconds`: how much further along the coast the ship is than at a recorded instant.
        private bool TryWriteSegment(
            in Aim aim, string planetName, double aheadSeconds, double startUT, double endUT, out OrbitSegment segment)
        {
            segment = default;
            return endUT > startUT && TwoBodyOrbit.TryCreate(
                    aim.Position, aim.Velocity, gravParameter, AimedFromUT - aheadSeconds, out TwoBodyOrbit orbit)
                && TryWriteSegment(orbit, planetName, startUT, endUT, out segment);
        }

        private bool TryWriteSegment(TwoBodyOrbit orbit, string planetName, double startUT, double endUT, out OrbitSegment segment)
        {
            segment = default;
            double middleUT = 0.5 * (startUT + endUT);
            orbit.GetStateAtUT(middleUT, out Vector3d position, out Vector3d velocity);
            if (!TwoBodyOrbit.TryCreate(position, velocity, gravParameter, middleUT, out orbit))
                return false;
            segment = BallisticExtrapolator.CreateSegmentStoredFrame(orbit, planetName, startUT, endUT);
            segment.isAimedCoast = true;
            return true;
        }

        /// <summary>Where the second of the two orbits of a coast flown <paramref name="extraSeconds"/> longer begins.
        /// Pure.</summary>
        internal double ChangesAtUT(double extraSeconds) => extraSeconds > 0.0 ? HoldUT + PastTheHoldSeconds : HoldUT;

        /// <summary>Adds the coast to <paramref name="into"/>. One that takes longer or shorter than recorded comes
        /// in two: the clock changes between them, and past that the ship is that much further along at a recorded
        /// instant. False when it cannot be written.</summary>
        internal bool TryAddSegments(in Aim aim, string planetName, List<OrbitSegment> into)
        {
            double changesAt = ChangesAtUT(aim.ExtraSeconds);
            bool one = aim.ExtraSeconds == 0.0;
            if (Burn != null && !TryAddUntilTheBurn(aim, planetName, into))
                return false;
            if (!TryWriteSegment(aim, planetName, 0.0, AimedFromUT, one ? EndUT : changesAt, out OrbitSegment segment))
                return false;
            into.Add(segment);
            if (one)
                return true;
            if (!TryWriteSegment(
                    aim, planetName, aim.ExtraSeconds, changesAt, EndUT, out segment))
                return false;
            // One orbit read on two clocks: readers that join equal orbits have to keep the pieces apart.
            segment.aimedClockSeconds = aim.ExtraSeconds;
            into.Add(segment);
            return true;
        }

        private double LowPoint(Vector3d position, Vector3d velocity)
            => TwoBodyOrbit.TryCreate(position, velocity, gravParameter, 0.0, out TwoBodyOrbit orbit)
                ? orbit.SemiMajorAxis * (1.0 - orbit.Eccentricity) : 0.0;

        /// <summary>Everything but the moon that the answers of <see cref="TryAim"/> and their price are worked out
        /// from. Pure.</summary>
        internal double[] Numbers()
        {
            var numbers = new List<double>
            {
                Arrives ? 1.0 : 0.0, GoesFree ? 1.0 : 0.0, CrossingUT, JointUT, ClearRadius, GroundRadius, Limit.BurnMetersPerSecond, Limit.EdgeStep, gravParameter,
                jointPosition.x, jointPosition.y, jointPosition.z, jointVelocity.x, jointVelocity.y, jointVelocity.z,
                edgePosition.x, edgePosition.y, edgePosition.z, edgeVelocity.x, edgeVelocity.y, edgeVelocity.z,
            };
            if (Burn != null)
                numbers.AddRange(Burn.Numbers());
            if (Carrier != null)
            {
                numbers.AddRange(new[] { Parted.UT, Parted.Position.x, Parted.Position.y, Parted.Position.z, Parted.Velocity.x, Parted.Velocity.y, Parted.Velocity.z });
                numbers.AddRange(Carrier.Numbers());
            }
            return numbers.ToArray();
        }

        /// <summary>Turns a vector about the planet's axis (z of the stored element frame).</summary>
        internal static Vector3d Turn(Vector3d v, double radians)
        {
            double c = Math.Cos(radians), s = Math.Sin(radians);
            return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return (Arrives ? "to" : GoesFree ? "freeFrom" : "from") + " ship=" + Ship.ToString(ic) + " burnUT=" + JointUT.ToString("F1", ic)
                + " edgeUT=" + CrossingUT.ToString("F1", ic)
                + (Burn == null ? "" : " keepsBurnUT=" + Burn.UT.ToString("F1", ic) + " of=" + Burn.Recorded.magnitude.ToString("F1", ic) + "m/s")
                + (Carrier == null ? "" : " letGoBy=" + Carrier.Ship.ToString(ic) + " at=" + Parted.UT.ToString("F1", ic))
                + " burn<=" + DearestBurn.ToString("F1", ic) + "m/s";
        }
    }
}
