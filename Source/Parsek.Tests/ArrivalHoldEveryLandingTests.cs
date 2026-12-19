using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 landings PR A2 (todo REAIM-LANDING-HOLD-EVERY-LANDING): every looped re-aimed landing
    /// pauses at the SOI edge on its rotation hold, and a direct station dock after a parking orbit
    /// of 2+ revolutions on its station hold (review F1). Before A2 the plain hold refused a loiter
    /// cut after the arrival, so a landing the destination re-timer could not serve (a capture
    /// orbit, then a lower one) and every such dock had no hold and landed / docked at whatever
    /// phase the window brought. A2 retries the plain hold with the destination loiter whole, when
    /// a whole align period fits the cadence. A window-0 hold of exactly 0 is stored as one whole
    /// period so later windows stay aligned (review R8).
    ///
    /// <para>The shapes are built on the committed direct orbit-arrival recordings through the
    /// real builder (<see cref="DescentTriggerDirectPathHazardTests.Build"/>).</para>
    /// </summary>
    [Collection("Sequential")]
    public class ArrivalHoldEveryLandingTests : IDisposable
    {
        private const int LastCycle = 20;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public ArrivalHoldEveryLandingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private void CaptureLog()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private static double Distance(TrajectoryPoint p, double lat, double lon, double alt, double radius)
        {
            double r1 = radius + p.altitude, r2 = radius + alt;
            double la1 = p.latitude * Math.PI / 180.0, la2 = lat * Math.PI / 180.0;
            double lo1 = p.longitude * Math.PI / 180.0, lo2 = lon * Math.PI / 180.0;
            double x1 = r1 * Math.Cos(la1) * Math.Cos(lo1), y1 = r1 * Math.Cos(la1) * Math.Sin(lo1), z1 = r1 * Math.Sin(la1);
            double x2 = r2 * Math.Cos(la2) * Math.Cos(lo2), y2 = r2 * Math.Cos(la2) * Math.Sin(lo2), z2 = r2 * Math.Sin(la2);
            return Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2) + (z1 - z2) * (z1 - z2));
        }

        /// <summary>The body-fixed sample of <paramref name="rec"/> at <paramref name="ut"/>
        /// (linear between its points).</summary>
        private static void SampleAt(Recording rec, double ut, out double lat, out double lon, out double alt)
        {
            List<TrajectoryPoint> pts = rec.Points;
            int i = 0;
            while (i < pts.Count - 2 && pts[i + 1].ut < ut)
                i++;
            TrajectoryPoint a = pts[i], b = pts[i + 1];
            double f = b.ut > a.ut ? Math.Max(0.0, Math.Min(1.0, (ut - a.ut) / (b.ut - a.ut))) : 0.0;
            lat = a.latitude + (b.latitude - a.latitude) * f;
            lon = a.longitude + (b.longitude - a.longitude) * f;
            alt = a.altitude + (b.altitude - a.altitude) * f;
        }

        // ------------------------------------------------------------------ landing, P4 declined

        /// <summary>
        /// Red before A2: a direct landing with a 3-revolution capture orbit, then a 1-revolution
        /// lower orbit. The landing re-timer picks the lower run (too short to cut) and declines,
        /// the capture run is still cut, and the plain hold refused that cut, so the unit carried
        /// no hold at all. After A2 it carries the rotation hold with the destination loiter whole,
        /// leaves the descent trigger (PR A's fence reads the final hold and cuts) and logs why.
        /// </summary>
        [Theory]
        [InlineData("eve-orbit-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        public void Landing_ReTimerDeclined_TakesTheRotationHold_WithTheLoiterWhole(string fixture)
        {
            CaptureLog();
            DescentTriggerDirectPathHazardTests.Shape s = DescentTriggerDirectPathHazardTests.Build(
                fixture, 3, DescentTriggerDirectPathHazardTests.Ending.Landing, lowerOrbitRevs: 1);
            GhostPlaybackLogic.LoopUnit unit = s.U.Unit;
            Assert.True(unit.ArrivalHoldSeconds > 0.0, fixture + ": the rotation hold applies");
            Assert.Equal(s.AlignPeriod, unit.ArrivalAlignPeriodSeconds);
            Assert.True(double.IsNaN(unit.ArrivalJointSecondaryPeriodSeconds));
            Assert.False(unit.HasDescentTrigger, fixture + ": the hold times the descent");
            Assert.True(unit.LoiterCuts == null
                    || unit.LoiterCuts.All(c => c.EndUT <= s.U.Plan.RecordedArrivalUT),
                fixture + ": no cut after the SOI entry");
            Assert.Contains(logLines, l => l.Contains("[Reaim]")
                && l.Contains("whole-loiter hold keeps the destination loiter whole")
                && l.Contains("shape=landing") && l.Contains("droppedPostEntryCuts=1"));
            Assert.Contains(logLines, l => l.Contains("[ReaimDescent]")
                && l.Contains("descent trigger left path=direct reason=hold")
                && l.Contains("hold=rotation"));
            Assert.False(s.U.Plan.OrbitArrivalTurnEligible);
        }

        /// <summary>
        /// On the spot, windows 0 to 20: the touchdown is a whole number of planet days from the
        /// recorded one, the piece the Tracking Station / map path draws at that instant is the
        /// recorded touchdown sample (0 m), and the route clock reads the drawn loop UT. Red before
        /// A2 (no hold: the touchdown drifts by the cadence's planet-day remainder each window).
        /// </summary>
        [Theory]
        [InlineData("eve-orbit-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        public void Landing_ReTimerDeclined_TouchesDownOnTheSpot_AndTheRouteClockAgrees(string fixture)
        {
            DescentTriggerDirectPathHazardTests.Shape s = DescentTriggerDirectPathHazardTests.Build(
                fixture, 3, DescentTriggerDirectPathHazardTests.Ending.Landing, lowerOrbitRevs: 1);
            GhostPlaybackLogic.LoopUnit unit = s.U.Unit;
            GhostPlaybackLogic.LoopUnitSet set = DescentTriggerDirectPathHazardTests.UnitSet(unit);
            double tRot = s.AlignPeriod;
            double radius = new OrbitArrivalTurnFixtureTests.RotatingStockBodies().Radius(s.Target);
            Recording firstPiece = s.U.Committed[s.FirstPieceIndex];
            TrajectoryPoint recordedTouchdown = firstPiece.Points[firstPiece.Points.Count - 1];
            for (long n = 0; n <= LastCycle; n++)
            {
                string at = fixture + " w" + n;
                double tdLive = DescentTriggerDirectPathHazardTests.DescentStartLive(s, n)
                    + (s.TouchdownUT - s.SeamUT);
                double tdClock = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, n, s.TouchdownUT, at);
                Assert.True(Math.Abs(tdLive - tdClock) < 1e-3, at + ": the descent plays on the held clock "
                    + tdLive.ToString("R", IC) + " vs " + tdClock.ToString("R", IC));
                double residual = DescentTriggerDirectPathHazardTests.WrapHalf(tdLive - s.TouchdownUT, tRot);
                Assert.True(Math.Abs(residual) < 1e-3,
                    at + ": touchdown " + residual.ToString("R", IC) + " s off a whole planet day");

                // On the spot, in metres: at a live instant the drawn body-fixed sample sits where it
                // was recorded when the planet has turned whole days between the sample's recorded
                // UT and the live UT; the ground under the residual angle is the miss. Read just
                // before the touchdown on the descent piece, and on the Landed piece after it.
                double metresPerSecond = 2.0 * Math.PI * radius / tRot
                    * Math.Cos(recordedTouchdown.latitude * Math.PI / 180.0);
                double probeDescent = tdLive - 0.5;
                double drawn = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    s.FirstPieceIndex, firstPiece.StartUT, firstPiece.EndUT, probeDescent, set, out bool hidden);
                Assert.False(hidden, at + ": the descent piece is drawn before the touchdown");
                double off = Math.Abs(DescentTriggerDirectPathHazardTests.WrapHalf(probeDescent - drawn, tRot))
                    * metresPerSecond;
                Assert.True(off < 0.01, at + ": descent " + off.ToString("R", IC) + " m off its recorded ground track");

                Recording landed = s.U.Committed[s.FirstPieceIndex + 1];
                double probeLanded = tdLive + 5.0;
                double drawnLanded = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    s.FirstPieceIndex + 1, landed.StartUT, landed.EndUT, probeLanded, set, out bool landedHidden);
                Assert.False(landedHidden, at + ": the Landed piece is drawn after the touchdown");
                SampleAt(landed, drawnLanded, out double llat, out double llon, out double lalt);
                double offLanded = Distance(recordedTouchdown, llat, llon, lalt, radius)
                    + Math.Abs(DescentTriggerDirectPathHazardTests.WrapHalf(probeLanded - drawnLanded, tRot))
                    * metresPerSecond;
                Assert.True(offLanded < 0.01, at + ": touchdown " + offLanded.ToString("R", IC) + " m from the recorded spot");

                double drawnProbe = drawn;
                Assert.True(Parsek.Logistics.RouteLoopClock.TryGetRouteLoopState(
                    unit, probeDescent, out double routeLoopUT, out long routeCycle, out _), at + ": route clock");
                Assert.Equal(n, routeCycle);
                Assert.True(Math.Abs(routeLoopUT - drawnProbe) < 1e-6,
                    at + ": route " + routeLoopUT.ToString("R", IC) + " vs drawn " + drawnProbe.ToString("R", IC));
            }
        }

        // ------------------------------------------------------------------ direct dock (review F1)

        /// <summary>
        /// Red before A2 (review F1): a direct dock after a 3-revolution parking orbit had its
        /// loiter cut, so no station hold and today's early trigger. After A2 the station hold
        /// applies with the loiter whole, the trigger is left, and the approach starts when the
        /// held clock reaches the seam, at the recorded station phase on windows 0 to 20, with
        /// the route clock on the drawn loop UT.
        /// </summary>
        [Fact]
        public void DirectDock_ThreeRevPark_TakesTheStationHold_WithTheLoiterWhole()
        {
            CaptureLog();
            DescentTriggerDirectPathHazardTests.Shape s = DescentTriggerDirectPathHazardTests.Build(
                "eve-orbit-recorded", 3, DescentTriggerDirectPathHazardTests.Ending.Dock);
            GhostPlaybackLogic.LoopUnit unit = s.U.Unit;
            Assert.False(unit.HasDescentTrigger, "the station hold times the approach");
            Assert.True(unit.ArrivalHoldSeconds > 0.0);
            Assert.Equal(DescentTriggerDirectPathHazardTests.StationPeriodSeconds, unit.ArrivalAlignPeriodSeconds);
            Assert.Contains(logLines, l => l.Contains("whole-loiter hold keeps the destination loiter whole")
                && l.Contains("shape=dock"));
            Assert.Contains(logLines, l => l.Contains("descent trigger left path=direct reason=hold")
                && l.Contains("shape=dock") && l.Contains("hold=station"));
            GhostPlaybackLogic.LoopUnitSet set = DescentTriggerDirectPathHazardTests.UnitSet(unit);
            Recording firstPiece = s.U.Committed[s.FirstPieceIndex];
            for (long n = 0; n <= LastCycle; n++)
            {
                double held = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, n, s.SeamUT, "w" + n);
                Assert.True(Math.Abs(DescentTriggerDirectPathHazardTests.DescentStartLive(s, n) - held) < 1e-3, "w" + n);
                double residual = DescentTriggerDirectPathHazardTests.WrapHalf(
                    held - s.SeamUT, DescentTriggerDirectPathHazardTests.StationPeriodSeconds);
                Assert.True(Math.Abs(residual) < 1e-3,
                    "w" + n + ": station phase off by " + residual.ToString("R", IC) + " s");
                double probe = held + 30.0;
                double drawn = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    s.FirstPieceIndex, firstPiece.StartUT, firstPiece.EndUT, probe, set, out bool hidden);
                Assert.False(hidden, "w" + n);
                Assert.True(Parsek.Logistics.RouteLoopClock.TryGetRouteLoopState(
                    unit, probe, out double routeLoopUT, out long routeCycle, out _), "w" + n);
                Assert.Equal(n, routeCycle);
                Assert.True(Math.Abs(routeLoopUT - drawn) < 1e-6, "w" + n);
            }
        }

        /// <summary>A parking-path dock keeps today's answer: the retry serves a station dock
        /// only on the direct path, where PR A's fence reads the station hold.</summary>
        [Fact]
        public void Classify_Shapes()
        {
            var landing = new DestinationConstraintExtractor.DestinationConstraintSet
            {
                Supported = true, HasLandingRotation = true,
            };
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.Landing,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(landing, TransitedBodyRotationMode.Loose, true));
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.Landing,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(landing, TransitedBodyRotationMode.Loose, false));
            var landingOneMoon = landing;
            landingOneMoon.ConstrainedMoonCount = 1;
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.Landing,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(landingOneMoon, TransitedBodyRotationMode.Loose, true));

            // Review F3 exclusions: Drop, 2+ moons, the joint landing+station hold, Unsupported.
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.None,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(landing, TransitedBodyRotationMode.Drop, true));
            var twoMoons = landing;
            twoMoons.ConstrainedMoonCount = 2;
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.None,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(twoMoons, TransitedBodyRotationMode.Loose, true));
            var joint = landing;
            joint.HasStation = true;
            joint.IsJointLandingStation = true;
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.None,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(joint, TransitedBodyRotationMode.Loose, true));
            var unsupported = landing;
            unsupported.Supported = false;
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.None,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(unsupported, TransitedBodyRotationMode.Loose, true));

            var dock = new DestinationConstraintExtractor.DestinationConstraintSet { Supported = true, HasStation = true };
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.StationDock,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(dock, TransitedBodyRotationMode.Loose, true));
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.StationDock,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(dock, TransitedBodyRotationMode.Drop, true));
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.None,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(dock, TransitedBodyRotationMode.Loose, false));
            var orbitOnly = new DestinationConstraintExtractor.DestinationConstraintSet { Supported = true };
            Assert.Equal(MissionLoopUnitBuilder.WholeLoiterHoldShape.None,
                MissionLoopUnitBuilder.ClassifyWholeLoiterHoldShape(orbitOnly, TransitedBodyRotationMode.Loose, true));
        }

        [Fact]
        public void WholeAlignPeriodFits_NeedsRoomForAWholePeriodAndTheLaunchBorrow()
        {
            Assert.True(MissionLoopUnitBuilder.WholeAlignPeriodFits(1000.0, 100.0, 50.0, 1150.0));
            Assert.False(MissionLoopUnitBuilder.WholeAlignPeriodFits(1000.0, 100.0, 50.0, 1149.999));
            Assert.True(MissionLoopUnitBuilder.WholeAlignPeriodFits(1000.0, 100.0, double.NaN, 1100.0));
            Assert.False(MissionLoopUnitBuilder.WholeAlignPeriodFits(1000.0, double.NaN, double.NaN, 1.0e9));
            Assert.False(MissionLoopUnitBuilder.WholeAlignPeriodFits(double.NaN, 100.0, double.NaN, 1.0e9));
            Assert.False(MissionLoopUnitBuilder.WholeAlignPeriodFits(1000.0, 100.0, double.NaN, double.NaN));
        }

        // ------------------------------------------------------------------ the pure retry

        private sealed class DunaBodies : IBodyInfo
        {
            public double RotationPeriod(string b) => b == "Duna" ? 100.0 : double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => b == "Duna" ? "Sun" : null;
            public double SoiRadius(string b) => double.NaN;
            public double OrbitalVelocity(string b) => double.NaN;
            public double GravParameter(string b) => double.NaN;
            public double Radius(string b) => 3.2e5;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        private static ConstraintExtraction DunaLanding() => new ConstraintExtraction
        {
            LaunchBodyName = "Kerbin",
            Constraints = new List<PhaseConstraint>
            {
                new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = "Duna", PeriodSeconds = 100.0 },
                new PhaseConstraint { Kind = ConstraintKind.Orbital, BodyName = "Duna", PeriodSeconds = 1.0e7, RelativeToParent = true },
            },
        };

        private static ReaimMissionPlan Plan() => new ReaimMissionPlan
        {
            Supported = true, LaunchBody = "Kerbin", TargetBody = "Duna", CommonAncestor = "Sun",
            RecordedArrivalUT = 1000.0,
        };

        private static readonly GhostPlaybackLogic.LoopCut LaunchCut =
            new GhostPlaybackLogic.LoopCut { StartUT = 200.0, LengthSeconds = 100.0 };
        private static readonly GhostPlaybackLogic.LoopCut DestCut =
            new GhostPlaybackLogic.LoopCut { StartUT = 1100.0, LengthSeconds = 200.0 };

        private static ArrivalHoldPlanner.ArrivalHoldResult Retry(
            ArrivalHoldPlanner.ArrivalHoldResult today, double cadence, double launchPeriod,
            out IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> all = null,
            TransitedBodyRotationMode mode = TransitedBodyRotationMode.Loose)
        {
            all = all ?? new List<GhostPlaybackLogic.LoopCut> { LaunchCut, DestCut };
            return MissionLoopUnitBuilder.RetryPlainHoldKeepingDestinationLoiterWhole(
                "Duna Lander", DunaLanding(), Plan(), today, all,
                new List<GhostPlaybackLogic.LoopCut> { LaunchCut }, mode, 350.0, 0.0, new DunaBodies(),
                cadence, 2000.0, launchPeriod, out cuts);
        }

        [Fact]
        public void Retry_DropsTheDestinationCut_AndTakesThePlainHold()
        {
            var all = new List<GhostPlaybackLogic.LoopCut> { LaunchCut, DestCut };
            // Today: the plain hold refuses the post-entry cut.
            Assert.False(ArrivalHoldPlanner.ComputeArrivalHold(DunaLanding().Constraints, "Duna", 1000.0,
                TransitedBodyRotationMode.Loose, 350.0, 0.0, all, new DunaBodies()).Applied);
            var r = Retry(ArrivalHoldPlanner.ArrivalHoldResult.None, 1.0e6, 21549.4, out var cuts, all);
            Assert.True(r.Applied);
            Assert.False(r.IsStationHold);
            Assert.Equal(100.0, r.AlignPeriodSeconds);
            // liveEntry = 350 + (1000 - 100) = 1250 -> W = (1000 - 1250) mod 100 = 50.
            Assert.Equal(50.0, r.HoldSeconds, 9);
            Assert.Single(cuts);
            Assert.Equal(LaunchCut.StartUT, cuts[0].StartUT);
        }

        [Fact]
        public void Retry_NoRoom_KeepsTodaysCutsAndNoHold_WithOneLine()
        {
            CaptureLog();
            var all = new List<GhostPlaybackLogic.LoopCut> { LaunchCut, DestCut };
            // compressedSpan 1900 + T 100 + launch 50 = 2050 > 2049.
            var r = Retry(ArrivalHoldPlanner.ArrivalHoldResult.None, 2049.0, 50.0, out var cuts, all);
            Assert.False(r.Applied);
            Assert.Same(all, cuts);
            Assert.Contains(logLines, l => l.Contains("[Reaim]") && l.Contains("whole-loiter hold declined")
                && l.Contains("reason=no-room") && l.Contains("shape=landing"));
            var fits = Retry(ArrivalHoldPlanner.ArrivalHoldResult.None, 2050.0, 50.0, out var cuts2, all);
            Assert.True(fits.Applied);
            Assert.Single(cuts2);
        }

        [Fact]
        public void Retry_LeavesEveryOtherUnitByteIdentical()
        {
            // An applied hold, no post-entry cut, Drop: today's answer and cuts unchanged.
            ArrivalHoldPlanner.ArrivalHoldResult applied = ArrivalHoldPlanner.ArrivalHoldResult.None;
            applied.Applied = true;
            applied.HoldSeconds = 7.0;
            var all = new List<GhostPlaybackLogic.LoopCut> { LaunchCut, DestCut };
            var r1 = Retry(applied, 1.0e6, double.NaN, out var c1, all);
            Assert.Equal(7.0, r1.HoldSeconds);
            Assert.Same(all, c1);

            var launchOnly = new List<GhostPlaybackLogic.LoopCut> { LaunchCut };
            var r2 = Retry(ArrivalHoldPlanner.ArrivalHoldResult.None, 1.0e6, double.NaN, out var c2, launchOnly);
            Assert.False(r2.Applied);
            Assert.Same(launchOnly, c2);

            var r3 = Retry(ArrivalHoldPlanner.ArrivalHoldResult.None, 1.0e6, double.NaN, out var c3, all,
                TransitedBodyRotationMode.Drop);
            Assert.False(r3.Applied);
            Assert.Same(all, c3);
        }

        // ------------------------------------------------------------------ W_0 exactly 0 (R8)

        /// <summary>
        /// Red before A2: an arrival whose window 0 is already aligned (W_0 exactly 0) carried no
        /// hold, so every later window landed off by the cadence's planet-day remainder. Now W_0
        /// is stored as one whole period: window 0 still waits 0 s, and every window 0..20 enters
        /// the SOI at the recorded rotation phase.
        /// </summary>
        [Fact]
        public void AlignedWindowZero_StoresAWholePeriod_AndEveryWindowStaysAligned()
        {
            var r = ArrivalHoldPlanner.ComputeArrivalHold(DunaLanding().Constraints, "Duna", 1000.0,
                TransitedBodyRotationMode.Loose, 0.0, 0.0, null, new DunaBodies());
            Assert.True(r.Applied, "an aligned window 0 still carries the hold");
            Assert.Equal(100.0, r.HoldSeconds);
            Assert.Equal(100.0, r.AlignPeriodSeconds);
            const double cadence = 12345.678;
            for (long n = 0; n <= LastCycle; n++)
            {
                double w = GhostPlaybackLogic.ComputePerLoopArrivalHoldSeconds(r.HoldSeconds, n, cadence, 100.0);
                Assert.True(w >= 0.0 && w < 100.0, "w" + n + ": " + w.ToString("R", IC));
                if (n == 0)
                    Assert.Equal(0.0, w);
                double entry = 0.0 + 1000.0 + n * cadence + w;
                double residual = DescentTriggerDirectPathHazardTests.WrapHalf(entry - 1000.0, 100.0);
                Assert.True(Math.Abs(residual) < 1e-6, "w" + n + ": " + residual.ToString("R", IC));
            }
        }

        [Fact]
        public void WholePeriodWhenAligned_OnlyMovesAnExactZero()
        {
            Assert.Equal(100.0, ArrivalHoldPlanner.WholePeriodWhenAligned(0.0, 100.0));
            Assert.Equal(1e-12, ArrivalHoldPlanner.WholePeriodWhenAligned(1e-12, 100.0));
            Assert.Equal(42.0, ArrivalHoldPlanner.WholePeriodWhenAligned(42.0, 100.0));
            Assert.Equal(0.0, ArrivalHoldPlanner.WholePeriodWhenAligned(0.0, double.NaN));
            Assert.Equal(0.0, ArrivalHoldPlanner.WholePeriodWhenAligned(0.0, 0.0));
            Assert.True(double.IsNaN(ArrivalHoldPlanner.WholePeriodWhenAligned(double.NaN, 100.0)));
        }

        // ------------------------------------------------------------------ fences

        /// <summary>Review F3: the committed moon-pass landing (duna-one-recorded) keeps today's
        /// rotation hold; ReaimLandingCensusTests pins every committed unit's hold.</summary>
        [Fact]
        public void DunaOne_MoonPassLanding_KeepsTodaysHold()
        {
            CaptureLog();
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("duna-one-recorded");
            Assert.Equal(65517.859, u.Unit.ArrivalAlignPeriodSeconds);
            Assert.True(u.Unit.ArrivalHoldSeconds > 0.0);
            Assert.DoesNotContain(logLines, l => l.Contains("whole-loiter hold"));
        }
    }
}
