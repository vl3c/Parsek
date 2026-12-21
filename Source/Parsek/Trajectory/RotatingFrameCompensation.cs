using System;

namespace Parsek
{
    /// <summary>
    /// One frame's reading of KSP's world-frame regime, taken beside a tracer sample so the
    /// next sample can tell how far the world frame turned in between. Pure data; the live
    /// read is <c>RotatingFrameReader.Read</c> (Ghost module).
    /// </summary>
    internal struct RotatingFrameSample
    {
        /// <summary><c>FlightGlobals.RefFrameIsRotating</c> at the sample (false when unread).</summary>
        public bool Rotating;
        /// <summary>The main body's name at the sample (null when unread).</summary>
        public string MainBodyName;
        /// <summary><c>Planetarium.InverseRotAngle</c> in degrees at the sample.</summary>
        public double InverseRotAngleDeg;
        /// <summary>The main body's world position at the sample (the rotation centre).</summary>
        public Vector3d MainBodyPosition;
    }

    /// <summary>
    /// Removes the turn of KSP's rotating world frame from a tracer's frame-to-frame motion
    /// measurement (todo TRACER-ROTATING-FRAME-FALSE-TELEPORT).
    ///
    /// <para>Below the inverse-rotation threshold altitude (and on the pad) KSP runs with
    /// <c>FlightGlobals.RefFrameIsRotating</c>: the world frame turns with the main body, so a
    /// point fixed in inertial space (an orbit, a heliocentric ghost, another body) sweeps
    /// round the main body's spin axis at the body's sidereal rate. A tracer that differences
    /// raw world or body-relative vectors across frames then reads that sweep as motion: a
    /// heliocentric icon 1.36e10 m out moves 7.8e9 m per 2,000 s warp frame, 324x its orbital
    /// step (lane V3L, run 2026-12-21_0952).</para>
    ///
    /// <para>Sign and size, from stock (decompiled KSP 1.12.5): in that regime
    /// <c>CelestialBody.CBUpdate</c> sets <c>Planetarium.InverseRotAngle = rotationAngle -
    /// directRotAngle</c> (rising at 360 / rotationPeriod deg/s) and
    /// <c>Planetarium.Rotation = Inverse(Zup.Rotation).swizzle</c> with <c>Zup =
    /// PlanetaryFrame(0, 90, InverseRotAngle)</c>, a turn of the inertial X/Y plane about
    /// inertial Z, which the swizzle makes world Y. So a fixed inertial vector's world image is
    /// the inertial vector turned by -InverseRotAngle about inertial Z: as the angle rises by
    /// theta the image turns by theta about world +Y, (x, y, z) -&gt; (x cos + z sin, y,
    /// -x sin + z cos). The same sense follows from <c>CelestialBody.GetSrfVelocity</c>
    /// (<c>orbit.GetVel() - currentMainBody.getRFrmVel(pos)</c>, <c>getRFrmVel =
    /// Cross(angularVelocity, pos - position)</c>, <c>angularVelocity = Vector3d.down *
    /// 2 pi / rotationPeriod</c>): in the rotating world an inertial point moves at
    /// <c>-Cross(angularVelocity, r)</c> = (omega z, 0, -omega x).</para>
    ///
    /// <para>Pairs: two non-rotating samples are measured exactly as before (no
    /// compensation); two rotating samples with the same main body are compensated by the
    /// <c>InverseRotAngle</c> difference; any other pair (one side rotating, or a main body
    /// change) is a regime change and the caller neither compensates nor raises on it.</para>
    /// </summary>
    internal static class RotatingFrameCompensation
    {
        internal enum PairKind
        {
            NotRotating = 0,
            Rotating = 1,
            RegimeChanged = 2,
        }

        /// <summary>Classifies the pair of frame samples a motion step spans.</summary>
        internal static PairKind ClassifyPair(RotatingFrameSample previous, RotatingFrameSample current)
        {
            if (!previous.Rotating && !current.Rotating)
                return PairKind.NotRotating;
            if (previous.Rotating && current.Rotating
                && !string.IsNullOrEmpty(previous.MainBodyName)
                && string.Equals(previous.MainBodyName, current.MainBodyName, StringComparison.Ordinal)
                && IsFinite(previous.InverseRotAngleDeg)
                && IsFinite(current.InverseRotAngleDeg))
                return PairKind.Rotating;
            return PairKind.RegimeChanged;
        }

