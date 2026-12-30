using System;
using System.Collections.Generic;
using System.Globalization;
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

        // rootPart names the vessel docked to (its root part flightID, launch-unique): two
        // windows with the same non-zero root are the same vessel to RouteVisits.MatchVessel,
        // different roots are different vessels, and no root on either side is "in doubt".
        private static RouteConnectionWindow Window(string id, double dock, double undock, string body, bool surface,
            uint rootPart = 0u)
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
                    RootPartUId = rootPart,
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
                double dockA = 100.0, double undockA = 400.0, double dockB = 600.0,
                uint rootA = 0u, uint rootB = 0u)
            {
                WindowA = Window("dock-A", dockA, undockA, bodyA, surfaceA, rootA);
                WindowB = Window("dock-B", dockB, dockB + 50.0, bodyB, surfaceB, rootB);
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

        // catches: a run that drove to the stop and flies away from it not told as one that may
        // start later, or one that flew there, came from another body or cannot be read told so.
        // before: g drive, h drive and a hop in the air, o an orbit, k an on-rails orbit, p an orbit
        // segment, m points at another body, - nothing, a air only, s a stop in orbit, u a stop with
        // no endpoint, G a stop on the ground.
        [Theory]
        [InlineData('g', "Ground")]
        [InlineData('h', "Ground")]
        [InlineData('G', "Ground")]
        [InlineData('o', "Flight")]
        [InlineData('k', "Flight")]
        [InlineData('p', "Flight")]
        [InlineData('m', "Flight")]
        [InlineData('s', "Flight")]
        [InlineData('u', "Unknown")]
        [InlineData('-', "Unknown")]
        [InlineData('a', "Unknown")]
        public void LandedStay_WhatTheRunDidBefore(char before, string expectedName)
        {
            var expected = (RouteDockedStayBefore)Enum.Parse(typeof(RouteDockedStayBefore), expectedName);
            foreach (char after in new[] { 's', 'o', 'b', 'g' })
            {
                var s = new Shape(Kerbin, true, after == 'b' ? Mun : Kerbin, after == 'o' || after == 'g' || after == 'b');
                Recording l = s.Launch;
                if (before != '-' && before != 'a')
                    l.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 0.0, 40.0));
                if (before == 'h' || before == 'a')
                    l.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, 40.0, 60.0));
                if (before == 'o')
                    l.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 40.0, 60.0));
                if (before == 'k')
                    l.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, 40.0, 60.0, ReferenceFrame.OrbitalCheckpoint));
                if (before == 'p')
                    l.OrbitSegments.Add(Segment(Kerbin, 700000.0, 40.0, 60.0));
                if (before == 'm')
                    l.Points.Add(new TrajectoryPoint { ut = 50.0, bodyName = Mun });
                if (before == 's' || before == 'u' || before == 'G')
                    l.RouteConnectionWindows = new List<RouteConnectionWindow>
                    { Window("earlier", 45.0, 55.0, before == 'u' ? null : Kerbin, before == 'G') };
                s.LegB.TrackSections.Add(Section(
                    after == 'g' ? SegmentEnvironment.SurfaceMobile : SegmentEnvironment.ExoBallistic, 400.0, 600.0));

                List<RouteDockedStay> stays = RouteDockedStays.ReadStored(
                    new List<RouteStop> { new RouteStop { RecordedDockUT = 100.0 }, new RouteStop { RecordedDockUT = 600.0 } },
                    s.Tree.Recordings, new List<string> { "launch", "dockA", "legB", "dockB" },
                    new List<RouteDrawnStretch> { Drawn(l, 0.0, 100.0), Drawn(s.LegB, 400.0, 600.0) },
                    0.0, 600.0, b => KerbinMu, b => MunDay);
                RouteDockedStay stay = stays.Single(x => x.DockUT == 100.0);

                Assert.Equal(expected, stay.Before);
                Assert.Equal(after != 'g', stay.FliesOn);
                bool lead = after != 'g' && expected == RouteDockedStayBefore.Ground;
                Assert.Equal(lead, stay.Row == RouteDockedStays.RowLandedLead);
                if (lead)
                {
                    Assert.True(stay.IsTold);
                    Assert.Equal(0.0, stay.KeptSeconds);
                }
                else if (after == 'g')
                {
                    Assert.Equal(RouteDockedStays.RowLandedGround, stay.Row);
                    Assert.Equal(0.0, stay.KeptSeconds);
                }
                Assert.Equal(after != 'g', RouteDockedStays.FormatLogLine("r", 0.0, 600.0, stays)
                    .Contains(" before=" + expected.ToString().ToLowerInvariant()));
            }
        }

        // catches: a station stay cut by anything but whole station orbits, or its period read
        // from anything but the recorded orbit segments of the combined vessel. The later
        // stop is at the SAME station (a re-dock the visit rule keeps apart, e.g. a claw
        // grab after a port dock), so whole station orbits keep the ship in phase with it.
        [Fact]
        public void StationStay_KeepsUnderOneStationOrbit()
        {
            const double sma = 700000.0;
            double period = Period(sma, KerbinMu);
            double stay = 3.0 * period + 123.0;
            var s = new Shape(Kerbin, false, Kerbin, false, dockA: 1000.0, undockA: 1000.0 + stay,
                dockB: 1000.0 + stay + 2000.0, rootA: 777u, rootB: 777u);
            s.DockA.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 1000.0, 1000.0 + stay,
                ReferenceFrame.OrbitalCheckpoint));
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma, 1100.0, 1000.0 + stay - 10.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoPropulsive, 1000.0 + stay, 1000.0 + stay + 2000.0));

            RouteDockedStay read = Single(s.Read());

            Assert.False(read.Landed);
            Assert.Equal(period, read.OrbitPeriodSeconds, 6);
            Assert.Equal(RouteDockedStayRest.MeetsOrbitStop, read.Rest);
            Assert.False(read.RestLands);
            Assert.False(read.RestMeetsOtherOrbitVessel);
            Assert.Equal(RouteDockedStays.RowStation, read.Row);
            Assert.True(read.IsTold);
            Assert.Equal(123.0, read.KeptSeconds, 3);
        }

        // catches: a run A to B to A whose docked wait at B is not handed to the station ladder, or
        // one handed over whose rest does something else too: a third station, B again after A, a
        // landing. A second dock at B on the way out of it changes nothing (whole laps of B's).
        [Theory]
        [InlineData("A", true)]
        [InlineData("BA", true)]
        [InlineData("AA", true)]
        [InlineData("B", false)]
        [InlineData("CA", false)]
        [InlineData("AC", false)]
        [InlineData("AB", false)]
        [InlineData("GA", false)]
        [InlineData("AG", false)]
        public void StationStay_BackToTheStartStation_IsTimedPerLaunch(string rest, bool returns)
        {
            const double sma = 700000.0;
            double period = Period(sma, KerbinMu);
            double undock = 1000.0 + 3.0 * period + 123.0;
            uint Root(char c) => c == 'B' ? 777u : c == 'A' ? 888u : c == 'C' ? 999u : 555u;
            double last = undock + 1000.0 * rest.Length;
            var s = new Shape(Kerbin, false, Kerbin, rest[rest.Length - 1] == 'G', dockA: 1000.0, undockA: undock,
                dockB: last, rootA: 777u, rootB: Root(rest[rest.Length - 1]));
            for (int i = 0; i < rest.Length - 1; i++)
                s.LegB.RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    Window("mid", undock + 1000.0 * (i + 1), undock + 1000.0 * (i + 1) + 50.0, Kerbin, rest[i] == 'G', Root(rest[i])),
                };
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma, 1010.0, undock - 10.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, undock, last));

            List<RouteDockedStay> stays = RouteDockedStays.ReadStored(
                new List<RouteStop> { new RouteStop { RecordedDockUT = 1000.0 }, new RouteStop { RecordedDockUT = last } },
                s.Tree.Recordings, new List<string> { "launch", "dockA", "legB", "dockB" },
                new List<RouteDrawnStretch> { Drawn(s.LegB, undock, last) }, 0.0, last,
                b => KerbinMu, b => MunDay, null, e => e.RootPartUId == 888u);

            RouteDockedStay stay = stays[0];
            Assert.Equal(returns, stay.ReturnsToStart);
            Assert.Equal(returns, stay.Row == RouteDockedStays.RowStationReturn);
            Assert.Equal(100u, stay.StationPid);
            Assert.Equal(3L, stay.WholeLaps);
            if (returns)
            {
                Assert.True(stay.IsTold);
                Assert.Equal(123.0, stay.KeptSeconds, 3);
            }
        }

        // catches: a run on from its destination to one other station read wrong: which later dock
        // is that station, and every shape the wait at the destination cannot be timed for told as
        // one it can. O: another body, U: a dock with no endpoint, D: a vessel that may be the
        // stay's own, N: a station with no launch guid, Z: with no pid; the flight to it, last
        // argument: g lands on the way, b leaves the body, - has no recorded flight. The log says when
        // the run docks again after it. Back at the start station first is the next stop too when a third
        // dock elsewhere follows; a run that ends with its way back has none.
        [Theory]
        [InlineData("C", 's', null)]
        [InlineData("BC", 's', null)]
        [InlineData("CC", 's', null)]
        [InlineData("CA", 's', null)]
        [InlineData("CB", 's', null)]
        [InlineData("AC", 's', null)]
        [InlineData("ABC", 's', null)]
        [InlineData("GC", 's', RouteDockedStays.NextStopOnSurface)]
        [InlineData("G", 's', RouteDockedStays.NextStopOnSurface)]
        [InlineData("O", 's', RouteDockedStays.NextStopOtherBody)]
        [InlineData("U", 's', RouteDockedStays.NextStopUnread)]
        [InlineData("D", 's', RouteDockedStays.NextStopInDoubt)]
        [InlineData("N", 's', RouteDockedStays.NextStationUnnamed)]
        [InlineData("Z", 's', RouteDockedStays.NextStationUnnamed)]
        [InlineData("C", 'g', RouteDockedStays.ReasonLandingAfterOrbit)]
        [InlineData("C", 'b', RouteDockedStays.ReasonTransferWindow)]
        [InlineData("C", '-', RouteDockedStays.ReasonRestUnread)]
        [InlineData("A", 's', "none")]
        [InlineData("AB", 's', null)]
        [InlineData("AA", 's', "none")]
        [InlineData("B", 's', "none")]
        // e: down to the base G after the last dock in orbit, where it can wait; g with it: on the way there.
        [InlineData("CG", 'e', null)]
        [InlineData("BCG", 'e', null)]
        [InlineData("CCG", 'e', null)]
        [InlineData("CAG", 'e', null)]
        [InlineData("AG", 'e', null)]
        [InlineData("CG", 'g', RouteDockedStays.ReasonLandingAfterOrbit)]
        [InlineData("CGC", 'g', RouteDockedStays.ReasonLandingAfterOrbit)]
        public void StationStay_TheNextStation_IsToldUnlessTheRunOnlyComesBack(string rest, char flight, string reason)
        {
            const double sma = 700000.0;
            double lap = Period(sma, KerbinMu);
            double undock = 1000.0 + 0.6 * lap, last = undock + 1000.0 * rest.Length;
            var s = new Shape(Kerbin, false, Kerbin, false, dockA: 1000.0, undockA: undock, dockB: last, rootA: 777u, rootB: 1u);
            s.LegB.RouteConnectionWindows = new List<RouteConnectionWindow>();
            s.DockB.RouteConnectionWindows.Clear();
            for (int i = 0; i < rest.Length; i++)
            {
                char c = rest[i];
                double dock = undock + 1000.0 * (i + 1);
                uint root = c == 'B' ? 777u : c == 'A' ? 888u : c == 'D' ? 0u : 999u;
                RouteConnectionWindow w = Window("rest" + i, dock, dock + 50.0, c == 'U' ? null : c == 'O' ? Mun : Kerbin, c == 'G', root);
                if (c != 'U')
                {
                    RouteEndpoint e = w.EndpointAtDock.Value;
                    e.VesselPersistentId = c == 'Z' ? 0u : c == 'D' ? 100u : 100u + root;
                    e.LaunchGuid = c == 'N' ? null : "guid-" + c;
                    w.EndpointAtDock = e;
                }
                (i == rest.Length - 1 ? s.DockB : s.LegB).RouteConnectionWindows.Add(w);
            }
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma, 1010.0, undock - 10.0));
            if (flight != '-')
                s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, undock, last));
            if (flight == 'g')
                s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, undock + 10.0, undock + 20.0));
            if (flight == 'e')
                s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, last - 500.0, last));
            if (flight == 'b')
                s.LegB.OrbitSegments.Add(Segment(Mun, 250000.0, undock + 10.0, undock + 20.0));

            RouteDockedStay stay = RouteDockedStays.ReadStored(
                new List<RouteStop> { new RouteStop { RecordedDockUT = 1000.0 }, new RouteStop { RecordedDockUT = last } },
                s.Tree.Recordings, new List<string> { "launch", "dockA", "legB", "dockB" },
                new List<RouteDrawnStretch> { Drawn(s.LegB, undock, last) }, 0.0, last,
                b => KerbinMu, b => MunDay, null, e => e.RootPartUId == 888u)[0];

            string line = RouteDockedStays.FormatLogLine("r", 0.0, last, new List<RouteDockedStay> { stay });
            if (reason == "none")
            {
                Assert.Null(stay.NextStation);
                Assert.DoesNotContain(" next=", line);
                return;
            }
            Assert.Equal(reason, stay.NextStation.Reason);
            Assert.False(stay.ReturnsToStart);
            uint there = rest[0] == 'A' ? 988u : 1099u;
            string next = " next=" + there + "@";
            Assert.Contains(reason == null ? next : " next=cannot-tell:" + reason, line);
            if (reason != null)
                return;
            Assert.Equal(there, stay.NextStation.StationPid);
            Assert.Equal("guid-" + (rest[0] == 'A' ? "A" : "C"), stay.NextStation.StationGuid);
            double dockThere = rest[0] != 'B' ? undock + 1000.0 : last;
            if (rest[0] == 'B' && flight == 'e')
                dockThere = undock + 2000.0;
            Assert.Equal(dockThere, stay.NextStation.DockUT);
            Assert.Equal(dockThere < last, stay.NextStation.MoreStopsAfter);
            Assert.Equal(dockThere < last, line.Contains(RouteDockedStays.MoreStops));
            Assert.Equal(flight == 'e', stay.NextStation.LandsAfter);
            Assert.Equal(flight == 'e', line.Contains(" lands-after"));
            Assert.Equal(0L, stay.WholeLaps);
            Assert.Equal((1010.0 + undock - 10.0) / 2.0, stay.OnRailsHoldUT, 6);

            // What the plan takes from it: nothing unless asked to, the station and the wait before
            // it when asked, which is what the product does.
            var stays = new List<RouteDockedStay> { stay };
            RouteStayCutPlan off = RouteStayCuts.Plan(stays, 0.0, last, 1000.0);
            Assert.True(StationLadder.NextStationWaitsEnabled);
            Assert.Null(off.NextStation);
            Assert.Equal(flight == 'e' ? RouteDockedStays.ReasonLandingAfterOrbit : RouteDockedStays.ReasonOtherStationSearch, Assert.Single(off.Kept).Reason);
            var untouched = new Mission();
            RouteBackingMission.HandOverWaits(off, 100u, untouched);
            Assert.True(double.IsNaN(untouched.RouteNextDockUT));
            Assert.False(untouched.RouteLadderStay.IsSet);

            RouteStayCutPlan on = RouteStayCuts.Plan(stays, 0.0, last, 1000.0, true);
            Assert.Empty(on.Cuts);
            Assert.False(on.ReturnsToStart);
            Assert.Equal(RouteStayCuts.KeptPerLaunch, Assert.Single(on.Kept).Reason);
            Assert.Contains(next, RouteStayCuts.FormatLogLine("r", 0.0, last, on));
            var mission = new Mission();
            RouteBackingMission.HandOverWaits(on, 100u, mission);
            Assert.False(mission.RouteGoesBack);
            Assert.Equal(dockThere, mission.RouteNextDockUT);
            Assert.Equal(flight == 'e', mission.RouteLandsAfterNext);
            Assert.True(mission.RouteLadderStay.HoldsClock);
            Assert.Equal(stay.OnRailsLapSeconds, mission.RouteLadderStay.LapSeconds);
            // A dock the route is not timed to waits for nobody.
            Assert.Null(RouteStayCuts.Plan(stays, 0.0, last, 500.0, true).NextStation);
        }

        // catches: A -> B -> D -> B -> C timed to C from the first visit at B, past D and the second visit:
        // the first leg is the one to D, and the known trip stands in dock order whatever the next station is.
        [Fact]
        public void ASecondVisitAtB_IsALegOfItsOwn()
        {
            double undock = 2000.0, last = 9000.0;
            var s = new Shape(Kerbin, false, Kerbin, false, dockA: 1000.0, undockA: undock, dockB: last, rootA: 777u, rootB: 555u);
            RouteEndpoint b = s.WindowA.EndpointAtDock.Value; b.VesselPersistentId = 200u; b.LaunchGuid = "guid-B"; s.WindowA.EndpointAtDock = b;
            s.WindowA.TransferTargetVesselPid = 200u;
            RouteConnectionWindow W(string id, double d, double u, uint root, uint pid, string guid)
            {
                RouteConnectionWindow w = Window(id, d, u, Kerbin, false, root);
                RouteEndpoint e = w.EndpointAtDock.Value; e.VesselPersistentId = pid; e.LaunchGuid = guid; w.EndpointAtDock = e;
                w.TransferTargetVesselPid = pid;
                return w;
            }
            s.LegB.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                W("d", 4000.0, 4100.0, 999u, 400u, "guid-D"), W("b2", 6000.0, 6100.0, 777u, 200u, "guid-B"),
            };
            s.DockB.RouteConnectionWindows.Clear();
            s.DockB.RouteConnectionWindows.Add(W("c", last, last + 50.0, 555u, 300u, "guid-C"));
            s.DockA.OrbitSegments.Add(Segment(Kerbin, 700000.0, 1010.0, undock - 10.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, undock, last));
            s.LegB.OrbitSegments.Add(Segment(Kerbin, 700000.0, 6010.0, 6090.0));
            var route = new Route
            {
                Id = "r", Origin = new RouteEndpoint { VesselPersistentId = 1u, LaunchGuid = "guid-A" }, RecordedOriginUndockUT = 100.0,
                RecordedDockUT = last,
                Stops = new List<RouteStop>
                {
                    new RouteStop { RecordedDockUT = 1000.0, Endpoint = b },
                    new RouteStop { RecordedDockUT = 4000.0, Endpoint = s.LegB.RouteConnectionWindows[0].EndpointAtDock.Value },
                    new RouteStop { RecordedDockUT = 6000.0, Endpoint = b },
                    new RouteStop { RecordedDockUT = last, Endpoint = s.DockB.RouteConnectionWindows[0].EndpointAtDock.Value },
                },
            };
            List<RouteDockedStay> stays = RouteDockedStays.ReadStored(route.Stops, s.Tree.Recordings,
                new List<string> { "launch", "dockA", "legB", "dockB" },
                new List<RouteDrawnStretch> { Drawn(s.LegB, undock, last) }, 0.0, last,
                x => KerbinMu, x => MunDay, null, e => e.VesselPersistentId == 1u);
            RouteStayCutPlan plan = RouteStayCuts.Plan(stays, 0.0, last, 1000.0, true);
            Assert.Equal(400u, plan.NextStation.StationPid);
            Assert.Equal(1000.0, plan.NextStay.DockUT);
            Assert.True(plan.NextStation.MoreStopsAfter);
            var mission = new Mission("r" + StationLoopCancel.RouteBackingIdSuffix, "tree", "R");
            RouteBackingMission.HandOverWaits(plan, 200u, mission);
            mission.KnownTrip = RouteBackingMission.KnownTripFor(
                route, true, RouteBackingMission.ResolveDestinationStation(route), plan.NextStation);
            Assert.Equal(4000.0, mission.RouteNextDockUT);
            Assert.Equal(new[] { 1000.0, 4000.0, 6000.0, last }, mission.KnownTrip.Stops.ConvertAll(x => x.DockUT));
            MissionTrip read = MissionTripTestSupport.Trip(1u, 100.0);
            read.AddStop(200u, "guid-B", 1000.0, false); read.AddStop(400u, "guid-D", 4000.0, false);
            read.AddStop(200u, "guid-B", 6000.0, false); read.AddStop(300u, "guid-C", last, false);
            Assert.Null(read.DifferenceFrom(mission.KnownTrip, 4000.0)); // "route=same"
            Assert.Equal("400 400", StationNextLock.FocusFor(mission, TripTiming.Deciding(mission, read)).StationPid
                + " " + StationNextLock.FocusFor(mission, TripTiming.Deciding(mission, null)).StationPid);
        }

        // catches: a station stay followed by a stop at ANOTHER station given a whole-orbit
        // number: whole orbits of the first station say nothing about the phase of the second
        // (that search is step 3). A later station that cannot be told apart from the first
        // (no root part on either window) is treated the same way.
        [Theory]
        [InlineData(777u, 888u)]
        [InlineData(0u, 0u)]
        public void StationStay_LaterStopAtAnotherStation_CannotTellOtherStationSearch(uint rootA, uint rootB)
        {
            const double sma = 700000.0;
            double period = Period(sma, KerbinMu);
            double stay = 3.0 * period + 123.0;
            var s = new Shape(Kerbin, false, Kerbin, false, dockA: 1000.0, undockA: 1000.0 + stay,
                dockB: 1000.0 + stay + 2000.0, rootA: rootA, rootB: rootB);
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma, 1100.0, 1000.0 + stay - 10.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoPropulsive, 1000.0 + stay, 1000.0 + stay + 2000.0));

            RouteDockedStay read = Single(s.Read());

            Assert.Equal(RouteDockedStayRest.MeetsOrbitStop, read.Rest);
            Assert.True(read.RestMeetsOtherOrbitVessel);
            Assert.Equal(RouteDockedStays.RowStation, read.Row);
            Assert.Equal(RouteDockedStays.ReasonOtherStationSearch, read.Reason);
            Assert.True(double.IsNaN(read.KeptSeconds));
            Assert.Equal(period, read.OrbitPeriodSeconds, 6);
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

        // catches: a window that docks after the run's end, or undocks before its start, listed
        // as a "cannot tell" stay because its OTHER end is unknown (a third dock at 700 that
        // never undocked, after the last stop's dock at 600).
        [Fact]
        public void WindowOutsideTheRunWithAnUnknownEnd_IsNotAStay()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));
            Recording dockC = Rec("dockC");
            dockC.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                Window("dock-C", 700.0, double.NaN, Kerbin, true)
            };
            s.Tree.Recordings[dockC.RecordingId] = dockC;

            RouteDockedStay stay = Single(s.Read());
            Assert.Equal("dock-A", stay.WindowId);
            Assert.True(stay.IsTold, stay.Reason);

            // Mirror: a window that undocked before the run started, with no dock UT.
            dockC.RouteConnectionWindows[0] = Window("dock-0", double.NaN, 50.0, Kerbin, true);
            s.SpanStart = 60.0;
            stay = Single(s.Read());
            Assert.Equal("dock-A", stay.WindowId);

            Assert.False(RouteDockedStays.IsInsideRun(Window("w", 700.0, double.NaN, Kerbin, true),
                0.0, 600.0, out string reason));
            Assert.Null(reason);
            Assert.True(RouteDockedStays.IsInsideRun(Window("w", 300.0, double.NaN, Kerbin, true),
                0.0, 600.0, out reason));
            Assert.Equal(RouteDockedStays.ReasonWindowNonFinite, reason);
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

        // catches: a bounce or a graze at the dock making a landed stay unreadable, a longer
        // hop read as a graze, several short hops each under the limit, and any recorded orbit
        // inside a landed stay forgiven.
        [Theory]
        [InlineData(4.9, 0.0, false, true)]
        [InlineData(5.1, 0.0, false, false)]
        [InlineData(3.0, 3.0, false, false)]
        [InlineData(1.0, 0.0, true, false)]
        public void LandedStay_BriefHopIsAGraze(double first, double second, bool checkpoint, bool told)
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));
            s.DockA.TrackSections.Add(Section(
                checkpoint ? SegmentEnvironment.ExoBallistic : SegmentEnvironment.Atmospheric, 150.0, 150.0 + first,
                checkpoint ? ReferenceFrame.OrbitalCheckpoint : ReferenceFrame.Absolute));
            if (second > 0.0)
                s.DockA.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, 300.0, 300.0 + second));

            RouteDockedStay stay = Single(s.Read());

            Assert.Equal(told ? null : RouteDockedStays.ReasonPiecesDisagree, stay.Reason);
        }

        // ------------------------------------------------------------------
        // The on-rails stretch
        // ------------------------------------------------------------------

        // catches: the stretch taken across a gap or across two orbits, a duplicate piece (the
        // flat list and the checkpoints hold the same one) breaking it, the stretch reaching
        // outside the stay, or the lap read from a short piece instead of the longest.
        [Fact]
        public void OrbitStay_ReportsItsLongestOnRailsStretchOfOneOrbit()
        {
            const double sma = 700000.0;
            const double nudged = sma * (1.0 + 5e-6);
            var s = new Shape(Kerbin, false, Kerbin, false, dockA: 1000.0, undockA: 9000.0, dockB: 9500.0,
                rootA: 7u, rootB: 7u);
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 9000.0, 9500.0));
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma, 900.0, 1500.0));
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma, 1700.0, 2000.0));
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma, 1700.0, 2000.0));
            s.DockA.OrbitSegments.Add(Segment(Kerbin, nudged, 2000.5, 6000.0));
            // Within the period row's 0.1 % but not the same orbit.
            s.DockA.OrbitSegments.Add(Segment(Kerbin, sma * 1.0005, 6000.0, 9200.0));

            RouteDockedStay stay = Single(s.Read());

            Assert.True(stay.IsTold, stay.Reason);
            Assert.Equal(1700.0, stay.OnRailsStartUT);
            Assert.Equal(6000.0, stay.OnRailsEndUT);
            Assert.Equal(Period(nudged, KerbinMu), stay.OnRailsLapSeconds, 9);
            Assert.NotEqual(Period(sma, KerbinMu), stay.OnRailsLapSeconds, 9);
            Assert.Contains(" onRails=1700..6000 lap=", RouteDockedStays.FormatLogLine("r", 0.0, 9500.0,
                new List<RouteDockedStay> { stay }));

            // Alone, the last piece is clipped to the undock.
            s.DockA.OrbitSegments.RemoveRange(0, 4);
            stay = Single(s.Read());
            Assert.Equal(6000.0, stay.OnRailsStartUT);
            Assert.Equal(9000.0, stay.OnRailsEndUT);
        }

        // ------------------------------------------------------------------
        // A stored route
        // ------------------------------------------------------------------

        private static List<RouteDockedStay> ReadStored(Shape s, List<RouteStop> stops, List<RouteDrawnStretch> drawn)
        {
            return RouteDockedStays.ReadStored(stops, s.Tree.Recordings,
                new List<string> { "launch", "dockA", "legB", "dockB" }, drawn, s.SpanStart, s.SpanEnd,
                b => KerbinMu, b => MunDay);
        }

        private static RouteDrawnStretch Drawn(Recording rec, double from, double to)
        {
            return new RouteDrawnStretch { Recording = rec, StartUT = from, EndUT = to };
        }

        // catches: the rest of a stored route read past what its loop draws: an unrelated stage
        // left in orbit, or a drawn recording's own flight after its drawn window, turning a
        // drive into a flight (the analysis reader, which has no selection, still reads it so).
        [Fact]
        public void StoredRoute_RestIsReadFromWhatTheLoopDraws()
        {
            var s = new Shape(Kerbin, true, Kerbin, true);
            Recording stage = Rec("stage");
            stage.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 420.0, 600.0));
            s.Tree.Recordings[stage.RecordingId] = stage;
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 500.0));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, 500.0, 600.0));
            var stops = new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = 100.0, PickupManifest = new Dictionary<string, double> { { "Ore", 3.0 } } },
                new RouteStop { RecordedDockUT = 600.0 }
            };
            Assert.Equal(RouteDockedStayRest.Orbit, Single(s.Read()).Rest);

            RouteDockedStay stay = Single(ReadStored(s, stops, new List<RouteDrawnStretch> { Drawn(s.LegB, 400.0, 500.0) }));
            Assert.Equal(RouteDockedStayRest.Ground, stay.Rest);
            Assert.Equal(RouteDockedStays.RowLandedGround, stay.Row);
            Assert.Equal(0, stay.StopIndex);
            Assert.True(stay.CargoMoved);

            Assert.Equal(RouteDockedStayRest.Orbit,
                Single(ReadStored(s, stops, new List<RouteDrawnStretch> { Drawn(s.LegB, 400.0, 600.0) })).Rest);
            Assert.Equal(RouteDockedStayRest.Orbit, Single(ReadStored(s, stops, new List<RouteDrawnStretch>
                { Drawn(s.LegB, 400.0, 500.0), Drawn(stage, 420.0, 600.0) })).Rest);
            // Nothing drawn after the undock: no answer, never ground.
            Assert.Equal(RouteDockedStays.ReasonRestUnread,
                Single(ReadStored(s, stops, new List<RouteDrawnStretch> { Drawn(s.DockA, 100.0, 400.0) })).Reason);
        }

        // catches: a re-dock of a visit, which the stored route keeps no stop for, read as no
        // stop; or an empty dock at another vessel read as the visit before it.
        [Theory]
        [InlineData(777u, 0, true)]
        [InlineData(888u, -1, false)]
        [InlineData(0u, -1, false)]
        public void StoredRoute_LaterDockOfAVisitReadsItsStop(uint secondRoot, int stop, bool cargo)
        {
            var s = new Shape(Kerbin, true, Kerbin, true, rootA: 777u, rootB: 999u);
            s.DockA.RouteConnectionWindows.Add(Window("dock-A2", 420.0, 460.0, Kerbin, true, secondRoot));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 460.0, 600.0));
            var stops = new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = 100.0, DeliveryManifest = new Dictionary<string, double> { { "Ore", 3.0 } } },
                new RouteStop { RecordedDockUT = 600.0 }
            };

            List<RouteDockedStay> stays = ReadStored(s, stops, new List<RouteDrawnStretch> { Drawn(s.LegB, 400.0, 600.0) });

            Assert.Equal(new[] { "dock-A", "dock-A2" }, stays.Select(x => x.WindowId).ToArray());
            Assert.Equal(0, stays[0].StopIndex);
            Assert.Equal(stop, stays[1].StopIndex);
            Assert.Equal(cargo, stays[1].CargoMoved);
        }

        // catches: a stop of several docks numbered apart, or two stops as one: another vessel, another
        // place and mining each start a new one; the claw after the port, or a pair docked from the other
        // half, is the same pair (RouteVisits.IsSameStop, the facts a looped mission's docks are told by).
        [Theory]
        [InlineData("same", true)]
        [InlineData("no-stop-kept", true)]
        [InlineData("crossed", true)]
        [InlineData("other-vessel", false)]
        [InlineData("other-place", false)]
        [InlineData("claw", true)]
        [InlineData("mined", false)]
        [InlineData("mined-by-another", true)]
        public void StoredRoute_TheDocksOfOneStopShareItsNumber(string what, bool same)
        {
            var s = new Shape(Kerbin, true, Kerbin, true, rootA: 777u, rootB: 999u);
            RouteConnectionWindow first = s.DockA.RouteConnectionWindows.Single();
            RouteConnectionWindow again = Window("dock-A2", 420.0, 460.0, Kerbin, true, what == "other-vessel" ? 888u : 777u);
            var ship = new List<uint> { 1u, 2u };
            var depot = new List<uint> { 3u, 4u };
            first.TransportPartPersistentIds = ship;
            first.EndpointPartPersistentIds = depot;
            again.TransportPartPersistentIds = what == "crossed" ? depot : ship;
            again.EndpointPartPersistentIds = what == "crossed" ? ship : depot;
            if (what == "claw")
                again.TransferKind = RouteConnectionKind.Grapple;
            RouteEndpoint place = again.EndpointAtDock.Value;
            if (what == "other-place")
                place.Latitude += 0.1;
            if (what == "crossed")
                place.RootPartUId = 555u;
            again.EndpointAtDock = place;
            s.DockA.RouteConnectionWindows.Add(again);
            var drilled = new List<RouteHarvestWindow> { new RouteHarvestWindow { StartUT = 402.0 } };
            Recording other = Rec("other");
            s.Tree.Recordings[other.RecordingId] = other;
            (what == "mined" ? s.LegB : other).RouteHarvestWindows = what.StartsWith("mined") ? drilled : null;
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 460.0, 600.0));
            var stops = new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = what == "no-stop-kept" ? 600.0 : 100.0 }, new RouteStop { RecordedDockUT = 600.0 }
            };

            List<RouteDockedStay> stays = ReadStored(s, stops, new List<RouteDrawnStretch> { Drawn(s.LegB, 400.0, 600.0) });

            Assert.Equal(2, stays.Count);
            Assert.Equal(same, stays[0].GroundStop == stays[1].GroundStop);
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
            var s = new Shape(Kerbin, false, Kerbin, false, rootA: 777u, rootB: 777u);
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

        // catches: a visit the analysis ignores (its net cargo is nothing, at another vessel,
        // so it is no stop; todo A7 decision 3) missing from the stays, or read as a stop or
        // as moving cargo. The ship still docks there as flown, so it is docked time.
        [Fact]
        public void IgnoredEmptyVisitAtAnotherVessel_IsListedWithNoStop()
        {
            var s = new Shape(Kerbin, true, Kerbin, true, rootA: 501u, rootB: 503u);
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));
            Recording dockC = Rec("dockC");
            dockC.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                Window("dock-C", 450.0, 500.0, Kerbin, true, 502u)
            };
            s.Tree.Recordings[dockC.RecordingId] = dockC;

            List<RouteDockedStay> stays = s.Read();

            Assert.Equal(2, stays.Count);
            Assert.Equal("dock-A", stays[0].WindowId);
            Assert.Equal(0, stays[0].StopIndex);
            Assert.True(stays[0].CargoMoved);
            Assert.Equal("dock-C", stays[1].WindowId);
            Assert.Equal(-1, stays[1].StopIndex);
            Assert.False(stays[1].CargoMoved);
            Assert.Equal(RouteDockedStays.RowLandedGround, stays[1].Row);
            Assert.Equal(0.0, stays[1].KeptSeconds);
        }

        private static void FoldIntoStop(RouteAnalysisStop stop, params (RouteConnectionWindow w, Recording src)[] members)
        {
            stop.MemberWindows = members.Select(m => m.w).ToList();
            stop.MemberSources = members.Select(m => m.src).ToList();
        }

        // catches: the later dock of a middle visit (a re-dock at the same vessel, folded into
        // the stop that fires at the visit's first dock) read as "no stop, no cargo", or not
        // listed at all when its window is on no recording of the source path.
        [Fact]
        public void FoldedMiddleVisit_EveryDockReadsItsStop()
        {
            var s = new Shape(Kerbin, true, Kerbin, true, dockA: 100.0, undockA: 200.0, rootA: 501u, rootB: 503u);
            Recording redock = Rec("dockA2");
            RouteConnectionWindow a2 = Window("dock-A2", 250.0, 400.0, Kerbin, true, 501u);
            redock.RouteConnectionWindows = new List<RouteConnectionWindow> { a2 };
            s.Tree.Recordings[redock.RecordingId] = redock;
            FoldIntoStop(s.Analysis.Stops[0], (s.WindowA, s.DockA), (a2, redock));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));

            List<RouteDockedStay> stays = s.Read();

            Assert.Equal(new[] { "dock-A", "dock-A2" }, stays.Select(x => x.WindowId).ToArray());
            foreach (RouteDockedStay stay in stays)
            {
                Assert.Equal(0, stay.StopIndex);
                Assert.True(stay.CargoMoved);
                Assert.Equal(RouteDockedStays.RowLandedGround, stay.Row);
                Assert.Equal(0.0, stay.KeptSeconds);
            }
            Assert.Contains(logLinesOf(s, stays), l => l.Contains("[stop=0 window=dock-A2 ") && l.Contains(" cargo=yes "));

            // The member window alone (its recording not on the source path) is still listed.
            s.Tree.Recordings.Remove(redock.RecordingId);
            stays = s.Read();
            Assert.Equal(new[] { "dock-A", "dock-A2" }, stays.Select(x => x.WindowId).ToArray());
            Assert.Equal(0, stays[1].StopIndex);
        }

        private static List<string> logLinesOf(Shape s, List<RouteDockedStay> stays)
        {
            return new List<string> { RouteDockedStays.FormatLogLine("r", s.SpanStart, s.SpanEnd, stays) };
        }

        // catches: the later docks of the LAST visit listed as stays: the run ends at that
        // visit's first dock, so they lie after it.
        [Fact]
        public void LastVisit_LaterDocksAreOutsideTheRun()
        {
            var s = new Shape(Kerbin, true, Kerbin, true, rootA: 501u, rootB: 503u);
            Recording redock = Rec("dockB2");
            RouteConnectionWindow b2 = Window("dock-B2", 700.0, 750.0, Kerbin, true, 503u);
            redock.RouteConnectionWindows = new List<RouteConnectionWindow> { b2 };
            s.Tree.Recordings[redock.RecordingId] = redock;
            FoldIntoStop(s.Analysis.Stops[1], (s.WindowB, s.DockB), (b2, redock));
            s.LegB.TrackSections.Add(Section(SegmentEnvironment.SurfaceMobile, 400.0, 600.0));

            RouteDockedStay stay = Single(s.Read());

            Assert.Equal("dock-A", stay.WindowId);
            Assert.Equal(0, stay.StopIndex);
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
            double mine = DockedOrbitReader.OrbitalPeriod(sma, mu);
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
            Assert.DoesNotContain(logLines, l => l.Contains("Docked stay"));
        }

        // ------------------------------------------------------------------
        // The committed harness fixture
        // ------------------------------------------------------------------

        /// <summary>Tree C of <c>rover-relay-c-recorded</c> with every recording's text
        /// trajectory sidecar read back (through <see cref="FixtureCorpus"/>).</summary>
        private static RecordingTree LoadRelayFixture()
        {
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-recorded", -1)
                .SingleOrDefault(t => t.Id == RoverRelayCOracleTests.TreeId);
            Assert.NotNull(tree);
            foreach (Recording rec in tree.Recordings.Values)
                Assert.True(rec.Points.Count > 0 || rec.TrackSections.Count > 0, rec.RecordingId);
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

            // The same from the stored route alone.
            RouteDockedStay stored = Assert.Single(RouteBackingMission.ReadDockedStays(route, tree,
                route.ExcludedIntervalKeys, b => double.NaN, b => double.NaN, b => 600000.0, out double loopStart, out double loopEnd));
            Assert.Equal(route.DispatchWindowEpochUT, loopStart);
            Assert.Equal(route.RecordedDockUT, loopEnd);
            Assert.Equal(stay.WindowId, stored.WindowId);
            Assert.Equal(0, stored.StopIndex);
            Assert.True(stored.CargoMoved);
            Assert.Equal(RouteDockedStays.RowLandedGround, stored.Row);
            Assert.Null(stored.Reason);

            // 162.74 s becomes 116.02 s: 5 s docked after the dock, 5 s before the undock.
            RouteStayCutPlan plan = RouteStayCuts.Plan(new[] { stored }, loopStart, loopEnd);
            RouteStayCut cut = Assert.Single(plan.Cuts);
            Assert.Empty(plan.Kept);
            Assert.Equal(160.82, cut.StartUT, 3);
            Assert.Equal(207.54, cut.EndUT, 3);
            Assert.Equal(46.72, plan.CutSeconds, 3);
            Assert.Equal(116.02, loopEnd - loopStart - plan.CutSeconds, 3);
            Assert.Contains("Docked stay cuts: id=relay-c run=162.74 cuts=1 cut=46.72 shortRun=116.02 " +
                "[160.82..207.54] kept=0", RouteStayCuts.FormatLogLine("relay-c", loopStart, loopEnd, plan));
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

        private const string BdockStationBFirstDock = "dock-633.95153320279144-target-2710513000";
        private const string BdockStationBReDock = "dock-958.55153320249622-target-2710513000";

        // catches, on the committed orbit fixture bdock-redock-transfer-recorded (a tug undocks
        // from Station A, docks at Station B, undocks and re-docks at B; one route, origin A,
        // one stop B of two docks): (1) the re-dock of the LAST visit listed as a stay, when
        // the run ends at that visit's first dock; (2) the re-dock read as "no stop, no cargo"
        // when a wider span takes it in; (3) a period read for these physics-only stays, which
        // hold no on-rails orbit segment.
        [Fact]
        public void BdockRedockFixture_LastVisitReDockIsOutsideTheRun()
        {
            RecordingTree tree = Assert.Single(
                StructureListBdockFixtureTests.LoadFixtureTrees("bdock-redock-transfer-recorded", -1));
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, analysis.Status.ToString());
            RouteAnalysisStop stop = Assert.Single(analysis.Stops);
            Assert.Equal(new[] { BdockStationBFirstDock, BdockStationBReDock },
                stop.MemberWindows.Select(w => w.WindowId).ToArray());

            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "bdock-redock", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true);
            Route route = built.Route;
            Assert.NotNull(route);
            Assert.Equal(stop.MemberWindows[0].DockUT, route.RecordedDockUT, 6);
            // The part the route uses ends at the visit's last undock.
            Assert.Equal(stop.MemberWindows[1].UndockUT, route.LastUsedUndockUT, 6);
            route.LastUsedUndockUT = -1.0;
            Assert.Equal(stop.MemberWindows[1].UndockUT, RouteLastUndock.Of(route, tree), 6);

            Assert.Empty(RouteBuilder.ReadDockedStays(analysis, tree,
                route.DispatchWindowEpochUT, route.RecordedDockUT, b => KerbinMu, null));
            Assert.Contains(logLines, l => l.Contains("Docked stays: id=bdock-redock") && l.Contains("stays=0 "));

            // A span over the whole flight takes in all three docks.
            List<RouteDockedStay> wide = RouteBuilder.ReadDockedStays(analysis, tree, 357.0, 3900.0, b => KerbinMu, null);
            Assert.Equal(3, wide.Count);
            Assert.Equal(-1, wide[0].StopIndex);
            Assert.Equal(BdockStationBReDock, wide[2].WindowId);
            Assert.Equal(0, wide[2].StopIndex);
            Assert.True(wide[2].CargoMoved);
            Assert.All(wide, x =>
            {
                Assert.False(x.Landed);
                Assert.Equal(RouteDockedStays.ReasonNoOrbitData, x.Reason);
            });
        }
    }
}
