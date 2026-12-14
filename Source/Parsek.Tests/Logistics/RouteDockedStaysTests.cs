using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The docked-stay reader (plan-route-instant-docks.md step 1a): which stays a run holds,
    /// what each row of the plan's section 4 table keeps of them, every "cannot tell" reason,
    /// and the build's one log line. Synthetic trees: a transport docks at stop A (the stay
    /// read), flies a leg, and docks at stop B (the last stop, outside the run).
    /// </summary>
    [Collection("Sequential")]
    public class RouteDockedStaysTests : IDisposable
    {
        private const double KerbinMu = 3.5316e12;
        private const double MunDay = 138984.38;
        private const string Kerbin = "Kerbin";
        private const string Mun = "Mun";

        private readonly List<string> logLines = new List<string>();

        public RouteDockedStaysTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
        }

        public void Dispose()
        {
            MissionStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // Builders
        // ------------------------------------------------------------------

        private static RouteConnectionWindow Window(string id, double dock, double undock, string body, bool surface)
        {
            return new RouteConnectionWindow
            {
                WindowId = id,
                DockUT = dock,
                UndockUT = undock,
                TransferKind = RouteConnectionKind.DockingPort,
                EndpointAtDock = body == null ? (RouteEndpoint?)null : new RouteEndpoint
                {
                    VesselPersistentId = 100,
                    BodyName = body,
                    IsSurface = surface
                }
            };
        }

        private static Recording Rec(string id, string chainId = null, int chainIndex = -1)
        {
            return new Recording { RecordingId = id, ChainId = chainId, ChainIndex = chainIndex };
        }

        private static TrackSection Section(SegmentEnvironment env, double start, double end,
            ReferenceFrame frame = ReferenceFrame.Absolute)
        {
            return new TrackSection { environment = env, referenceFrame = frame, startUT = start, endUT = end };
        }

        private static OrbitSegment Segment(string body, double sma, double start, double end, double ecc = 0.001)
        {
            return new OrbitSegment
            {
                bodyName = body,
                semiMajorAxis = sma,
                eccentricity = ecc,
                startUT = start,
                endUT = end
            };
        }

        private static RouteAnalysisStop Stop(RouteConnectionWindow w, Recording carrier, double delivered = 10.0)
        {
            return new RouteAnalysisStop
            {
                ConnectionWindow = w,
                EndpointAtDock = w.EndpointAtDock ?? default(RouteEndpoint),
                DockUT = w.DockUT,
                SourceRecording = carrier,
                ResourceDeliveryManifest = delivered > 0.0
                    ? new Dictionary<string, double> { { "LiquidFuel", delivered } }
                    : null
            };
        }

        /// <summary>The shared shape: a launch, a stay at A on <c>dockA</c>, a leg <c>legB</c>,
        /// the last stop B on <c>dockB</c>. Every recording is on the source path (no active
        /// leaf), as the analysis reads a tree whose player switched away.</summary>
        private sealed class Shape
        {
            public RecordingTree Tree = new RecordingTree { Id = "tree", RootRecordingId = "launch" };
            public Recording Launch = Rec("launch");
            public Recording DockA = Rec("dockA");
            public Recording LegB = Rec("legB");
            public Recording DockB = Rec("dockB");
            public RouteConnectionWindow WindowA;
            public RouteConnectionWindow WindowB;
            public RouteAnalysisResult Analysis;
            public double SpanStart = 0.0;
            public double SpanEnd => WindowB.DockUT;

            public Shape(string bodyA, bool surfaceA, string bodyB, bool surfaceB,
                double dockA = 100.0, double undockA = 400.0, double dockB = 600.0)
            {
                WindowA = Window("dock-A", dockA, undockA, bodyA, surfaceA);
                WindowB = Window("dock-B", dockB, dockB + 50.0, bodyB, surfaceB);
                DockA.RouteConnectionWindows = new List<RouteConnectionWindow> { WindowA };
                DockB.RouteConnectionWindows = new List<RouteConnectionWindow> { WindowB };
                foreach (Recording r in new[] { Launch, DockA, LegB, DockB })
                    Tree.Recordings[r.RecordingId] = r;
                Analysis = new RouteAnalysisResult
                {
                    Status = RouteAnalysisStatus.Eligible,
                    SourceRecording = DockA,
                    ConnectionWindow = WindowA,
                    Stops = new List<RouteAnalysisStop> { Stop(WindowA, DockA), Stop(WindowB, DockB) }
                };
            }

            public List<RouteDockedStay> Read(Func<string, double> mu = null, Func<string, double> day = null)
            {
                return RouteBuilder.ReadDockedStays(Analysis, Tree, SpanStart, SpanEnd,
                    mu ?? (b => KerbinMu), day ?? (b => MunDay));
            }
        }

        private static double Period(double sma, double mu)
        {
            return 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / mu);
        }

        private static RouteDockedStay Single(List<RouteDockedStay> stays)
        {
            return Assert.Single(stays);
        }

        // ------------------------------------------------------------------
        // Section 4 rows
        // ------------------------------------------------------------------

        // catches: a landed stay whose rest drives on the ground keeping any of its time.
        [Fact]
        public void LandedStay_GroundRest_KeepsNothing()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            s.DockA.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, 100.0, 400.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));

            RouteDockedStay stay = Single(s.Read());

            Assert.Equal(0, stay.StopIndex);
            Assert.Equal("dock-A", stay.WindowId);
            Assert.Equal(300.0, stay.StaySeconds, 6);
            Assert.True(stay.Landed);
            Assert.Equal(Kerbin, stay.BodyName);
            Assert.True(double.IsNaN(stay.OrbitPeriodSeconds));
            Assert.True(stay.CargoMoved);
            Assert.Equal(RouteDockedStayRest.Ground, stay.Rest);
            Assert.True(stay.RestLands);
            Assert.Equal(RouteDockedStays.RowLandedGround, stay.Row);
            Assert.True(stay.IsTold);
            Assert.Equal(0.0, stay.KeptSeconds);
        }

        // catches: a landed stay before a climb to orbit cut by anything but whole body days.
        [Fact]
        public void LandedStay_RestReachesOrbit_KeepsUnderOneBodyDay()
        {
            var s = new Shape(Mun, true, Mun, true, dockA: 100.0, undockA: 100.0 + 2.5 * MunDay,
                dockB: 100.0 + 2.5 * MunDay + 5000.0);
            double undock = s.WindowA.UndockUT;
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, undock, undock + 4000.0));
            s.LegB.OrbitSegments.Add(Segment(Mun, 250000.0, undock + 100.0, undock + 3000.0));

            RouteDockedStay stay = Single(s.Read(mu: b => 6.5138398e10));

            Assert.Equal(RouteDockedStayRest.Orbit, stay.Rest);
            Assert.True(stay.RestLands);
            Assert.Equal(RouteDockedStays.RowLandedOrbit, stay.Row);
            Assert.True(stay.IsTold);
            Assert.Equal(0.5 * MunDay, stay.KeptSeconds, 3);
        }

        // catches: a landed stay before a station meeting read as a number step 1a cannot give.
        [Fact]
        public void LandedStay_LaterStopInOrbit_CannotTellStationSearch()
        {
            var s = new Shape(Kerbin, true, Kerbin, false);
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 400.0, 600.0));

            RouteDockedStay stay = Single(s.Read());

            Assert.Equal(RouteDockedStayRest.MeetsOrbitStop, stay.Rest);
            Assert.Equal(RouteDockedStays.RowLandedStation, stay.Row);
            Assert.Equal(RouteDockedStays.ReasonStationSearch, stay.Reason);
            Assert.True(double.IsNaN(stay.KeptSeconds));
        }

        // catches: a station stay cut by anything but whole station orbits, or its period read
        // from anything but the recorded orbit segments of the combined vessel.
        [Fact]
        public void StationStay_KeepsUnderOneStationOrbit()
        {
            const double sma = 700000.0;
            double period = Period(sma, KerbinMu);
            double stay = 3.0 * period + 123.0;
            var s = new Shape(Kerbin, false, Kerbin, false, dockA: 1000.0, undockA: 1000.0 + stay,
                dockB: 1000.0 + stay + 2000.0);
            s.DockA.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 1000.0, 1000.0 + stay,
                ReferenceFrame.OrbitalCheckpoint));
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma, 1100.0, 1000.0 + stay - 10.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoPropulsive, 1000.0 + stay, 1000.0 + stay + 2000.0));

            RouteDockedStay read = Single(s.Read());

            Assert.False(read.Landed);
            Assert.Equal(period, read.OrbitPeriodSeconds, 6);
            Assert.Equal(RouteDockedStayRest.MeetsOrbitStop, read.Rest);
            Assert.False(read.RestLands);
            Assert.Equal(RouteDockedStays.RowStation, read.Row);
            Assert.True(read.IsTold);
            Assert.Equal(123.0, read.KeptSeconds, 3);
        }

        // catches: a stay before the run leaves the body read as a number (step 4's window).
        [Fact]
        public void StationStay_RestLeavesTheBody_CannotTellTransferWindow()
        {
            var s = new Shape(Kerbin, false, Mun, true);
            s.DockA.OrbitSegments.Add(Segment(Kerbin, 700000.0, 110.0, 390.0));
            s.LegB.OrbitSegments.Add(Segment(Mun, 300000.0, 450.0, 550.0));

            RouteDockedStay stay = Single(s.Read());

            Assert.Equal(RouteDockedStayRest.LeavesBody, stay.Rest);
            Assert.Equal(RouteDockedStays.RowTransfer, stay.Row);
            Assert.Equal(RouteDockedStays.ReasonTransferWindow, stay.Reason);
        }

        // catches: a landed stay before a flight to another body read as ground or orbit.
        [Fact]
        public void LandedStay_RestLeavesTheBody_CannotTellTransferWindow()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            s.LegB.Points.Add(new TrajectoryPoint { ut = 500.0, bodyName = Mun });

            RouteDockedStay stay = Single(s.Read());

            Assert.Equal(RouteDockedStayRest.LeavesBody, stay.Rest);
            Assert.Equal(RouteDockedStays.ReasonTransferWindow, stay.Reason);
        }

        // catches: a station stay before a landing cut by whole station orbits, which moves
        // the landing site by the body's rotation over the cut.
        [Fact]
        public void StationStay_RestLands_CannotTellLandingAfterOrbit()
        {
            var s = new Shape(Kerbin, false, Kerbin, true);
            s.DockA.OrbitSegments.Add(Segment(Kerbin, 700000.0, 110.0, 390.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, 400.0, 550.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 550.0, 600.0));

            RouteDockedStay stay = Single(s.Read());

            Assert.True(stay.RestLands);
            Assert.Equal(RouteDockedStays.RowStation, stay.Row);
            Assert.Equal(RouteDockedStays.ReasonLandingAfterOrbit, stay.Reason);
            Assert.False(double.IsNaN(stay.OrbitPeriodSeconds));
        }

        // ------------------------------------------------------------------
        // Cannot tell
        // ------------------------------------------------------------------

        // catches: a window with no undock read as a stay of NaN seconds with a row.
        [Fact]
        public void NonFiniteWindow_CannotTell()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            s.WindowA.UndockUT = double.NaN;

            RouteDockedStay stay = Single(s.Read());

            Assert.Equal(RouteDockedStays.ReasonWindowNonFinite, stay.Reason);
            Assert.Equal(RouteDockedStays.RowNone, stay.Row);
        }

        // catches: a stay reaching across the run's start or end read as wholly inside it.
        [Fact]
        public void StayAcrossARunEnd_CannotTell()
        {
            var start = new Shape(Kerbin, true, Kerbin, true);
            start.SpanStart = 200.0;
            Assert.Equal(RouteDockedStays.ReasonStraddlesRunStart, Single(start.Read()).Reason);

            var end = new Shape(Kerbin, true, Kerbin, true, dockA: 100.0, undockA: 700.0, dockB: 600.0);
            Assert.Equal(RouteDockedStays.ReasonStraddlesRunEnd, Single(end.Read()).Reason);
        }

        // catches: a stop with no body read as landed or orbiting somewhere.
        [Fact]
        public void NoBody_CannotTell()
        {
            var s = new Shape(null, true, Kerbin, true);
            Assert.Equal(RouteDockedStays.ReasonBodyUnknown, Single(s.Read()).Reason);
        }

        // catches: a landed endpoint whose recording flew during the stay, or an orbiting one
        // whose recording sat on the ground, read as told.
        [Fact]
        public void PlaceContradictedByTheRecording_CannotTell()
        {
            var landed = new Shape(Kerbin, true, Kerbin, true);
            landed.DockA.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 150.0, 200.0));
            Assert.Equal(RouteDockedStays.ReasonPiecesDisagree, Single(landed.Read()).Reason);

            var orbit = new Shape(Kerbin, false, Kerbin, false);
            orbit.DockA.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, 150.0, 200.0));
            Assert.Equal(RouteDockedStays.ReasonPiecesDisagree, Single(orbit.Read()).Reason);
        }

        // catches: two pieces of one stay on different orbits (or another body) averaged into
        // one period.
        [Fact]
        public void OrbitPiecesThatDisagree_CannotTell()
        {
            var sma = new Shape(Kerbin, false, Kerbin, false);
            sma.DockA.OrbitSegments.Add(Segment(Kerbin, 700000.0, 110.0, 200.0));
            sma.DockA.OrbitSegments.Add(Segment(Kerbin, 720000.0, 210.0, 390.0));
            Assert.Equal(RouteDockedStays.ReasonPiecesDisagree, Single(sma.Read()).Reason);

            var body = new Shape(Kerbin, false, Kerbin, false);
            body.DockA.OrbitSegments.Add(Segment(Mun, 700000.0, 110.0, 200.0));
            Assert.Equal(RouteDockedStays.ReasonPiecesDisagree, Single(body.Read()).Reason);
        }

        // catches: a stay cut by the optimizer losing its first piece: the chain sibling that
        // holds the earlier part is read with the window's carrier.
        [Fact]
        public void StayOverTwoChainPieces_ReadsBoth()
        {
            const double sma = 700000.0;
            var s = new Shape(Kerbin, false, Kerbin, false);
            Recording early = Rec("dockA-early", "chainA", 0);
            s.DockA.ChainId = "chainA";
            s.DockA.ChainIndex = 1;
            s.Tree.Recordings[early.RecordingId] = early;
            early.OrbitSegments.Add(Segment(Kerbin, sma, 110.0, 250.0));
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma * 1.01, 260.0, 390.0));

            Assert.Equal(RouteDockedStays.ReasonPiecesDisagree, Single(s.Read()).Reason);

            s.DockA.OrbitSegments.Clear();
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 400.0, 600.0));
            RouteDockedStay told = Single(s.Read());
            Assert.True(told.IsTold, told.Reason);
            Assert.Equal(Period(sma, KerbinMu), told.OrbitPeriodSeconds, 6);
        }

        // catches: an orbiting stay with no recorded orbit (focused, never on rails) given a
        // period from somewhere else.
        [Fact]
        public void OrbitStayWithoutSegments_CannotTellNoOrbitData()
        {
            var s = new Shape(Kerbin, false, Kerbin, false);
            s.DockA.Points.Add(new TrajectoryPoint { ut = 200.0, bodyName = Kerbin, velocity = new UnityEngine.Vector3(2200f, 0f, 0f) });
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 400.0, 600.0));

            Assert.Equal(RouteDockedStays.ReasonNoOrbitData, Single(s.Read()).Reason);
        }

        // catches: an escape or degenerate piece read as a closed orbit.
        [Fact]
        public void OpenOrbit_CannotTellOrbitNotClosed()
        {
            var s = new Shape(Kerbin, false, Kerbin, false);
            s.DockA.OrbitSegments.Add(Segment(Kerbin, -700000.0, 110.0, 390.0, ecc: 1.2));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 400.0, 600.0));

            Assert.Equal(RouteDockedStays.ReasonOrbitNotClosed, Single(s.Read()).Reason);
        }

        // catches: an unknown GM or day read as a period.
        [Fact]
        public void UnknownBodyData_CannotTellPeriodUnknown()
        {
            var orbit = new Shape(Kerbin, false, Kerbin, false);
            orbit.DockA.OrbitSegments.Add(Segment(Kerbin, 700000.0, 110.0, 390.0));
            orbit.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 400.0, 600.0));
            Assert.Equal(RouteDockedStays.ReasonPeriodUnknown, Single(orbit.Read(mu: b => double.NaN)).Reason);

            var landed = new Shape(Mun, true, Mun, true);
            landed.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 400.0, 600.0));
            Assert.Equal(RouteDockedStays.ReasonPeriodUnknown, Single(landed.Read(day: b => 0.0)).Reason);
        }

        // catches: a body lookup that throws (no live game) failing the build or read as data.
        [Fact]
        public void LookupThatThrows_CannotTellLookupFailed()
        {
            var orbit = new Shape(Kerbin, false, Kerbin, false);
            orbit.DockA.OrbitSegments.Add(Segment(Kerbin, 700000.0, 110.0, 390.0));
            orbit.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 400.0, 600.0));
            Assert.Equal(RouteDockedStays.ReasonLookupFailed,
                Single(orbit.Read(mu: b => throw new InvalidOperationException("no game"))).Reason);

            var landed = new Shape(Mun, true, Mun, true);
            landed.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 400.0, 600.0));
            Assert.Equal(RouteDockedStays.ReasonLookupFailed,
                Single(landed.Read(day: b => throw new InvalidOperationException("no game"))).Reason);
        }

        // catches: a stay whose rest has no recorded flight (no sidecars) read as ground.
        [Fact]
        public void NothingRecordedAfterTheUndock_CannotTellRestUnread()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            RouteDockedStay stay = Single(s.Read());
            Assert.Equal(RouteDockedStayRest.Unknown, stay.Rest);
            Assert.Equal(RouteDockedStays.ReasonRestUnread, stay.Reason);
        }

        // catches: a later stop with no endpoint read as ground.
        [Fact]
        public void LaterStopWithoutEndpoint_CannotTellRestUnread()
        {
            var s = new Shape(Kerbin, true, null, true);
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));
            Assert.Equal(RouteDockedStays.ReasonRestUnread, Single(s.Read()).Reason);
        }

        // ------------------------------------------------------------------
        // Which stays are inside the run
        // ------------------------------------------------------------------

        // catches: the last stop's stay or a start depot's stay listed as inside the run (a
        // trimmed route: a Stop start whose depot undock is the run's start).
        [Fact]
        public void StopStart_TheStartDepotAndTheLastStopAreNotListed()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            Recording depot = Rec("depot");
            RouteConnectionWindow origin = Window("dock-O", -500.0, 50.0, Kerbin, true);
            depot.RouteConnectionWindows = new List<RouteConnectionWindow> { origin };
            s.Tree.Recordings[depot.RecordingId] = depot;
            s.Analysis.StartKind = RouteStartKind.Stop;
            s.SpanStart = origin.UndockUT;
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));

            List<RouteDockedStay> stays = s.Read();

            RouteDockedStay stay = Assert.Single(stays);
            Assert.Equal("dock-A", stay.WindowId);

            // A start window carried in the stops is still the start depot.
            s.Analysis.Stops.Insert(0, Stop(origin, depot));
            Assert.Equal("dock-A", Assert.Single(s.Read()).WindowId);
        }

        // catches: a dock the analysis dropped (no cargo moved) missing from the stays, or
        // read as moving cargo.
        [Fact]
        public void DockWithoutCargo_IsListedAndSaysSo()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));
            Recording dockC = Rec("dockC");
            dockC.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                Window("dock-C", 450.0, 500.0, Kerbin, true)
            };
            s.Tree.Recordings[dockC.RecordingId] = dockC;
            s.Analysis.Stops[0] = Stop(s.WindowA, s.DockA, delivered: 0.0);

            List<RouteDockedStay> stays = s.Read();

            Assert.Equal(2, stays.Count);
            Assert.Equal("dock-A", stays[0].WindowId);
            Assert.Equal(0, stays[0].StopIndex);
            Assert.False(stays[0].CargoMoved);
            Assert.Equal("dock-C", stays[1].WindowId);
            Assert.Equal(-1, stays[1].StopIndex);
            Assert.False(stays[1].CargoMoved);
            Assert.Equal(RouteDockedStays.RowLandedGround, stays[1].Row);
        }

        // catches: a refused analysis or a one-stop run producing stays.
        [Fact]
        public void NoMiddleStop_NoStays()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            s.Analysis.Stops.RemoveAt(0);
            s.Tree.Recordings.Remove("dockA");
            Assert.Empty(s.Read());

            s.Analysis.Status = RouteAnalysisStatus.NoDeliveryManifest;
            Assert.Empty(RouteBuilder.ReadDockedStays(s.Analysis, s.Tree, 0.0, 600.0, null, null));
        }

        [Theory]
        [InlineData(300.0, 100.0, 0.0)]
        [InlineData(350.0, 100.0, 50.0)]
        [InlineData(99.0, 100.0, 99.0)]
        [InlineData(300.0, 0.0, double.NaN)]
        [InlineData(300.0, double.NaN, double.NaN)]
        public void KeptAfterWholePeriods_RemovesWholePeriodsOnly(double stay, double period, double expected)
        {
            double kept = RouteDockedStays.KeptAfterWholePeriods(stay, period);
            if (double.IsNaN(expected))
                Assert.True(double.IsNaN(kept));
            else
                Assert.Equal(expected, kept, 9);
        }

        [Theory]
        [InlineData(700000.0, KerbinMu)]
        [InlineData(250000.0, 6.5138398e10)]
        [InlineData(0.0, KerbinMu)]
        [InlineData(-5.0, KerbinMu)]
        [InlineData(700000.0, 0.0)]
        [InlineData(double.NaN, KerbinMu)]
        [InlineData(700000.0, double.PositiveInfinity)]
        public void OrbitalPeriod_MatchesTheReaimCompressor(double sma, double mu)
        {
            double mine = RouteDockedStays.OrbitalPeriod(sma, mu);
            double reaim = Parsek.Reaim.ReaimLoiterCompressor.OrbitalPeriod(sma, mu);
            if (double.IsNaN(reaim))
                Assert.True(double.IsNaN(mine));
            else
                Assert.Equal(reaim, mine, 9);
        }

        // ------------------------------------------------------------------
        // The log line
        // ------------------------------------------------------------------

        // catches: the line's numbers following the OS culture, or a stay field missing.
        [Fact]
        public void LogLine_CarriesEveryFieldInInvariantCulture()
        {
            var s = new Shape(Kerbin, true, Kerbin, true, dockA: 100.25, undockA: 400.5, dockB: 600.0);
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.5, 600.0));
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = RouteDockedStays.FormatLogLine("route-1", 0.5, 600.0, s.Read());

                Assert.Equal(
                    "Docked stays: id=route-1 spanStartUT=0.5 spanEndUT=600 stays=1 told=1 cannotTell=0 " +
                    "[stop=0 window=dock-A dock=100.25 undock=400.5 stay=300.25 at=landed body=Kerbin " +
                    "period=- cargo=yes rest=ground lands=yes row=landed-ground kept=0]",
                    line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // catches: an unbounded line on a run with many stops.
        [Fact]
        public void LogLine_IsBounded()
        {
            var stays = new List<RouteDockedStay>();
            for (int i = 0; i < RouteDockedStays.MaxLoggedStays + 3; i++)
                stays.Add(new RouteDockedStay { StopIndex = i, Reason = RouteDockedStays.ReasonRestUnread });

            string line = RouteDockedStays.FormatLogLine("r", 0.0, 1.0, stays);

            Assert.Contains("stays=11 told=0 cannotTell=11", line);
            Assert.Equal(RouteDockedStays.MaxLoggedStays, line.Split('[').Length - 1);
            Assert.EndsWith(" more=3", line);
            Assert.Contains("kept=cannot-tell:rest-unread", line);
        }

        // catches: a real build not writing the line, or a Trim window scratch build (Quiet,
        // inside a suppress scope) writing it.
        [Fact]
        public void BuildRoute_WritesOneLine_QuietPreviewWritesNone()
        {
            RecordingTree tree = RoverRelayCOracleTests.LoadTree();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, analysis.Status.ToString());

            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "relay-c", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true);
            Assert.Null(built.RejectReason);

            List<string> lines = logLines.Where(l => l.Contains("[Route]") && l.Contains("Docked stays:")).ToList();
            string line = Assert.Single(lines);
            Assert.Contains("id=relay-c", line);
            // The oracle tree is the .sfs node alone (no trajectory sidecars), so the stay at
            // rover B is found but its rest cannot be read.
            Assert.Contains("stays=1 ", line);
            Assert.Contains("window=dock-155.8200000000059-target-90564594", line);
            Assert.Contains("kept=cannot-tell:rest-unread", line);

            logLines.Clear();
            RouteTrimPreview preview = RouteTrimService.Preview(tree, null);
            Assert.True(preview.Eligible, preview.Refusal);
            Assert.DoesNotContain(logLines, l => l.Contains("Docked stays:"));
        }

        // ------------------------------------------------------------------
        // The committed harness fixture
        // ------------------------------------------------------------------

        private static string SavesRoot()
        {
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "harness", "fixtures", "saves"));
        }

        private static ConfigNode FindTreeNode(ConfigNode node, string treeId)
        {
            foreach (ConfigNode child in node.GetNodes())
            {
                if (child.name == "RECORDING_TREE" && child.GetValue("id") == treeId)
                    return child;
                ConfigNode found = FindTreeNode(child, treeId);
                if (found != null)
                    return found;
            }
            return null;
        }

        /// <summary>Tree C of <c>rover-relay-c-recorded</c> with every recording's text
        /// trajectory sidecar read back.</summary>
        private static RecordingTree LoadRelayFixture()
        {
            string save = Path.Combine(SavesRoot(), "rover-relay-c-recorded");
            ConfigNode root = ConfigNode.Load(Path.Combine(save, "persistent.sfs"));
            Assert.NotNull(root);
            ConfigNode treeNode = FindTreeNode(root, RoverRelayCOracleTests.TreeId);
            Assert.NotNull(treeNode);
            RecordingTree tree = RecordingTree.Load(treeNode);
            foreach (Recording rec in tree.Recordings.Values)
            {
                string prec = Path.Combine(save, "Parsek", "Recordings", rec.RecordingId + ".prec.txt");
                Assert.True(File.Exists(prec), prec);
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(ConfigNode.Load(prec), rec);
            }
            return tree;
        }

        // catches: the reader missing the 56.72 s stay at rover B on the committed ground relay
        // (the step 2 lane's fixture), or reading anything but "landed, ground rest, keep 0".
        [Fact]
        public void RoverRelayFixture_HoldsOneLandedGroundStayAtRoverB()
        {
            RecordingTree tree = LoadRelayFixture();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, analysis.Status.ToString());
            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "relay-c", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true);
            Route route = built.Route;
            Assert.NotNull(route);

            List<RouteDockedStay> stays = RouteBuilder.ReadDockedStays(analysis, tree,
                route.DispatchWindowEpochUT, route.RecordedDockUT, b => double.NaN, b => double.NaN);

            RouteDockedStay stay = Assert.Single(stays);
            Assert.Equal("dock-155.8200000000059-target-90564594", stay.WindowId);
            Assert.Equal(0, stay.StopIndex);
            Assert.Equal(56.72, stay.StaySeconds, 3);
            Assert.True(stay.Landed);
            Assert.Equal(Kerbin, stay.BodyName);
            Assert.True(stay.CargoMoved);
            Assert.Equal(RouteDockedStayRest.Ground, stay.Rest);
            Assert.Equal(RouteDockedStays.RowLandedGround, stay.Row);
            Assert.True(stay.IsTold, stay.Reason);
            Assert.Equal(0.0, stay.KeptSeconds);

            string line = Assert.Single(logLines, l => l.Contains("Docked stays:"));
            Assert.Contains("stays=1 told=1 cannotTell=0", line);
            Assert.Contains("row=landed-ground kept=0]", line);
        }

        // catches: the Stop start at rover B (lane RVR-24's trim) still listing the stay at
        // B, which is the start depot of that route and outside its run.
        [Fact]
        public void RoverRelayFixture_StopStartAtB_HasNoStayInsideTheRun()
        {
            RecordingTree tree = LoadRelayFixture();
            var trim = new RouteTrimChoice
            {
                Start = new RouteStartChoice
                {
                    Kind = RouteStartKind.Stop,
                    WindowId = "dock-155.8200000000059-target-90564594"
                }
            };
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, trim);
            Assert.True(analysis.IsEligible, analysis.Status + " " + analysis.TrimRefusalReason);
            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "relay-c-b", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true, trim: trim);
            Assert.NotNull(built.Route);

            Assert.Empty(RouteBuilder.ReadDockedStays(analysis, tree,
                built.Route.DispatchWindowEpochUT, built.Route.RecordedDockUT, null, null));
            Assert.Contains(logLines, l => l.Contains("Docked stays: id=relay-c-b") && l.Contains("stays=0 "));
        }
    }
}
