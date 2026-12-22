using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Parsek;
using Parsek.MapRender;
using UnityEngine;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The playback-only conic over an unrecorded coast hole (todo REWATCH-COAST-THROUGH-BODY):
    /// synthetic Mun orbits sampled into two Absolute space sections with a hole of about 1.2
    /// periods, the builder's declines, the playback helper's same-reference contract and that
    /// nothing a bridge is built from is ever written.
    /// </summary>
    [Collection("Sequential")]
    public class UnrecordedCoastBridgeTests : IDisposable
    {
        private const double MunRadius = 200000.0;
        private const double MunMu = 6.5138398e10;
        private const double MunRotationPeriod = 138984.38;
        private const double MunInitialRotation = 230.0;
        private const double T0 = 3399200.0;
        private const double SectionSeconds = 60.0;
        private const double SampleStep = 0.25;

        private readonly List<string> logLines = new List<string>();

        public UnrecordedCoastBridgeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        internal static TrajectoryMath.BoundaryFrame.BodyRotation MunRotation()
        {
            return new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Mun",
                Radius = MunRadius,
                GravParameter = MunMu,
                RotationPeriod = MunRotationPeriod,
                InitialRotationDeg = MunInitialRotation,
                Rotates = true,
                FixedRotationAngleDeg = 0.0,
            };
        }

        private static UnrecordedCoastBridge.BridgeBody? MunOnly(string name)
        {
            if (name != "Mun")
                return null;
            return new UnrecordedCoastBridge.BridgeBody
            {
                Rotation = MunRotation(),
                InverseRotThresholdAltitude = 60000.0,
            };
        }

        private static readonly Func<string, UnrecordedCoastBridge.BridgeBody?> Bodies = MunOnly;

        // A conic in the stored element frame (z = polar axis): periapsis on +x rotated about x
        // by the inclination, velocity perpendicular in the orbit plane.
        private static TwoBodyOrbit MakeOrbit(double periapsisAltM, double apoapsisAltM, double inclinationDeg, double epoch)
        {
            double rp = MunRadius + periapsisAltM;
            double ra = MunRadius + apoapsisAltM;
            double a = 0.5 * (rp + ra);
            double vp = Math.Sqrt(MunMu * (2.0 / rp - 1.0 / a));
            double inc = inclinationDeg * Math.PI / 180.0;
            var pos = new Vector3d(rp, 0.0, 0.0);
            var vel = new Vector3d(0.0, vp * Math.Cos(inc), vp * Math.Sin(inc));
            Assert.True(TwoBodyOrbit.TryCreate(pos, vel, MunMu, epoch, out TwoBodyOrbit orbit));
            return orbit;
        }

        // A recorded sample of the conic: body-fixed lat / lon / alt of the same instant and the
        // inertial velocity in the lifted Y-up frame (what a vector in an inertial world reads).
        private static TrajectoryPoint Sample(TwoBodyOrbit orbit, double ut, string body = "Mun")
        {
            orbit.GetStateAtUT(ut, out Vector3d pos, out Vector3d vel);
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                pos, MunRotation(), ut, out double lat, out double lon, out double alt));
            Vector3d velYup = vel.xzy;
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = lat,
                longitude = lon,
                altitude = alt,
                rotation = new Quaternion(0f, 0f, 0f, 1f),
                velocity = new Vector3((float)velYup.x, (float)velYup.y, (float)velYup.z),
                bodyName = body,
                recordedGroundClearance = double.NaN,
            };
        }

        private static TrackSection Section(
            TwoBodyOrbit orbit, double startUT, double endUT,
            SegmentEnvironment env = SegmentEnvironment.ExoBallistic,
            ReferenceFrame frame = ReferenceFrame.Absolute,
            string body = "Mun")
        {
            var frames = new List<TrajectoryPoint>();
            for (double ut = startUT; ut <= endUT + 1e-9; ut += SampleStep)
                frames.Add(Sample(orbit, ut, body));
            return new TrackSection
            {
                environment = env,
                referenceFrame = frame,
                startUT = startUT,
                endUT = frames[frames.Count - 1].ut,
                frames = frames,
                source = TrackSectionSource.Background,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            };
        }

        private struct Fixture
        {
            public TwoBodyOrbit Orbit;
            public List<TrackSection> Sections;
            public double HoleStart;
            public double HoleEnd;
        }

        private static Fixture TwoSectionFixture(
            double periapsisAltM, double apoapsisAltM, double holePeriods = 1.2, double inclinationDeg = 20.0)
        {
            TwoBodyOrbit orbit = MakeOrbit(periapsisAltM, apoapsisAltM, inclinationDeg, T0);
            TrackSection a = Section(orbit, T0, T0 + SectionSeconds);
            double holeEnd = a.endUT + holePeriods * orbit.Period;
            TrackSection b = Section(orbit, holeEnd, holeEnd + SectionSeconds);
            return new Fixture
            {
                Orbit = orbit,
                Sections = new List<TrackSection> { a, b },
                HoleStart = a.endUT,
                HoleEnd = b.startUT,
            };
        }

        private static Recording RecordingOf(List<TrackSection> sections, string id = "rec-bridge")
        {
            var points = new List<TrajectoryPoint>();
            foreach (TrackSection s in sections)
                if (s.frames != null)
                    points.AddRange(s.frames);
            return new Recording
            {
                RecordingId = id,
                VesselName = "Bridge Test",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                Points = points,
                TrackSections = sections,
                OrbitSegments = new List<OrbitSegment>(),
            };
        }

        private static double RadiusAt(OrbitSegment segment, double ut)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, MunMu, out TwoBodyOrbit o));
            return o.GetPositionAtUT(ut).magnitude;
        }

        [Fact]
        public void CircularOrbit_HoleOfOnePointTwoPeriods_BridgeFollowsTheOrbit()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);

            List<UnrecordedCoastBridge.HoleResult> holes =
                UnrecordedCoastBridge.Scan(f.Sections, null, Bodies);

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(holes);
            Assert.True(hole.Built, "declined: " + hole.DeclineReason);
            Assert.Equal(f.HoleStart, hole.Segment.startUT);
            Assert.Equal(f.HoleEnd, hole.Segment.endUT);
            Assert.False(hole.Segment.isPredicted);
            Assert.Equal("Mun", hole.Segment.bodyName);
            Assert.InRange(hole.ResidualMeters, 0.0, 50.0);
            Assert.InRange(hole.ResidualMetersPerSecond, 0.0, 0.1);
            Assert.InRange(hole.PeriapsisAltitudeMeters, 29900.0, 30100.0);
            Assert.InRange(hole.ApoapsisAltitudeMeters, 29900.0, 30100.0);

            // The straight chord between the hole's ends passes through the Mun; the bridge
            // stays on the orbit radius over the whole hole.
            double expected = MunRadius + 30000.0;
            for (int k = 1; k < 20; k++)
            {
                double ut = f.HoleStart + (f.HoleEnd - f.HoleStart) * k / 20.0;
                Assert.InRange(RadiusAt(hole.Segment, ut), expected - 100.0, expected + 100.0);
            }
        }

        [Fact]
        public void EccentricOrbit_BridgeMatchesTheTrueOrbitInsideTheHole()
        {
            Fixture f = TwoSectionFixture(25000.0, 400000.0, holePeriods: 1.2, inclinationDeg: 75.0);

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(
                UnrecordedCoastBridge.Scan(f.Sections, null, Bodies));

            Assert.True(hole.Built, "declined: " + hole.DeclineReason);
            Assert.InRange(hole.ResidualMeters, 0.0, 200.0);
            Assert.InRange(hole.PeriapsisAltitudeMeters, 24000.0, 26000.0);
            Assert.InRange(hole.ApoapsisAltitudeMeters, 398000.0, 402000.0);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(hole.Segment, MunMu, out TwoBodyOrbit bridge));
            for (int k = 1; k < 20; k++)
            {
                double ut = f.HoleStart + (f.HoleEnd - f.HoleStart) * k / 20.0;
                double miss = (bridge.GetPositionAtUT(ut) - f.Orbit.GetPositionAtUT(ut)).magnitude;
                Assert.InRange(miss, 0.0, 500.0);
            }
        }

        [Fact]
        public void Declines_WhenASideIsInTheAtmosphere()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            TrackSection b = f.Sections[1];
            b.environment = SegmentEnvironment.Atmospheric;
            f.Sections[1] = b;

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(
                UnrecordedCoastBridge.Scan(f.Sections, null, Bodies));

            Assert.False(hole.Built);
            Assert.Equal(UnrecordedCoastBridge.DeclineNotExo, hole.DeclineReason);
        }

        [Fact]
        public void Declines_WhenTheBodyChangesAcrossTheHole()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            f.Sections[1] = Section(f.Orbit, f.HoleEnd, f.HoleEnd + SectionSeconds, body: "Kerbin");

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(
                UnrecordedCoastBridge.Scan(f.Sections, null, Bodies));

            Assert.False(hole.Built);
            Assert.Equal(UnrecordedCoastBridge.DeclineBodyChange, hole.DeclineReason);
        }

        [Fact]
        public void Declines_WhenASideIsRelative()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            TrackSection a = f.Sections[0];
            a.referenceFrame = ReferenceFrame.Relative;
            f.Sections[0] = a;

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(
                UnrecordedCoastBridge.Scan(f.Sections, null, Bodies));

            Assert.Equal(UnrecordedCoastBridge.DeclineNotAbsolute, hole.DeclineReason);
        }

        [Fact]
        public void Declines_WhenARelativeSectionLiesInTheHole()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            // An out-of-order Relative section overlapping the hole (the sections list is not
            // guaranteed sorted when a recorder appends late).
            double mid = 0.5 * (f.HoleStart + f.HoleEnd);
            f.Sections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                startUT = mid,
                endUT = mid + 10.0,
                frames = new List<TrajectoryPoint>(),
            });

            List<UnrecordedCoastBridge.HoleResult> holes = UnrecordedCoastBridge.Scan(f.Sections, null, Bodies);

            Assert.Equal(UnrecordedCoastBridge.DeclineRelativeSectionInHole, holes[0].DeclineReason);
        }

        [Fact]
        public void Declines_WhenARecordedOrbitSegmentLiesInTheHole()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            var recorded = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = f.HoleStart + 100.0, endUT = f.HoleStart + 500.0, bodyName = "Mun", semiMajorAxis = 230000.0 },
            };

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(
                UnrecordedCoastBridge.Scan(f.Sections, recorded, Bodies));

            Assert.Equal(UnrecordedCoastBridge.DeclineOrbitSegmentInHole, hole.DeclineReason);
        }

        [Fact]
        public void Declines_WhenTheSectionBeforeHasOneFrame()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            TrackSection a = f.Sections[0];
            a.frames = new List<TrajectoryPoint> { a.frames[a.frames.Count - 1] };
            f.Sections[0] = a;

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(
                UnrecordedCoastBridge.Scan(f.Sections, null, Bodies));

            Assert.Equal(UnrecordedCoastBridge.DeclineSingleFrame, hole.DeclineReason);
        }

        [Fact]
        public void Declines_WhenTheFarSideIsOffTheCoast()
        {
            // The vessel burned in the hole: the section after it flies a raised orbit, so the
            // coast propagated from the near side misses it.
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            TwoBodyOrbit raised = MakeOrbit(30000.0, 60000.0, 20.0, T0);
            f.Sections[1] = Section(raised, f.HoleEnd, f.HoleEnd + SectionSeconds);

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(
                UnrecordedCoastBridge.Scan(f.Sections, null, Bodies));

            Assert.False(hole.Built);
            Assert.Equal(UnrecordedCoastBridge.DeclineResidualTooLarge, hole.DeclineReason);
            Assert.True(hole.ResidualMeters > UnrecordedCoastBridge.PositionResidualFloorMeters);
        }

        [Fact]
        public void Declines_WhenTheBodyDoesNotResolve()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);

            UnrecordedCoastBridge.HoleResult hole = Assert.Single(
                UnrecordedCoastBridge.Scan(f.Sections, null, _ => null));

            Assert.Equal(UnrecordedCoastBridge.DeclineBodyUnavailable, hole.DeclineReason);
        }

        [Fact]
        public void ShortGap_IsNotAHole()
        {
            TwoBodyOrbit orbit = MakeOrbit(30000.0, 30000.0, 20.0, T0);
            TrackSection a = Section(orbit, T0, T0 + SectionSeconds);
            TrackSection b = Section(orbit, a.endUT + 5.0, a.endUT + 5.0 + SectionSeconds);
            var sections = new List<TrackSection> { a, b };

            Assert.Empty(UnrecordedCoastBridge.Scan(sections, null, Bodies));
            Assert.Equal(UnrecordedCoastBridge.DeclineGapTooShort,
                UnrecordedCoastBridge.EvaluateHole(sections, 0, null, Bodies).DeclineReason);
        }

        [Fact]
        public void HoleFloor_IsTheAnalyzerUncoveredSpanTolerance()
        {
            Assert.Equal(Parsek.Analyzer.Rules.Inv2NoDoubleCover.UncoveredSpanToleranceSeconds,
                UnrecordedCoastBridge.MinHoleSeconds);
        }

        [Fact]
        public void PlaybackOrbitSegments_NoHole_ReturnsTheRecordedListItself()
        {
            TwoBodyOrbit orbit = MakeOrbit(30000.0, 30000.0, 20.0, T0);
            TrackSection a = Section(orbit, T0, T0 + SectionSeconds);
            TrackSection b = Section(orbit, a.endUT, a.endUT + SectionSeconds);
            Recording rec = RecordingOf(new List<TrackSection> { a, b });

            Assert.Same(rec.OrbitSegments, CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies));
            Assert.Null(CoastBridgePlayback.Bridges(rec, Bodies));
            Assert.False(CoastBridgePlayback.TryGetBridgeAtUT(rec, a.endUT + 1.0, Bodies, out _, out _));
        }

        [Fact]
        public void PlaybackOrbitSegments_DeclinedHole_ReturnsTheRecordedListItself()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            TrackSection b = f.Sections[1];
            b.environment = SegmentEnvironment.Atmospheric;
            f.Sections[1] = b;
            Recording rec = RecordingOf(f.Sections);

            Assert.Same(rec.OrbitSegments, CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies));
        }

        [Fact]
        public void PlaybackOrbitSegments_WithHole_AddsTheBridgeSortedAndLeavesTheRecordingAlone()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            Recording rec = RecordingOf(f.Sections);
            var early = new OrbitSegment { startUT = T0 - 500.0, endUT = T0 - 100.0, bodyName = "Mun", semiMajorAxis = 230000.0 };
            rec.OrbitSegments.Add(early);

            List<OrbitSegment> playback = CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies);

            Assert.NotSame(rec.OrbitSegments, playback);
            Assert.Equal(2, playback.Count);
            Assert.Equal(early.startUT, playback[0].startUT);
            Assert.Equal(f.HoleStart, playback[1].startUT);
            Assert.Single(rec.OrbitSegments);
            Assert.Equal(2, rec.TrackSections.Count);

            Assert.True(CoastBridgePlayback.TryGetBridgeAtUT(
                rec, 0.5 * (f.HoleStart + f.HoleEnd), Bodies, out OrbitSegment bridge, out int index));
            Assert.Equal(0, index);
            Assert.Equal(f.HoleEnd, bridge.endUT);
            // The next section owns its own first instant.
            Assert.False(CoastBridgePlayback.TryGetBridgeAtUT(rec, f.HoleEnd, Bodies, out _, out _));
            Assert.True(CoastBridgePlayback.TryGetBridgeAtUT(rec, f.HoleStart, Bodies, out _, out _));

            // A second read is the cached list.
            Assert.Same(playback, CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies));
        }

        [Fact]
        public void PhaseFactory_BridgedOverride_IsNotAReaim_ForAParentAnchoredChild()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            Recording rec = RecordingOf(f.Sections);
            rec.ParentAnchorRecordingId = "parent-rec";
            rec.IsDebris = false;
            List<OrbitSegment> playback = CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies);
            Assert.NotSame(rec.OrbitSegments, playback);
            double mid = 0.5 * (f.HoleStart + f.HoleEnd);

            logLines.Clear();
            PhaseChain chain = PhaseFactory.BuildPhaseChain(
                rec, committedIndex: 0, instanceKey: 0, T0, f.HoleEnd + SectionSeconds,
                faithfulFallback: false, surface: null,
                orbitSegmentsOverride: playback, reaimAncestorBody: null,
                overrideIsCoastBridge: true);

            Assert.DoesNotContain(logLines, l => l.Contains("handed a re-aimed segment override"));
            Assert.Contains(logLines, l => l.Contains("factory chain rec=rec-bridge") && l.Contains("reaimed=False"));
            Assert.Contains(chain.Phases, p => p.StartUt <= mid && mid < p.EndUt
                && p.ResolveTreatment() == Treatment.StockConic);

            // Without the flag the same list still reads as a re-aim (the guard it replaces).
            logLines.Clear();
            PhaseFactory.BuildPhaseChain(
                rec, committedIndex: 0, instanceKey: 0, T0, f.HoleEnd + SectionSeconds,
                faithfulFallback: false, surface: null,
                orbitSegmentsOverride: playback, reaimAncestorBody: null);
            Assert.Contains(logLines, l => l.Contains("handed a re-aimed segment override"));
        }

        // A decoupled lander or probe is drawn on the bridge like any other ship; a hole whose
        // bridge is declined, and the hole's far side, keep their old answer.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ParentAnchoredChild_InsideABridgedHole_IsNotRetired(bool bridged)
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            if (!bridged)
                f.Sections[0].frames.RemoveRange(0, f.Sections[0].frames.Count - 1);
            Recording rec = RecordingOf(f.Sections);
            rec.ParentAnchorRecordingId = "parent";
            double midHole = 0.5 * (f.HoleStart + f.HoleEnd);
            Assert.Equal(bridged, CoastBridgePlayback.TryGetBridgeAtUT(rec, midHole, Bodies, out _, out _));

            bool retired = GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                rec, midHole, out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic);

            Assert.Equal(!bridged, retired);
            if (bridged)
                Assert.Equal(DebrisRelativePlaybackPolicy.CoveredByCoastBridgeReason, diagnostic.Reason);
            Assert.Equal(!bridged, GhostPlaybackEngine.ShouldSkipRecordedRelativeResolverForAuthoredFrameGap(
                rec, midHole, out _));
            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                rec, rec.TrackSections[1].endUT + 100.0));
        }

        [Fact]
        public void NonRecordingTrajectory_GetsNoBridge()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            var traj = new MockTrajectory { TrackSections = f.Sections, OrbitSegments = new List<OrbitSegment>() };

            Assert.Same(traj.OrbitSegments, CoastBridgePlayback.PlaybackOrbitSegments(traj, Bodies));
            Assert.False(CoastBridgePlayback.TryGetBridgeAtUT(
                traj, 0.5 * (f.HoleStart + f.HoleEnd), Bodies, out _, out _));
        }

        [Fact]
        public void BuildAndUse_WritesNothing_SidecarBytesUnchanged()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            Recording rec = RecordingOf(f.Sections);
            byte[] before = WriteSidecar(rec);
            int sectionCount = rec.TrackSections.Count;
            int segmentCount = rec.OrbitSegments.Count;

            List<OrbitSegment> playback = CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies);
            Assert.True(CoastBridgePlayback.TryGetBridgeAtUT(
                rec, 0.5 * (f.HoleStart + f.HoleEnd), Bodies, out _, out _));
            Assert.Single(playback);

            Assert.Equal(sectionCount, rec.TrackSections.Count);
            Assert.Equal(segmentCount, rec.OrbitSegments.Count);
            Assert.Equal(before, WriteSidecar(rec));
        }

        private static byte[] WriteSidecar(Recording rec)
        {
            string path = Path.Combine(Path.GetTempPath(),
                "parsek-coast-bridge-" + Guid.NewGuid().ToString("N") + ".prec");
            try
            {
                TrajectorySidecarBinary.Write(path, rec, sidecarEpoch: 1);
                return File.ReadAllBytes(path);
            }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            }
        }

        [Fact]
        public void Logs_BuiltOnce_AcrossRepeatedReads()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            Recording rec = RecordingOf(f.Sections, "rec-log-built");

            CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies);
            rec.CoastBridgeCache.Complete = false; // force a rebuild of the same content
            CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies);

            List<string> built = logLines.Where(l => l.Contains("[CoastBridge]")
                && l.Contains("Bridge built rec=rec-log-built body=Mun gap=[")).ToList();
            Assert.Single(built);
            Assert.Contains("gapS=", built[0]);
            Assert.Contains("periapsisAltM=", built[0]);
            Assert.Contains("residualMps=", built[0]);
        }

        [Fact]
        public void Logs_DeclinedWithItsReason()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            TwoBodyOrbit raised = MakeOrbit(30000.0, 60000.0, 20.0, T0);
            f.Sections[1] = Section(raised, f.HoleEnd, f.HoleEnd + SectionSeconds);
            Recording rec = RecordingOf(f.Sections, "rec-log-declined");

            CoastBridgePlayback.PlaybackOrbitSegments(rec, Bodies);

            Assert.Contains(logLines, l => l.Contains("[CoastBridge]")
                && l.Contains("Bridge declined rec=rec-log-declined gap=[")
                && l.Contains("reason=residual-too-large"));
        }

        [Fact]
        public void LogLines_AreCultureInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var hole = new UnrecordedCoastBridge.HoleResult
                {
                    BodyName = "Mun",
                    StartUT = 3399384.7433,
                    EndUT = 3402683.6017,
                    PeriapsisAltitudeMeters = 28123.4,
                    ApoapsisAltitudeMeters = 31234.5,
                    ResidualMeters = 12.3,
                    ResidualMetersPerSecond = 0.0123,
                    DeclineReason = "residual-too-large",
                };
                Assert.Equal(
                    "Bridge built rec=r1 body=Mun gap=[3399384.74,3402683.60] gapS=3298.9 periapsisAltM=28123 apoapsisAltM=31235 residualM=12 residualMps=0.01",
                    UnrecordedCoastBridge.FormatBuiltLine("r1", hole));
                Assert.Equal(
                    "Bridge declined rec=r1 gap=[3399384.74,3402683.60] reason=residual-too-large",
                    UnrecordedCoastBridge.FormatDeclinedLine("r1", hole));
                Assert.Equal("Flight ghost on bridge rec=r1 ut=3400000.5 altM=30001",
                    UnrecordedCoastBridge.FormatFlightGhostLine("r1", 3400000.49, 30001.2));
                Assert.Equal("Map uses bridge rec=r1 site=director",
                    UnrecordedCoastBridge.FormatMapUseLine("r1", CoastBridgePlayback.SiteDirector));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void NoteMapUse_LogsRateLimitedPerRecordingAndSite()
        {
            CoastBridgePlayback.NoteMapUse("rec-map", CoastBridgePlayback.SitePolyline);
            CoastBridgePlayback.NoteMapUse("rec-map", CoastBridgePlayback.SitePolyline);
            CoastBridgePlayback.NoteMapUse("rec-map", CoastBridgePlayback.SiteLifecycle);
            CoastBridgePlayback.NoteFlightGhostOnBridge("rec-map", 3400000.0, 30000.0);

            Assert.Single(logLines, l => l.Contains("Map uses bridge rec=rec-map site=polyline"));
            Assert.Single(logLines, l => l.Contains("Map uses bridge rec=rec-map site=lifecycle"));
            Assert.Single(logLines, l => l.Contains("Flight ghost on bridge rec=rec-map ut=3400000.0 altM=30000"));
        }

        [Fact]
        public void CacheKey_IgnoresFramesAppendedToTheLastSection()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            long before = UnrecordedCoastBridge.ComputeKey(f.Sections, null);
            TrackSection b = f.Sections[1];
            b.frames.Add(Sample(f.Orbit, b.endUT + SampleStep));
            b.endUT += SampleStep;
            f.Sections[1] = b;

            Assert.Equal(before, UnrecordedCoastBridge.ComputeKey(f.Sections, null));

            TrackSection a = f.Sections[0];
            a.endUT += 1.0;
            f.Sections[0] = a;
            Assert.NotEqual(before, UnrecordedCoastBridge.ComputeKey(f.Sections, null));
        }

        [Fact]
        public void MergeForPlayback_SortsByStartAndKeepsTheRecordedReferenceWithoutBridges()
        {
            var recorded = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 10, endUT = 20 },
                new OrbitSegment { startUT = 100, endUT = 200 },
            };
            Assert.Same(recorded, UnrecordedCoastBridge.MergeForPlayback(recorded, null));
            Assert.Same(recorded, UnrecordedCoastBridge.MergeForPlayback(recorded, new List<OrbitSegment>()));

            List<OrbitSegment> merged = UnrecordedCoastBridge.MergeForPlayback(
                recorded, new List<OrbitSegment> { new OrbitSegment { startUT = 30, endUT = 90 } });
            Assert.Equal(new[] { 10.0, 30.0, 100.0 }, merged.Select(s => s.startUT).ToArray());
            Assert.Equal(2, recorded.Count);
        }

        [Fact]
        public void ChainSignatureKey_BridgeCountChangesTheKey()
        {
            Fixture f = TwoSectionFixture(30000.0, 30000.0);
            Recording rec = RecordingOf(f.Sections);
            var zero = ShadowRenderDriver.ChainSignatureKey.Of(rec, 0.0, 1.0, -1, 0);
            var one = ShadowRenderDriver.ChainSignatureKey.Of(rec, 0.0, 1.0, -1, 1);

            Assert.True(zero.Matches(ShadowRenderDriver.ChainSignatureKey.Of(rec, 0.0, 1.0, -1, 0)));
            Assert.False(zero.Matches(one));
        }

        [Fact]
        public void SegmentStoredFrame_RoundTripsTheConic()
        {
            TwoBodyOrbit orbit = MakeOrbit(25000.0, 400000.0, 75.0, T0);
            OrbitSegment segment = BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Mun", T0, T0 + 100.0);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, MunMu, out TwoBodyOrbit back));

            for (int k = 0; k < 10; k++)
            {
                double ut = T0 + k * orbit.Period / 10.0;
                Assert.InRange((back.GetPositionAtUT(ut) - orbit.GetPositionAtUT(ut)).magnitude, 0.0, 1e-3);
            }
            Assert.False(segment.isPredicted);
        }
    }
}
