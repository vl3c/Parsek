using System;
using System.IO;
using Parsek.Display;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The smooth seam bridge (todo MAP-SEAM-BRIDGE-SMOOTH-CURVES): the tangent-continuous Hermite
    /// curve, its gap-scaled length, the join pick, and the seam measured where the leg is DRAWN
    /// (the Mun 6 false alarm: an anchored future leg measured at the planet's current rotation).
    /// </summary>
    public class SeamBridgeCurveTests
    {
        private const double Deg = Math.PI / 180.0;

        private static Vector3d RotZ(Vector3d v, double angle)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return new Vector3d(v.x * c - v.y * s, v.x * s + v.y * c, v.z);
        }

        private static double AngleBetween(Vector3d a, Vector3d b)
            => GhostTrajectoryPolylineRenderer.SeamBridgeAngleRad(a, b);

        // A circle of radius r in the XY plane, prograde about +Z, one sample per 0.5 deg.
        private static Vector3d[] Circle(double r, int count, double startAngle = 0.0)
        {
            var pts = new Vector3d[count];
            for (int i = 0; i < count; i++)
                pts[i] = RotZ(new Vector3d(r, 0, 0), startAngle + 0.5 * Deg * i);
            return pts;
        }

        // ---------------------------------------------------------------- the curve

        [Theory]
        [InlineData(2.0, 0.98, 10.0)]
        [InlineData(10.0, 1.03, 25.0)]
        [InlineData(30.0, 0.95, 40.0)]
        public void Curve_EndpointsExact_AndTangentContinuousAtBothEnds(
            double gapDeg, double radialFactor, double joinDeg)
        {
            const double r = 700000.0;
            // Leg end gapDeg behind the conic seam (+X), off the conic radius, climbing a little.
            Vector3d start = RotZ(new Vector3d(r, 0, 0), -gapDeg * Deg) * radialFactor;
            Vector3d startDir = RotZ(new Vector3d(0.05, 1, 0), -gapDeg * Deg);
            Vector3d end = RotZ(new Vector3d(r, 0, 0), joinDeg * Deg);
            Vector3d endDir = RotZ(new Vector3d(0, 1, 0), joinDeg * Deg);
            const int segs = 2000; // fine enough that the end secants read the tangents
            var pts = new Vector3d[segs + 1];

            Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                start, startDir, end, endDir, 600000.0, segs, pts, out double scale));

            Assert.Equal(0.0, (pts[0] - start).magnitude, 6);
            Assert.Equal(0.0, (pts[segs] - end).magnitude, 6);
            Assert.Equal((end - start).magnitude, scale, 6);
            double startErr = AngleBetween(pts[1] - pts[0], startDir) / Deg;
            double endErr = AngleBetween(pts[segs] - pts[segs - 1], endDir) / Deg;
            Assert.True(startErr < 0.2, "leaves the leg along its own direction (off " + startErr + " deg)");
            Assert.True(endErr < 0.2, "enters the conic along its direction (off " + endErr + " deg)");
        }

        [Fact]
        public void Curve_TangentContinuity_HoldsAtTheProductionPointCount()
        {
            // The draw uses BridgeMergeSampleCount segments: the first and last secants still read
            // the end tangents within a degree for a 10 deg gap.
            const double r = 700000.0;
            Vector3d start = RotZ(new Vector3d(r, 0, 0), -10.0 * Deg);
            Vector3d startDir = RotZ(new Vector3d(0, 1, 0), -10.0 * Deg);
            Vector3d end = RotZ(new Vector3d(r, 0, 0), 20.0 * Deg);
            Vector3d endDir = RotZ(new Vector3d(0, 1, 0), 20.0 * Deg);
            int segs = GhostTrajectoryPolylineRenderer.BridgeMergeSampleCount;
            var pts = new Vector3d[segs + 1];
            Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                start, startDir, end, endDir, 600000.0, segs, pts, out _));
            Assert.True(AngleBetween(pts[1] - pts[0], startDir) < 1.0 * Deg);
            Assert.True(AngleBetween(pts[segs] - pts[segs - 1], endDir) < 1.0 * Deg);
        }

        [Fact]
        public void Curve_OnACircle_NeitherDipsNorBulges()
        {
            // Both ends on the conic circle with circle tangents: the radial blend holds the radius.
            const double r = 700000.0;
            Vector3d start = new Vector3d(r, 0, 0);
            Vector3d end = RotZ(start, 40.0 * Deg);
            var pts = new Vector3d[61];
            Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                start, new Vector3d(0, 1, 0), end, RotZ(new Vector3d(0, 1, 0), 40.0 * Deg),
                600000.0, 60, pts, out _));
            for (int i = 0; i <= 60; i++)
            {
                double rr = pts[i].magnitude;
                Assert.True(Math.Abs(rr - r) < r * 0.002, "point " + i + " radius " + rr);
            }
        }

        [Fact]
        public void Curve_NeverDipsInsideTheBody()
        {
            // Ends just above the surface with tangents diving inward: the cubic radius would
            // undershoot, the floor keeps every point at or above the body radius.
            const double body = 600000.0;
            Vector3d start = new Vector3d(body * 1.01, 0, 0);
            Vector3d end = RotZ(new Vector3d(body * 1.01, 0, 0), 30.0 * Deg);
            Vector3d startDir = new Vector3d(-0.6, 1, 0);                       // diving
            Vector3d endDir = RotZ(new Vector3d(0.6, 1, 0), 30.0 * Deg);         // climbing out
            var pts = new Vector3d[61];
            Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                start, startDir, end, endDir, body, 60, pts, out _));
            double minR = double.PositiveInfinity;
            for (int i = 0; i <= 60; i++) minR = Math.Min(minR, pts[i].magnitude);
            Assert.True(minR >= body - 1e-6, "lowest point " + minR + " m is inside the body");
        }

        [Fact]
        public void Curve_FloorNeverMovesAnEndpointBelowIt()
        {
            // A leg end below the floor radius (a landed point): the floor drops to it, so the
            // endpoint stays exact.
            Vector3d start = new Vector3d(590000.0, 0, 0);
            Vector3d end = RotZ(new Vector3d(650000.0, 0, 0), 10.0 * Deg);
            var pts = new Vector3d[61];
            Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                start, new Vector3d(0.2, 1, 0), end, RotZ(new Vector3d(0, 1, 0), 10.0 * Deg),
                600000.0, 60, pts, out _));
            Assert.Equal(0.0, (pts[0] - start).magnitude, 6);
        }

        // ---------------------------------------------------------------- the length

        [Fact]
        public void JoinLength_ScalesMonotonicallyWithTheGap_AndIsBounded()
        {
            const double r = 700000.0;
            double prev = 0.0;
            foreach (double gap in new[] { 1.0, 100.0, 1000.0, 5000.0, 20000.0, 80000.0, 300000.0, 900000.0 })
            {
                double len = GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(gap, r, 0.0, double.NaN);
                Assert.True(len >= prev, "non-decreasing in the gap at " + gap);
                Assert.InRange(len,
                    GhostTrajectoryPolylineRenderer.BridgeJoinMinRadiusFraction * r,
                    GhostTrajectoryPolylineRenderer.BridgeJoinMaxRadiusFraction * r);
                prev = len;
            }
            // Inside the bounds it is the gap times the factor.
            Assert.Equal(3.0 * 20000.0,
                GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(20000.0, r, 0.0, double.NaN), 6);
            // The floor and the cap.
            Assert.Equal(0.01 * r, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(1.0, r, 0.0, double.NaN), 6);
            Assert.Equal(1.0 * r, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(900000.0, r, 0.0, double.NaN), 6);
        }

        [Fact]
        public void JoinLength_GrowsWithTheSeamTimeGap()
        {
            const double r = 700000.0;
            double none = GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(20000.0, r, 0.0, 2000.0);
            double some = GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(20000.0, r, 10.0, 2000.0);
            double more = GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(20000.0, r, 40.0, 2000.0);
            Assert.Equal(60000.0, none, 6);
            Assert.Equal(80000.0, some, 6);
            Assert.True(more > some);
            // Unknown speed or a negative gap adds nothing.
            Assert.Equal(none, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(20000.0, r, 10.0, double.NaN), 6);
            Assert.Equal(none, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(20000.0, r, -5.0, 2000.0), 6);
        }

        [Fact]
        public void JoinLength_DegenerateInputs_AreZero()
        {
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(0.0, 700000.0, 0.0, 1.0));
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(-5.0, 700000.0, 0.0, 1.0));
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(double.NaN, 700000.0, 0.0, 1.0));
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(1000.0, 0.0, 0.0, 1.0));
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(1000.0, double.PositiveInfinity, 0.0, 1.0));
        }

        [Fact]
        public void JoinIndex_WalksTheConicToTheLength_ClampedToTheSlice()
        {
            // 0.5 deg per sample at 700 km = ~6108.6 m per step.
            var slice = Circle(700000.0, 61);
            double step = (slice[1] - slice[0]).magnitude;
            Assert.Equal(1, GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(slice, 60, 1.0));
            Assert.Equal(10, GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(slice, 60, step * 9.5));
            Assert.Equal(60, GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(slice, 60, step * 500.0));
            // A longer gap never joins nearer.
            int prev = 0;
            for (double len = 0.0; len < step * 70.0; len += step * 0.7)
            {
                int j = GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(slice, 60, len);
                Assert.True(j >= prev);
                prev = j;
            }
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(null, 60, 1.0));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(Circle(1.0, 10), 60, 1.0));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(slice, 60, double.NaN));
        }

        [Fact]
        public void OnwardTangent_IsTheDrawnConicDirectionAwayFromTheSeam()
        {
            var slice = Circle(700000.0, 61);
            Vector3d t0 = GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(slice, 60, 0);
            Vector3d t30 = GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(slice, 60, 30);
            Vector3d t60 = GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(slice, 60, 60);
            Assert.True(AngleBetween(t0, new Vector3d(0, 1, 0)) < 0.3 * Deg);
            Assert.True(AngleBetween(t30, RotZ(new Vector3d(0, 1, 0), 15.0 * Deg)) < 0.01 * Deg);
            Assert.True(AngleBetween(t60, RotZ(new Vector3d(0, 1, 0), 30.0 * Deg)) < 0.3 * Deg);
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(null, 60, 0).magnitude);
        }

        [Fact]
        public void EndToEnd_GapScaledBridge_JoinsTheConicSmoothly()
        {
            // The draw's pipeline on a synthetic conic: measure, size, join, build.
            const double r = 700000.0;
            var slice = Circle(r, 61);
            foreach (double gapDeg in new[] { 0.5, 3.0, 12.0 })
            {
                Vector3d legEnd = RotZ(slice[0], -gapDeg * Deg);
                Vector3d legDir = RotZ(new Vector3d(0, 1, 0), -gapDeg * Deg);
                var m = GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(
                    legEnd, slice[0], GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(slice, 60, 0));
                Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve, m.Kind);
                Assert.True(m.GapAhead);
                double len = GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(
                    (slice[0] - legEnd).magnitude, r, 0.0, double.NaN);
                int join = GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(slice, 60, len);
                var pts = new Vector3d[61];
                Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                    legEnd, legDir, slice[join],
                    GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(slice, 60, join),
                    600000.0, 60, pts, out _));
                // A bigger gap blends over a longer stretch of the conic.
                Assert.True(join >= (int)Math.Floor(gapDeg * 3.0 / 0.5) - 1 || join == 60,
                    "gap " + gapDeg + " deg joined at " + join);
            }
        }

        // ---------------------------------------------------------------- measured as drawn

        // Mun 6 (2026-12-06, logs/save-audit/mun6-seam): a FUTURE leg 4040 s ahead on Kerbin, drawn
        // anchored at its own UT (TryAnchorLegToConicSeam re-evaluates each point through
        // BodyFixedLongitudeAtUT), was measured at Kerbin's CURRENT rotation: 360 * 4040 / 21549.425
        // = 67.5 deg of spin read as a seam gap ("angle too large"). Measured where it is drawn, the
        // anchored end sits on the conic seam and needs no bridge.
        [Fact]
        public void Mun6_AnchoredFutureLeg_MeasuredAsDrawn_DoesNotReadThePlanetSpin()
        {
            const double kerbinPeriod = 21549.425;
            const double r = 700000.0;
            const double liveUT = 100000.0;
            const double legUT = liveUT + 4040.0;
            const double recordedLon = 30.0;
            const double initialRotation = 12.0;
            Func<double, double> rotationAt = ut => initialRotation + 360.0 * ut / kerbinPeriod;
            // World azimuth of a surface longitude under the LIVE rotation (GetWorldSurfacePosition).
            Func<double, Vector3d> liveSurface = lon =>
                RotZ(new Vector3d(r, 0, 0), (lon + rotationAt(liveUT)) * Deg);
            // Where the vessel really was at legUT, inertially: the conic seam.
            Vector3d conicSeam = RotZ(new Vector3d(r, 0, 0), (recordedLon + rotationAt(legUT)) * Deg);
            Vector3d conicOnward = RotZ(new Vector3d(0, 1, 0), (recordedLon + rotationAt(legUT)) * Deg);

            // The old decide-pass reading: the recorded longitude at the current rotation.
            Vector3d liveRead = liveSurface(recordedLon);
            var old = GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(liveRead, conicSeam, conicOnward);
            Assert.Equal(67.5, old.AngleRad / Deg, 1);
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipAngleTooLarge, old.Kind);

            // The drawn point: the anchor's inertial basis (the production helper) on the live body.
            double drawnLon = GhostTrajectoryPolylineRenderer.BodyFixedLongitudeAtUT(
                recordedLon, legUT, liveUT, kerbinPeriod);
            Vector3d drawn = liveSurface(drawnLon);
            var asDrawn = GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(drawn, conicSeam, conicOnward);
            Assert.True(asDrawn.AngleRad < 1e-6, "measured as drawn: " + (asDrawn.AngleRad / Deg) + " deg");
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipMeetsConic, asDrawn.Kind);
        }

        // The wiring of the fix: the decide pass measures nothing (it runs before the legs draw and
        // cannot know where the anchor puts a leg), and the bridge draw measures on the leg's drawn
        // scratch points. Reverting either half reds here.
        [Fact]
        public void SourceGate_SeamIsMeasuredOnTheDrawnLegPoints()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string main = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", "Display",
                GhostTrajectoryPolylineRendererSourceFiles.MainFileName)));

            string decide = Body(main, "private int DecideSeamBridges(");
            Assert.DoesNotContain("GetWorldSurfacePosition", decide);
            Assert.DoesNotContain("SeamBridgeAngleRad", decide);
            Assert.DoesNotContain("MeasureDrawnSeam", decide);
            // The side is in every remaining rate-limit key, so one side never hides the other.
            Assert.Contains("+ (atLegStart ? \".s\" : \".e\"),", decide);

            string draw = Body(main, "private bool TryDrawSeamBridge(");
            Assert.Contains("Vector3d legEndRel = (Vector3d)(leg.scratchScaledSpace[pi] - center);", draw);
            Assert.Contains("SeamBridgeMeasure measure = MeasureDrawnSeam(", draw);
            Assert.Contains("legEndRel, seamRel,", draw);
            Assert.DoesNotContain("GetWorldSurfacePosition", draw);
            Assert.Contains("\"bridge-angle.\" + lineKey", draw);
        }

        // todo MAP-SEAM-BRIDGE-HEAD-ON-LATER-PIECE: the head leg's member. The run's driver wins
        // when it holds the head (a looped chain's active member, a standalone recording); a
        // non-loop chain whose first member drives the run hands the head leg to the later piece
        // the ghost rides; no member holding it means the icon is on a conic.
        [Fact]
        public void HeadLegMember_DriverWins_WhenItHoldsTheHead()
        {
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.ResolveHeadLegMember(0, new[] { true }));
            Assert.Equal(1, GhostTrajectoryPolylineRenderer.ResolveHeadLegMember(1, new[] { true, true, false }));
        }

        [Fact]
        public void HeadLegMember_LaterPiece_WhenTheDriverDoesNotHoldTheHead()
        {
            // The Steam play test of 2026-12-09: chain driven by its first piece, the ghost on the
            // injection burn that opens the third.
            Assert.Equal(2, GhostTrajectoryPolylineRenderer.ResolveHeadLegMember(
                0, new[] { false, false, true, false, false }));
            // A driver that is not a listed member reads the first member that holds it.
            Assert.Equal(1, GhostTrajectoryPolylineRenderer.ResolveHeadLegMember(-1, new[] { false, true }));
        }

        [Fact]
        public void HeadLegMember_None_WhenNoMemberHoldsTheHead()
        {
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.ResolveHeadLegMember(0, new[] { false, false }));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.ResolveHeadLegMember(0, new bool[0]));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.ResolveHeadLegMember(0, null));
        }

        // The wiring: the forward pass takes its head-leg candidate through the member resolve,
        // which reads every chain member's legs, not only the run driver's `set`.
        [Fact]
        public void SourceGate_HeadLegCandidate_IsReadFromTheMemberThatHoldsTheHead()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string main = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", "Display",
                GhostTrajectoryPolylineRendererSourceFiles.MainFileName)));

            string add = Body(main, "private void AddHeadLegBridgeCandidate(");
            Assert.Contains("int owner = ResolveHeadLegMember(driverMember, headLegHoldsScratch);", add);
            Assert.Contains("chainRunMemberScratch[owner].rec", add);
            Assert.Contains("bridgeLegScratch.Add(new BridgeLegCandidate", add);
            Assert.Contains("recordingId = ownerRec.RecordingId,", add);
            // The forward pass no longer builds a head candidate from the driver's legs alone.
            string run = Body(main, "private void DecideForwardWindowForRecording(");
            Assert.Contains("AddHeadLegBridgeCandidate(", run);
            Assert.DoesNotContain("bool recIsDescentMember", run);
        }

        private static string Body(string text, string signature)
        {
            int at = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "missing " + signature);
            int open = text.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0) return text.Substring(open, i - open + 1);
            }
            return text.Substring(open);
        }
    }
}
