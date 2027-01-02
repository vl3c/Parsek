using System;
using System.Collections.Generic;
using System.IO;
using Parsek.Display;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo MAP-FORWARD-ONESIDED-LEG-ROTATED: a body-fixed leg drawn ahead of the ghost after an
    /// orbit (a descent after an incoming hyperbola, a reentry after a suborbital coast) is drawn
    /// in the planet's rotation at its seam, so it meets the end of the inertial conic before it.
    ///
    /// Frame model used by the geometry cells, written out here and not read from production: a
    /// body-fixed point at latitude phi, longitude lambda sits at body-centred inertial position
    /// Rz(theta(t)) * (r cos phi cos lambda, r cos phi sin lambda, r sin phi), where Rz turns about
    /// the body's spin axis and theta(t) = theta0 + 360 t / P grows with time (the planet turns
    /// prograde, eastward, like Kerbin). A conic is inertial; a body-fixed leg drawn "at the live
    /// rotation" uses theta(head).
    /// </summary>
    public class ForwardSeamTurnTests
    {
        private const double Deg = Math.PI / 180.0;
        private const double KerbinPeriod = 21549.425;
        private const double Theta0 = 90.0;

        private static double Theta(double ut) => Theta0 + 360.0 * ut / KerbinPeriod;

        private static Vector3d Inertial(double latDeg, double lonDeg, double r, double rotationDeg)
        {
            double phi = latDeg * Deg;
            double lam = (lonDeg + rotationDeg) * Deg;
            return new Vector3d(
                r * Math.Cos(phi) * Math.Cos(lam),
                r * Math.Cos(phi) * Math.Sin(lam),
                r * Math.Sin(phi));
        }

        private static OrbitSegment Seg(string body, double start, double end)
            => new OrbitSegment { bodyName = body, startUT = start, endUT = end, semiMajorAxis = 1.0e6 };

        // ---------------------------------------------------------------- the spin

        [Fact]
        public void Spin_IsTheTimeToTheSeam_WhileTheSeamIsAhead()
        {
            Assert.Equal(143.7, GhostTrajectoryPolylineRenderer.ForwardLegSeamSpinSeconds(1143.7, 1000.0), 9);
        }

        [Theory]
        [InlineData(1000.0, 1000.0)] // the head reaches the seam
        [InlineData(1000.0, 1000.5)] // the head is past it (the leg is the head's own)
        [InlineData(double.NaN, 1000.0)] // no seam
        [InlineData(1000.0, double.NaN)]
        [InlineData(double.PositiveInfinity, 1000.0)]
        public void Spin_IsExactlyZero_AtOrPastTheSeam_AndForNoSeam(double seam, double head)
        {
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.ForwardLegSeamSpinSeconds(seam, head));
        }

        [Fact]
        public void TurnedLongitude_ZeroSpinOrNonRotatingBody_IsTheLongitudeUnchanged()
        {
            Assert.Equal(37.25, GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(37.25, 0.0, KerbinPeriod));
            Assert.Equal(37.25, GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(37.25, 500.0, 0.0));
            Assert.Equal(37.25, GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(37.25, 500.0, double.NaN));
        }

        [Fact]
        public void TurnDegrees_IsOmegaTimesSpin()
        {
            Assert.Equal(360.0 * 143.7 / KerbinPeriod,
                GhostTrajectoryPolylineRenderer.SeamTurnDegrees(143.7, KerbinPeriod), 9);
        }

        // ---------------------------------------------------------------- the geometry

        // The second Duna rewatch, KSP.log 95840: the head 143.7 s before the seam at
        // 149655009.9, the hyperbola's end at 645 km (r = 1241.5 km). Drawn at the live rotation
        // the leg's start sat 2.40 deg / 52 km off the hyperbola's end; turned to the seam it
        // sits on it.
        [Fact]
        public void DunaReturn_TheTurnedLegStartsOnTheHyperbolaEnd_TheLiveOneDidNot()
        {
            const double seamUT = 149655009.9;
            const double headUT = seamUT - 143.7;
            const double r = 1241500.0;
            const double lat = -3.2, lon = 158.2;

            // Where the ship was at the seam: the inertial conic end.
            Vector3d conicEnd = Inertial(lat, lon, r, Theta(seamUT));

            Vector3d live = Inertial(lat, lon, r, Theta(headUT));
            double liveGapKm = (live - conicEnd).magnitude / 1000.0;
            Assert.Equal(2.0 * r * Math.Sin(2.40 * Deg / 2.0) / 1000.0, liveGapKm, 0);
            Assert.InRange(liveGapKm, 51.5, 52.5);

            double spin = GhostTrajectoryPolylineRenderer.ForwardLegSeamSpinSeconds(seamUT, headUT);
            double drawnLon = GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(lon, spin, KerbinPeriod);
            Vector3d turned = Inertial(lat, drawnLon, r, Theta(headUT));
            Assert.True((turned - conicEnd).magnitude < 1e-3,
                "turned leg start off the conic end by " + (turned - conicEnd).magnitude + " m");

            // The seam bridge measures the drawn seam: before, a bridge (the bend); after, none.
            Vector3d onward = Inertial(lat, lon + 0.1, r, Theta(seamUT)) - conicEnd;
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve,
                GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(live, conicEnd, onward).Kind);
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipMeetsConic,
                GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(turned, conicEnd, onward).Kind);
        }

        // The drawn seam gap is 0 at every head UT before the seam, and the turn is 0 (the leg is
        // drawn exactly where the head-gated pass draws it, matching the ghost) once the head is on
        // the leg, so nothing jumps when the head crosses the seam.
        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(143.7)]
        [InlineData(2000.0)]
        [InlineData(9480.0)]
        [InlineData(65000.0)] // several turns of the planet ahead
        public void GapIsZero_AtAnyHeadBeforeTheSeam(double secondsToSeam)
        {
            const double seamUT = 5000000.0;
            const double r = 900000.0;
            const double lat = 12.0, lon = -40.0;
            double headUT = seamUT - secondsToSeam;
            Vector3d conicEnd = Inertial(lat, lon, r, Theta(seamUT));

            double spin = GhostTrajectoryPolylineRenderer.ForwardLegSeamSpinSeconds(seamUT, headUT);
            double drawnLon = GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(lon, spin, KerbinPeriod);
            Vector3d drawn = Inertial(lat, drawnLon, r, Theta(headUT));
            Assert.True((drawn - conicEnd).magnitude < 1e-3,
                "gap " + (drawn - conicEnd).magnitude + " m at " + secondsToSeam + " s to the seam");
        }

        [Fact]
        public void NoJump_WhenTheHeadCrossesTheSeam()
        {
            const double seamUT = 5000000.0;
            const double lon = 10.0;
            double before = GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(lon,
                GhostTrajectoryPolylineRenderer.ForwardLegSeamSpinSeconds(seamUT, seamUT - 1e-3),
                KerbinPeriod);
            double at = GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(lon,
                GhostTrajectoryPolylineRenderer.ForwardLegSeamSpinSeconds(seamUT, seamUT), KerbinPeriod);
            double after = GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(lon,
                GhostTrajectoryPolylineRenderer.ForwardLegSeamSpinSeconds(seamUT, seamUT + 1e-3),
                KerbinPeriod);
            Assert.Equal(lon, at);
            Assert.Equal(lon, after);
            // A millisecond before the seam the turn is a millisecond of spin, so it goes to 0.
            Assert.Equal(360.0 * 1e-3 / KerbinPeriod, before - lon, 9);
        }

        // A sign check that does not go through the turn helper's own formula: turning the wrong
        // way (westward) doubles the gap instead of closing it.
        [Fact]
        public void TheTurnIsEastward_TheWrongSignDoublesTheGap()
        {
            const double seamUT = 2000.0, headUT = 1000.0, r = 800000.0;
            Vector3d conicEnd = Inertial(0.0, 0.0, r, Theta(seamUT));
            double east = GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(0.0, 1000.0, KerbinPeriod);
            Assert.True(east > 0.0, "the seam turn is eastward (prograde)");
            Vector3d wrong = Inertial(0.0, -east, r, Theta(headUT));
            Vector3d live = Inertial(0.0, 0.0, r, Theta(headUT));
            Assert.True((wrong - conicEnd).magnitude > 1.9 * (live - conicEnd).magnitude);
        }

        // ---------------------------------------------------------------- which leg turns

        // The Duna 4 return (966ee34d): leg 8 is the anchored Kerbin burn between two hyperbola
        // fragments, leg 9 the descent after the second one with a below-surface hyperbola inside
        // it, then the reentry recording 1c38d2fd (no conic) continues the stretch.
        [Fact]
        public void DunaReturn_DescentTurnsToItsStart_TheReentryPieceCarriesIt()
        {
            var ret = new List<OrbitSegment>
            {
                Seg("Kerbin", 149587675.95, 149652786.01),
                Seg("Kerbin", 149652793.17, 149655009.86),
                Seg("Kerbin", 149655094.74, 149655293.97), // below the surface, inside leg 9
            };
            var reentry = new List<OrbitSegment>();
            var run = new List<OrbitSegment>(ret);
            var carry = default(GhostTrajectoryPolylineRenderer.ForwardSeamCarry);

            double leg8 = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                ret, run, "Kerbin", 149652786.2, 149652791.8, ref carry);
            Assert.True(double.IsNaN(leg8), "the two-sided burn is the conic anchor's");

            double leg9 = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                ret, run, "Kerbin", 149655010.1, 149655294.1, ref carry);
            Assert.Equal(149655010.1, leg9);

            double reentryLeg = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                reentry, run, "Kerbin", 149655294.15, 149655629.6, ref carry);
            Assert.Equal(149655010.1, reentryLeg);
        }

        // The mirror: a launch ascent has an orbit after it and none before. It stays at the live
        // rotation, glued to the pad the ghost stands on (its end meets the orbit through the seam
        // bridge, as before); turning it would tear its start off the ghost.
        [Fact]
        public void Ascent_OrbitAfterOnly_IsNotTurned()
        {
            var segs = new List<OrbitSegment> { Seg("Kerbin", 300.0, 5000.0) };
            var carry = default(GhostTrajectoryPolylineRenderer.ForwardSeamCarry);
            double pad = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                segs, segs, "Kerbin", 0.0, 10.0, ref carry);
            double ascent = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                segs, segs, "Kerbin", 10.0, 300.0, ref carry);
            Assert.True(double.IsNaN(pad));
            Assert.True(double.IsNaN(ascent));
        }

        // A deorbit burn that opens its own chain piece: the orbit before it is in the previous
        // piece, so the leg's own recording has no conic before it; the run's conics do.
        [Fact]
        public void CrossPiece_TheOrbitInThePreviousPiece_SetsTheSeam()
        {
            var pieceA = new List<OrbitSegment> { Seg("Kerbin", 1000.0, 3000.0) };
            var pieceB = new List<OrbitSegment> { Seg("Kerbin", 3100.0, 4000.0) };
            var run = new List<OrbitSegment>(pieceA);
            run.AddRange(pieceB);
            var carry = default(GhostTrajectoryPolylineRenderer.ForwardSeamCarry);

            double ascent = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                pieceA, run, "Kerbin", 0.0, 1000.0, ref carry);
            double deorbit = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                pieceB, run, "Kerbin", 3000.5, 3100.0, ref carry);
            double reentry = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                pieceB, run, "Kerbin", 4000.0, 4200.0, ref carry);
            Assert.True(double.IsNaN(ascent));
            Assert.Equal(3000.5, deorbit);
            Assert.Equal(4000.0, reentry); // a new seam: the suborbital coast lies between
        }

        [Fact]
        public void AnotherBody_OrAFarConic_BreaksTheStretch()
        {
            var segs = new List<OrbitSegment> { Seg("Mun", 0.0, 1000.0) };
            var carry = default(GhostTrajectoryPolylineRenderer.ForwardSeamCarry);
            double munLeg = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                segs, segs, "Mun", 1000.2, 1500.0, ref carry);
            Assert.Equal(1000.2, munLeg);
            // The same instant on another body is not the Mun stretch, and no Kerbin conic ends there.
            double kerbinLeg = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                segs, segs, "Kerbin", 1500.0, 1600.0, ref carry);
            Assert.True(double.IsNaN(kerbinLeg));

            // A leg starting long after the last conic with no stretch before it has no seam.
            var fresh = default(GhostTrajectoryPolylineRenderer.ForwardSeamCarry);
            double late = GhostTrajectoryPolylineRenderer.ResolveForwardLegSeamUT(
                segs, segs, "Mun", 1000.0 + GhostTrajectoryPolylineRenderer.BridgeMaxSeamGapSeconds + 5.0,
                5000.0, ref fresh);
            Assert.True(double.IsNaN(late));
        }

        // ---------------------------------------------------------------- the wiring

        [Fact]
        public void SourceGate_TheForwardPassTurnsItsLegs_AndOnlyItsLegs()
        {
            string displayDir = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Display");
            string main = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(displayDir,
                GhostTrajectoryPolylineRendererSourceFiles.MainFileName)));
            string legDraw = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(displayDir,
                GhostTrajectoryPolylineRendererSourceFiles.LegDraw)));

            string run = Body(main, "private void DecideForwardWindowForRecording(");
            int seam = run.IndexOf("double legSeamUT = ResolveForwardLegSeamUT(", StringComparison.Ordinal);
            int gate = run.IndexOf("if (!ShouldDrawForwardLeg(leg.startUT, leg.endUT, winStart, winStop, headUT))",
                StringComparison.Ordinal);
            Assert.True(seam >= 0 && gate > seam,
                "the seam carry walks every leg, the head leg included, before the forward gate");
            // A way down that a wait brings back over its place takes no turn (the piece clock's Spin).
            Assert.Contains("? 0.0 : legClock.Spin(ForwardLegSeamSpinSeconds(legSeamUT, headUT));", run);
            Assert.Contains("seamSpinSeconds = legSeamSpin,", run);
            // Per frame per turned leg, so the key and message are interpolated handlers built
            // only when the line emits, never an eager concat / string.Format.
            Assert.Contains("ParsekLog.VerboseRateLimited(DriverTag, $\"fwd-seam-turn.{member.rec.RecordingId}\",", run);
            Assert.Contains("$\"Forward leg turned to its seam: rec={member.rec.RecordingId} leg={li} \" +", run);
            Assert.Contains("$\"turnDeg={SeamTurnDegrees(legSeamSpin, legBody.rotationPeriod):F2}\",", run);
            Assert.DoesNotContain("\"fwd-seam-turn.\" +", run);
            // The run's conics, not only the leg's own recording's (a deorbit opens a new piece).
            Assert.Contains("chainRunSeamSegsScratch.AddRange(memberPlayback);", run);
            // Exactly one enqueue sets the turn: the forward run leg.
            Assert.Equal(1, Count(main, "seamSpinSeconds = "));

            // The draw passes it through and turns the filled points (both fills).
            Assert.Contains("seamSpinSeconds: p.seamSpinSeconds, anchorSegments: p.anchorSegments,", main);
            string draw = Body(legDraw, "internal static bool TryDrawLeg(");
            Assert.Equal(2, Count(draw, "LegDrawPosition(leg, i, turnBackSeconds, turnBack,"));
            Assert.Equal(2, Count(draw, "LegPointSpinSeconds(leg, i, seamSpinSeconds, inSpaceHeadUT), body);"));
            Assert.Contains("SeamTurnedLongitude(drawnLonDeg, spinSeconds, body.rotationPeriod);",
                Body(legDraw, "internal static void LegDrawPlace("));
            // The bridge logs the turn it measured against.
            Assert.Contains("leg.wasAnchored, leg.drawnSeamTurnDeg, joinAt * kmPerUnit, halvings),", main);
            Assert.EndsWith(" seamTurnDeg=12.35", GhostTrajectoryPolylineRenderer.FormatSeamBridgeDrawn(
                "r", 0, "start", "cached-arc", 1.0, "Kerbin", 1, 1.0, 1.0, 1.0, 1.0, 1.0, false, 12.345678, 1.0, 0));
        }

        private static int Count(string text, string needle)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { n++; at += needle.Length; }
            return n;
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
