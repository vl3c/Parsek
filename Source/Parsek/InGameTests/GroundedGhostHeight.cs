using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Pure half of <see cref="GroundedGhostHeightInGameTest"/>: the expected and rendered
    /// height above the ground of a ghost played from a sample recorded on the ground, the
    /// verdict, and the lines the lane pins. A ghost of something that stood on the ground
    /// (an EVA kerbal, a deployed ground part, a landed vessel) is drawn at the height above
    /// the PQS terrain its origin had when recorded, never lifted by the terrain floor.
    /// </summary>
    internal static class GroundedGhostHeight
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Allowed difference between the rendered and the recorded clearance. The defect
        /// this guards lifted an EVA kerbal 0.25 m and a ground part 0.5 m.
        /// </summary>
        internal const double ToleranceMeters = 0.05;

        internal enum GhostKind
        {
            Eva = 0,
            Vessel = 1,
        }

        internal static string KindLabel(GhostKind kind)
        {
            return kind == GhostKind.Eva ? "eva" : "vessel";
        }

        /// <summary>
        /// The height the ghost's origin should be drawn at above the PQS terrain: the
        /// recorded clearance, never below the terrain (the floor lifts a slightly buried
        /// recorded origin to the surface, as the playback floor does).
        /// </summary>
        internal static double ExpectedClearance(double recordedClearance)
        {
            return recordedClearance < 0.0 ? 0.0 : recordedClearance;
        }

        /// <summary>True when the rendered clearance is within tolerance (plus the scene's
        /// float grid) of the expected one.</summary>
        internal static bool IsOnTheGround(double renderedClearance, double recordedClearance,
            double floatGridMeters)
        {
            if (double.IsNaN(renderedClearance) || double.IsInfinity(renderedClearance)
                || double.IsNaN(recordedClearance) || double.IsInfinity(recordedClearance))
                return false;
            double delta = renderedClearance - ExpectedClearance(recordedClearance);
            return System.Math.Abs(delta) <= ToleranceMeters + System.Math.Max(0.0, floatGridMeters);
        }

        internal static string FormatSampleLine(GhostKind kind, int ghostIndex, string recordingId,
            string vesselName, string body, double ut, double recordedClearance,
            double renderedClearance, bool ok)
        {
            return string.Format(IC,
                "GroundedGhostHeight: kind={0} ghost={1} rec={2} vessel='{3}' body={4} ut={5:F2} "
                + "recordedClearance={6:F3} renderedClearance={7:F3} delta={8:F3} verdict={9}",
                KindLabel(kind), ghostIndex, recordingId, vesselName, body, ut, recordedClearance,
                renderedClearance, renderedClearance - ExpectedClearance(recordedClearance),
                ok ? "ok" : "off-the-ground");
        }

        internal static string FormatSummary(string scene, int frames, int ghosts, int compared,
            int ok, int bad, int evaCompared, int vesselCompared, int noClearance, int otherSurface,
            int skipped, double worstDelta)
        {
            return string.Format(IC,
                "GroundedGhostHeight summary: scene={0} frames={1} ghosts={2} compared={3} ok={4} "
                + "bad={5} eva={6} vessel={7} noClearance={8} otherSurface={9} skipped={10} "
                + "worstDelta={11:F3}",
                scene, frames, ghosts, compared, ok, bad, evaCompared, vesselCompared, noClearance,
                otherSurface, skipped, worstDelta);
        }
    }
}
