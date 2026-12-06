using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>Which part of the vessel picked a ghost's nose axis (design-ghost-attitude-seams.md).</summary>
    internal enum GhostNoseAxisSource
    {
        Engines,
        Command,
        Root,
    }

    /// <summary>
    /// Per-build sums the ghost builder fills one part at a time: the engines' push
    /// directions and the command parts' up axes, both already in the ghost root frame.
    /// </summary>
    internal sealed class GhostAttitudeAxisAccumulator
    {
        public Vector3 engineSum;
        public int engineCount;
        public Vector3 commandSum;
        public int commandCount;

        internal void AddEngine(Vector3 pushDirectionRootFrame)
        {
            if (pushDirectionRootFrame.sqrMagnitude < 1e-12f)
                return;
            engineSum += pushDirectionRootFrame.normalized;
            engineCount++;
        }

        internal void AddCommand(Vector3 upAxisRootFrame)
        {
            if (upAxisRootFrame.sqrMagnitude < 1e-12f)
                return;
            commandSum += upAxisRootFrame.normalized;
            commandCount++;
        }
    }

    /// <summary>
    /// The aligned attitude of a controllable ghost on an orbit-driven placement: its nose
    /// axis along the orbital velocity, its top (vessel-local -Z; KSP's transform.forward is
    /// the belly) rolled toward radial-out, or by the coast run's recorded roll
    /// (<see cref="ComposeRolledAlignedFrameRotation"/>). Pure managed math only, so xUnit can run it
    /// (Unity's Quaternion.LookRotation / Inverse are internalcalls the test host cannot JIT).
    /// Display-only: the anchor poses Relative sections were recorded against do not read it.
    /// </summary>
    internal static class GhostAttitudeAxes
    {
        /// <summary>A sum of unit vectors shorter than this per contributor counts as cancelled.</summary>
        internal const float CancelledSumPerContributor = 0.05f;

        /// <summary>
        /// Picks the ghost's nose axis in the ghost root frame: the engines' summed push
        /// direction, else the command parts' summed up axis, else root +Y. A sum that cancels
        /// (opposed engines, opposed command parts) falls to the next source.
        /// </summary>
        internal static Vector3 ChooseNoseAxis(
            Vector3 engineSum, int engineCount, Vector3 commandSum, int commandCount,
            out GhostNoseAxisSource source)
        {
            if (engineCount > 0 && !IsCancelled(engineSum, engineCount))
            {
                source = GhostNoseAxisSource.Engines;
                return engineSum.normalized;
            }

            if (commandCount > 0 && !IsCancelled(commandSum, commandCount))
            {
                source = GhostNoseAxisSource.Command;
                return commandSum.normalized;
            }

            source = GhostNoseAxisSource.Root;
            return Vector3.up;
        }

        private static bool IsCancelled(Vector3 sum, int count)
        {
            float floor = CancelledSumPerContributor * count;
            return sum.sqrMagnitude < floor * floor;
        }

        /// <summary>
        /// The vessel-local "top" the aligned attitude rolls toward radial-out: -Z projected
        /// perpendicular to the nose; when the nose lies along Z, +Y projected; then +X.
        /// </summary>
        internal static Vector3 ResolveTopReference(Vector3 noseLocal)
        {
            Vector3 nose = noseLocal.normalized;
            Vector3 top = ProjectPerpendicular(new Vector3(0f, 0f, -1f), nose);
            if (top.sqrMagnitude > 1e-4f)
                return top.normalized;
            top = ProjectPerpendicular(Vector3.up, nose);
            if (top.sqrMagnitude > 1e-4f)
                return top.normalized;
            return ProjectPerpendicular(Vector3.right, nose).normalized;
        }

        private static Vector3 ProjectPerpendicular(Vector3 v, Vector3 unitAxis)
        {
            return v - unitAxis * Vector3.Dot(v, unitAxis);
        }

        /// <summary>
        /// The constant orbital-frame rotation that, decoded as
        /// <c>LookRotation(V, R) * ofr</c>, puts <paramref name="noseLocal"/> on the velocity V
        /// and the top reference on the radial-perpendicular: <c>Inverse(LookRotation(nose, top))</c>.
        /// </summary>
        internal static Quaternion ComputeAlignedFrameRotation(Vector3 noseLocal)
        {
            Vector3 nose = noseLocal.sqrMagnitude > 1e-12f ? noseLocal.normalized : Vector3.up;
            Vector3 top = ResolveTopReference(nose);
            return TrajectoryMath.PureNormalize(
                TrajectoryMath.PureInverse(TrajectoryMath.PureLookRotation(nose, top)));
        }

        /// <summary>
        /// A top direction read projected at less than this length onto the plane
        /// perpendicular to the velocity (the top on the line itself) gives no roll.
        /// </summary>
        internal const float MinRollProjection = 0.05f;

        /// <summary>
        /// The roll of a vessel's top reference about the velocity line, given that top in
        /// orbital-frame coordinates (<c>LookRotation(V, R)</c>: +z the velocity, +y the
        /// radial-out perpendicular, +x <c>Cross(radial, velocity)</c>): its angle from +y,
        /// positive toward +x, in degrees. 0 when the top lies on the line.
        /// </summary>
        internal static double RollDegrees(Vector3 topInOrbitalFrame)
        {
            double x = topInOrbitalFrame.x;
            double y = topInOrbitalFrame.y;
            if (double.IsNaN(x) || double.IsNaN(y)
                || x * x + y * y < (double)MinRollProjection * MinRollProjection)
                return 0.0;
            return Math.Atan2(x, y) * (180.0 / Math.PI);
        }

        /// <summary>
        /// The rotation about the orbital frame's +z (the velocity) that takes +y (radial-out)
        /// to the direction <see cref="RollDegrees"/> measured: <c>(sin r, cos r, 0)</c>.
        /// </summary>
        internal static Quaternion RollAboutVelocity(double rollDeg)
        {
            double r = rollDeg * (Math.PI / 180.0);
            return TrajectoryMath.PureLookRotation(
                new Vector3(0f, 0f, 1f), new Vector3((float)Math.Sin(r), (float)Math.Cos(r), 0f));
        }

        /// <summary>
        /// The aligned orbital-frame rotation of one coast run: the signed nose-on-line rotation
        /// (<see cref="ComputeAlignedFrameRotation"/> of the nose or of its reverse; both put the
        /// top reference on +y) rolled about the velocity by the run's recorded roll. A roll of
        /// exactly 0 (a default lead) returns <paramref name="signedAlignedFrameRotation"/>
        /// unchanged, so those paths keep the top-to-radial-out attitude bit for bit.
        /// </summary>
        internal static Quaternion ComposeRolledAlignedFrameRotation(
            Quaternion signedAlignedFrameRotation, double rollDeg)
        {
            if (rollDeg == 0.0 || double.IsNaN(rollDeg) || double.IsInfinity(rollDeg))
                return signedAlignedFrameRotation;
            return TrajectoryMath.PureNormalize(
                TrajectoryMath.PureMultiply(RollAboutVelocity(rollDeg), signedAlignedFrameRotation));
        }

        /// <summary>
        /// A display copy of <paramref name="segment"/> for an aligned placement: the aligned
        /// orbital-frame rotation and no spin, so every decode (the Update placement and the
        /// LateUpdate re-apply) takes the orbital-frame branch with it.
        /// </summary>
        internal static OrbitSegment ApplyAlignedSubstitute(
            OrbitSegment segment, Quaternion alignedFrameRotation, out bool hasOfr, out bool spinning)
        {
            segment.orbitalFrameRotation = alignedFrameRotation;
            segment.angularVelocity = Vector3.zero;
            hasOfr = TrajectoryMath.HasOrbitalFrameRotation(segment);
            spinning = false;
            return segment;
        }

        internal static string SourceToken(GhostNoseAxisSource source, bool controllable)
        {
            if (!controllable)
                return "uncontrolled";
            switch (source)
            {
                case GhostNoseAxisSource.Engines: return "engines";
                case GhostNoseAxisSource.Command: return "command";
                default: return "root";
            }
        }

        internal static string FormatAxisChosenLine(
            string recordingId, GhostNoseAxisSource source, bool controllable,
            Vector3 nose, int engineCount, int commandCount)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Aligned attitude axis: rec={0} source={1} nose=({2:F3},{3:F3},{4:F3}) engines={5} command={6}",
                string.IsNullOrEmpty(recordingId) ? "<none>" : recordingId,
                SourceToken(source, controllable),
                nose.x, nose.y, nose.z,
                engineCount,
                commandCount);
        }
    }
}