        /// <summary>
        /// The world frame's turn from <paramref name="previous"/> to <paramref name="current"/>
        /// in degrees, folded into (-180, 180]; 0 for a pair that is not
        /// <see cref="PairKind.Rotating"/>.
        /// </summary>
        internal static double FrameTurnDegrees(RotatingFrameSample previous, RotatingFrameSample current)
        {
            if (ClassifyPair(previous, current) != PairKind.Rotating)
                return 0.0;
            return FoldDegrees(current.InverseRotAngleDeg - previous.InverseRotAngleDeg);
        }

        /// <summary>Folds an angle in degrees into (-180, 180].</summary>
        internal static double FoldDegrees(double degrees)
        {
            if (!IsFinite(degrees))
                return 0.0;
            double folded = degrees % 360.0;
            if (folded > 180.0)
                folded -= 360.0;
            else if (folded <= -180.0)
                folded += 360.0;
            return folded;
        }

        /// <summary>
        /// Carries a body-relative (or any direction-only) world vector sampled on the previous
        /// frame forward by the frame's turn, so it can be differenced against this frame's:
        /// a turn of <paramref name="turnDegrees"/> about world +Y.
        /// </summary>
        internal static Vector3d CarryForward(Vector3d previous, double turnDegrees)
        {
            if (turnDegrees == 0.0 || !IsFinite(turnDegrees))
                return previous;
            double theta = turnDegrees * (Math.PI / 180.0);
            double c = Math.Cos(theta);
            double s = Math.Sin(theta);
            return new Vector3d(
                previous.x * c + previous.z * s,
                previous.y,
                -previous.x * s + previous.z * c);
        }

        /// <summary>
        /// Carries a WORLD position sampled on the previous frame forward: turned about the
        /// main body's centre as it was then, and re-based on its centre now (so a floating
        /// origin shift between the samples cancels too).
        /// </summary>
        internal static Vector3d CarryWorldForward(
            Vector3d previousWorld, Vector3d previousCentre, Vector3d currentCentre, double turnDegrees)
        {
            return currentCentre + CarryForward(previousWorld - previousCentre, turnDegrees);
        }

        /// <summary>
        /// The motion step between two body-relative vectors measured in the inertial frame:
        /// |current - CarryForward(previous)|. For a pair that is not rotating this is the raw
        /// difference.
        /// </summary>
        internal static double InertialStepMeters(Vector3d previous, Vector3d current, double turnDegrees)
        {
            return (current - CarryForward(previous, turnDegrees)).magnitude;
        }

        /// <summary>
        /// The motion step of a sample that may be fixed either in inertial space (an orbit) or
        /// to the main body's surface (a landed or body-fixed recorded point, which the
        /// rotating world holds still): the smaller of the raw and the frame-carried
        /// difference, so neither kind reads the frame's turn as motion. A real teleport is
        /// large under both.
        /// </summary>
        internal static double EitherFrameStepMeters(Vector3d previous, Vector3d current, double turnDegrees)
        {
            double raw = (current - previous).magnitude;
            if (turnDegrees == 0.0 || !IsFinite(turnDegrees))
                return raw;
            return Math.Min(raw, InertialStepMeters(previous, current, turnDegrees));
        }

        /// <summary>
        /// World-position form of <see cref="EitherFrameStepMeters"/>: the raw world
        /// difference against the difference after carrying the previous position about the
        /// main body's centre.
        /// </summary>
        internal static double EitherFrameWorldStepMeters(
            Vector3d previousWorld, Vector3d previousCentre,
            Vector3d currentWorld, Vector3d currentCentre, double turnDegrees)
        {
            double raw = (currentWorld - previousWorld).magnitude;
            if (turnDegrees == 0.0 || !IsFinite(turnDegrees))
                return raw;
            double carried = (currentWorld
                - CarryWorldForward(previousWorld, previousCentre, currentCentre, turnDegrees)).magnitude;
            return Math.Min(raw, carried);
        }

        /// <summary>
        /// World-position form of <see cref="InertialStepMeters"/>, for samples known to be
        /// placed on an orbit.
        /// </summary>
        internal static double InertialWorldStepMeters(
            Vector3d previousWorld, Vector3d previousCentre,
            Vector3d currentWorld, Vector3d currentCentre, double turnDegrees)
        {
            return (currentWorld
                - CarryWorldForward(previousWorld, previousCentre, currentCentre, turnDegrees)).magnitude;
        }

        /// <summary>
        /// The <c> frameRot=</c> suffix an anomaly line carries when its step was compensated
        /// (F4 degrees, invariant); empty for a pair that is not rotating, so a non-rotating
        /// line stays byte-identical.
        /// </summary>
        internal static string FormatFrameTurnSuffix(PairKind kind, double turnDegrees)
        {
            if (kind != PairKind.Rotating)
                return string.Empty;
            return " frameRot=" + turnDegrees.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
