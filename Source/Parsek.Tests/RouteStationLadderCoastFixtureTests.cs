using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Rung 2 of the station ladder (docs/dev/plans/plan-route-destination-lock.md 4.3, step 4) over
    /// the flown fixture `station-phasing-recorded` (lane PHC-0): the tug leaves Station A (T
    /// 1957.13 s), coasts 2.45 laps of a 1925.43 s orbit on rails and docks at Station B (T
    /// 1894.12 s). The route flies more laps of that coast when that meets Station B sooner than
    /// waiting for the stations to line up as recorded.
    /// </summary>
    [Collection("Sequential")]
    public class RouteStationLadderCoastFixtureTests : IDisposable
    {
        internal const string Fixture = "station-phasing-recorded";
        internal const string TreeId = "d06a8384dbe646b18d9210de151a459f";
        internal const uint StationAPid = 2710512000u;
        internal const uint StationBPid = 2710513000u;
        internal const string TugToB = "bb1348c6f8c54dc48471d47b4fe550af";
        internal const double UndockAUT = 2952.5545536801114;
        private const double CoastLap = 1925.4325;
        internal const double DockBUT = 8394.9344346746948;
        private readonly List<string> lines = new List<string>();

        public RouteStationLadderCoastFixtureTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            // The rungs under circling (rung 3), which a flight with no circling orbit falls back to; the lane cells switch it back.
            StationLadder.CirclingEnabledForTesting = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            StationLadder.CirclingEnabledForTesting = null;
        }

        private void CaptureLogs()
        {
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
        }

        internal static Route PhasingRoute(F.Loaded f)
        {
            return new Route
            {
                Id = "route-phasing", Name = "A to B", Status = RouteStatus.Active,
                Origin = new RouteEndpoint { VesselPersistentId = StationAPid },
                BackingMissionTreeId = TreeId,
                RecordedOriginUndockUT = UndockAUT,
                RecordedDockUT = DockBUT,
                SpanStartFloorUT = UndockAUT,
                LoopAnchorUT = 13100.0,
                DockMemberRecordingId = TugToB,
                ExcludedIntervalKeys = RouteBackingMission.ComputeExcludedIntervalKeys(f.Tree, DockBUT, UndockAUT),
                DispatchInterval = DockBUT - UndockAUT,
                TransitDuration = DockBUT - UndockAUT,
                CadenceMultiplier = 1,
                Stops = new List<RouteStop>
                {
                    new RouteStop { Endpoint = new RouteEndpoint { VesselPersistentId = StationBPid } },
                },
            };
        }

        private static GhostPlaybackLogic.LoopUnit BuildUnit(F.Loaded f, Route route, double ut, out Mission backing)
        {
            backing = RouteBackingMission.BuildMission(route, ut);
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { backing }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            return Assert.Single(set.UnitsByOwner.Values);
        }

        // From 78 degrees back along its own orbit the first run meets Station B after one extra lap.
        private static void MoveStationBBack78(F.Loaded f) => MoveStationB(f, -78.0);

        private static void MoveStationB(F.Loaded f, double degrees)
        {
            StationLiveOrbit o = f.Source.Live[StationBPid];
            o.Elements.meanAnomalyAtEpoch += degrees * Math.PI / 180.0;
            f.Source.Live[StationBPid] = o;
        }

        private static LadderLaunch Launch(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "no ladder launch for cycle " + cycle);
            return l;
        }

        private void AssertLine(Func<string, bool> match)
        {
            Assert.True(lines.Any(match), "no matching log line in:\n"
                + string.Join("\n", lines.Where(l => l.Contains("ladder"))));
        }

        // catches: the coast not found on a real flight (the unit's owner is Station A's piece,
        // not the tug), or read with the start station's undock closing it. The first 2 days hold
        // good launches (32309 with 30 extra laps is the earliest), and the chain waits past them
        // for the one that docks soonest: the stations line up every 58713.8 s, and there the
        // recorded flight or one more lap meets Station B. Each run comes due when the one before
        // it has ended.
        [Fact]
        public void PhasingRoute_WaitsForTheLaunchThatDocksSoonest()
        {
            F.Loaded f = F.Load(Fixture, TreeId);
            Route route = PhasingRoute(f);
            CaptureLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 13100.0, out _);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            AssertLine(l => l.Contains("station ladder: base=[none]")
                && l.Contains("coast=[3067.13..7788.39 lap=1925.43s recorded=2 extra=-1..30] return=none"));

            var expected = new[]
            {
                (Ut: 61666.38, Laps: 0L, Err: -4.16), (Ut: 120380.19, Laps: 0L, Err: -8.14),
                (Ut: 179094.00, Laps: 0L, Err: -12.12), (Ut: 237807.81, Laps: 1L, Err: 15.21),
            };
            double due = 13100.0;
            for (int c = 0; c < expected.Length; c++)
            {
                LadderLaunch l = Launch(s, c);
                Assert.Equal(expected[c].Laps == 0 ? 1 : 2, l.Rung);
                Assert.Equal(expected[c].Ut, l.LaunchUT, 2);
                Assert.Equal(expected[c].Laps, l.Laps);
                Assert.Equal(expected[c].Err, l.DestinationErrorSeconds, 2);
                Assert.Equal(due, l.DueUT, 1);
                due = l.LaunchUT + (unit.SpanEndUT - unit.SpanStartUT) + l.Laps * CoastLap;
            }
            Assert.NotNull(unit.StationApproach);
            Assert.Equal(StationApproachMode.LiveApproach, unit.StationApproach.Mode);
        }

        // catches: the drawn run, the delivery and the approach skew disagreeing about the longer
        // run: the span clock reaches the recorded dock exactly at the direct dock instant (launch,
        // recorded launch-to-dock time and the extra laps), stays inside the recorded coast while
        // the extra laps fly, and the leftover the approach absorbs is the launch's own. Also a
        // run parked one rounding step before the span end: this route's dock IS the span end, so
        // such a run never reached its dock and its cargo never arrived.
        [Fact]
        public void ExtraLaps_TheClockTheDockInstantAndTheLeftoverAgree()
        {
            F.Loaded f = F.Load(Fixture, TreeId);
            Route route = PhasingRoute(f);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 13100.0, out _);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            for (long c = 0; c < 12; c++)
            {
                LadderLaunch l = Launch(s, c);
                double extra = s.LadderExtraSeconds(c);
                Assert.Equal(l.Laps * CoastLap, extra, 1);
                double expected = l.LaunchUT + (DockBUT - unit.SpanStartUT) + extra;
                Assert.True(RouteLoopClock.TryGetDockInstant(unit, DockBUT, c, l.LaunchUT, expected + 500.0,
                    out double dock, out DockInstantMethod method, out DockInstantRefusal refusal), refusal.ToString());
                Assert.Equal(DockInstantMethod.Ladder, method);
                // The instant answers up to half a tolerance late when launch + offset rounds below it.
                Assert.InRange(dock, expected - 1e-6, expected + RouteLoopClock.DockInstantToleranceSeconds);
                Assert.True(RouteLoopClock.TryBisectDockInstant(unit, DockBUT, c, l.LaunchUT, expected + 500.0,
                    out double bisected, out _));
                Assert.True(Math.Abs(dock - bisected) <= RouteLoopClock.DockInstantToleranceSeconds,
                    "cycle " + c + ": " + dock + " vs clock " + bisected);

                if (l.Laps > 0)
                {
                    // Mid extra laps the ship is on its coast; the body-fixed parts turn with the run.
                    double mid = l.LaunchUT + (7788.39 - unit.SpanStartUT) + 0.5 * extra;
                    Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, mid, out double loopUT, out long cycle, out bool tail));
                    Assert.Equal(c, cycle);
                    Assert.False(tail);
                    Assert.InRange(loopUT, 3067.0, 7788.5);
                    Assert.True(s.TryGetLaunchEventShiftSeconds(c, DockBUT, out double shift));
                    Assert.Equal(extra, shift, 6);
                }
                Assert.True(s.TryGetStationLeftoverSeconds(c, out double leftover));
                Assert.Equal(l.DestinationErrorSeconds, leftover, 6);
            }
        }

        // catches: the Logistics window's "arrives ... later" reading the recorded transit for a
        // run that is longer by its extra laps.
        [Fact]
        public void NextRunTransit_IsTheAnnouncedRunsOwnLength()
        {
            F.Loaded f = F.Load(Fixture, TreeId);
            Route route = PhasingRoute(f);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 13100.0, out _);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            try
            {
                Assert.Equal(route.TransitDuration + unit.RelaunchSchedule.LadderExtraSeconds(0),
                    RouteOrchestrator.NextRunTransitSeconds(route, 13200.0), 6);
                Assert.Equal(route.TransitDuration + unit.RelaunchSchedule.LadderExtraSeconds(1),
                    RouteOrchestrator.NextRunTransitSeconds(route, 33000.0), 6);
                route.Status = RouteStatus.Paused;
                Assert.Equal(route.TransitDuration, RouteOrchestrator.NextRunTransitSeconds(route, 13200.0));
            }
            finally { RouteOrchestrator.LoopUnitResolverForTesting = null; }
        }

        // catches: a load mid-run dropping the run's laps (the ghost jumps to another part of its
        // coast and the cargo lands early), or re-announcing the next run differently.
        [Fact]
        public void SaveAndLoadMidRun_KeepsTheRunsLapsAndTheAnnouncedRun()
        {
            F.Loaded f = F.Load(Fixture, TreeId);
            MoveStationBBack78(f);
            Route route = PhasingRoute(f);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 13100.0, out _);
            LadderLaunch run = Launch(unit.RelaunchSchedule, 0), next = Launch(unit.RelaunchSchedule, 1);
            Assert.Equal(1L, run.Laps);
            Assert.Equal(1L, next.Laps);
            double mid = run.LaunchUT + 4000.0; // inside the extra lap (2911 to 6761 s after the launch)
            RouteOrchestrator.ReconcileCursorClock(route, unit, mid);
            Assert.Equal((byte)2, route.LadderBaseRung);
            Assert.Equal(run.Laps, route.LadderBaseLaps);
            Assert.Equal(next.Laps, route.LadderNextLaps);

            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            GhostPlaybackLogic.LoopUnit again = BuildUnit(f, loaded, mid + 1.0, out _);
            LadderLaunch run2 = Launch(again.RelaunchSchedule, 0), next2 = Launch(again.RelaunchSchedule, 1);
            Assert.Equal(run.LaunchUT, run2.LaunchUT, 6);
            Assert.Equal(run.Laps, run2.Laps);
            Assert.Equal(next.LaunchUT, next2.LaunchUT, 6);
            Assert.Equal(next.Laps, next2.Laps);
            Assert.Equal(1, again.RelaunchSchedule.CommittedLaunchesKept);
            Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, mid + 5.0, out double before, out _, out _));
            Assert.True(RouteLoopClock.TryGetRouteLoopState(again, mid + 5.0, out double after, out _, out _));
            Assert.Equal(before, after, 6);
        }

        // catches: a round trip whose return dock is never read, so its start station is not
        // strict and a run with extra laps comes back to an empty orbit. The LSD-6 host's tug
        // undocks from Station B at 640.41 and docks with it again at 958.55: read as a route that
        // starts at B, the second dock is its return, and live B passes it (its lap, its bias).
        [Fact]
        public void ReturnReading_FindsTheDockWithTheStartStation()
        {
            F.Loaded f = F.Load();
            int tug = F.IndexOf(f, "7377d37224ef4c5c8e2ccf53568d9649");
            var windows = StationMeetingDiagnosticTests.Windows((tug, f.Committed[tug].StartUT, f.Committed[tug].EndUT));
            Mission Trip(double returnUT) => new Mission
            {
                Id = "trip" + StationLoopCancel.RouteBackingIdSuffix,
                RouteOriginStationPid = F.StationBPid, RouteOriginUndockUT = 640.41, RouteReturnDockUT = returnUT,
            };
            StationLockResult r = StationOriginLock.ReadReturn(Trip(958.55), f.Tree, windows, f.Committed, f.Source);
            Assert.Equal(StationLockState.NoConstraint, r.State);
            Assert.Equal(StationOrbitClass.Match, r.Match.Class);
            Assert.Equal(1957.13, r.Match.PeriodSeconds, 2);
            Assert.Equal(958.55, r.Candidate.UT, 1);

            Assert.Equal(StationLockState.NotEvaluated,
                StationOriginLock.ReadReturn(Trip(double.NaN), f.Tree, windows, f.Committed, f.Source).State);
            Assert.Equal(StationLockState.NoStation,
                StationOriginLock.ReadReturn(Trip(5000.0), f.Tree, windows, f.Committed, f.Source).State);
            F.MoveStation(f, F.StationBPid, 5000.0);
            Assert.Equal(StationLockState.NotMatched,
                StationOriginLock.ReadReturn(Trip(958.55), f.Tree, windows, f.Committed, f.Source).State);
        }

        // Lane LSD-11 (harness/scenarios/LSD-11-route-extra-laps.toml): the lane's drive with no
        // game. Station B stands 60 degrees behind its saved place, so the first launch leaves
        // Station A at its next lap and circles three laps on the coast until B is in place; a
        // save and a load during the second lap keep the run and its laps.
        [Fact]
        public void LaneLsd11_StationMovedBack_FirstRunCirclesThreeLaps()
        {
            StationLadder.CirclingEnabledForTesting = null;
            F.Loaded f = F.Load(Fixture, TreeId);
            MoveStationB(f, -60.0);
            Route route = PhasingRoute(f);
            route.LoopAnchorUT = 13110.0;
            CaptureLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 13110.0, out Mission backing);
            LadderLaunch run = Launch(unit.RelaunchSchedule, 0);
            Assert.Equal((byte)3, run.Rung);
            Assert.Equal(14695.34, run.LaunchUT, 2);
            Assert.Equal(3L, run.Circling.Laps);
            Assert.Equal(1873.40, run.Circling.LapSeconds, 2);
            Assert.Equal(3855.09, run.Circling.AtUT, 2);
            Assert.Equal(0.0, run.DestinationErrorSeconds, 3);
            Assert.True(RouteLoopClock.TryGetDockInstant(unit, DockBUT, 0, run.LaunchUT, 30000.0,
                out double dock, out _, out _));
            Assert.Equal(25757.92, dock, 2);
            Assert.Equal(26438.10, Launch(unit.RelaunchSchedule, 1).LaunchUT, 2);
            Assert.Equal(StationApproachMode.LiveApproach, unit.StationApproach.Mode);
            Assert.False(RouteStationOrbitGate.TryGetHold(route, backing.Id, out _, out _, out _));

            RouteOrchestrator.ReconcileCursorClock(route, unit, 18400.0);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.LoopUnit again = BuildUnit(f, loaded, 18401.0, out _);
            string dir = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            if (!string.IsNullOrEmpty(dir))
                System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "lsd11.txt"), lines);
            Assert.True(LadderCircling.Same(run.Circling, Launch(again.RelaunchSchedule, 0).Circling));
            Assert.True(RouteLoopClock.TryGetDockInstant(again, DockBUT, 0, 18401.0, 30000.0,
                out double dockAfterLoad, out _, out _));
            Assert.Equal(dock, dockAfterLoad, 6);
        }

        // catches: a rebuild seconds before the dock taking its own approach for another one (lane
        // LSD-11 2026-12-22_0045, `dropped 1`). The lead is cut at one lap of the LIVE station, which
        // physics jitters once the station is loaded, so the ramp start moves by hundredths of a
        // second between two builds of the same run; everything else is recorded.
        [Theory]
        [InlineData(0.0, true)]
        [InlineData(0.05, true)]
        [InlineData(-3.0, true)]
        [InlineData(200.0, true)]
        [InlineData(5000.0, false)] // really moved: the station no longer passes the meeting point
        public void RebuildBeforeTheDock_WithTheLiveStationsOrbitJittered_IsTheSameApproach(double higherMeters, bool same)
        {
            StationLadder.CirclingEnabledForTesting = null;
            F.Loaded f = F.Load(Fixture, TreeId);
            MoveStationB(f, -60.0);
            Route route = PhasingRoute(f);
            route.LoopAnchorUT = 13110.0;
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 13110.0, out _);
            LadderLaunch run = Launch(unit.RelaunchSchedule, 0);
            RouteOrchestrator.ReconcileCursorClock(route, unit, run.LaunchUT + 10.0);
            unit = BuildUnit(f, route, run.LaunchUT + 11.0, out _);

            double now = 25757.92 - 5.0;
            StationLiveOrbit o = f.Source.Live[StationBPid];
            double n = 2.0 * Math.PI / 1894.12;
            o.Elements.meanAnomalyAtEpoch += n * (now - o.Elements.epoch);
            o.Elements.epoch = now;
            o.Elements.semiMajorAxis += higherMeters;
            f.Source.Live[StationBPid] = o;
            GhostPlaybackLogic.LoopUnit again = BuildUnit(f, route, now, out _);

            string difference = unit.StationApproach.FirstDifference(again.StationApproach);
            if (!same)
            {
                Assert.Equal("no plan", difference);
                return;
            }
            Assert.Null(difference);
            // The runtime also asks for the same launch, to the bit.
            Assert.Equal(run.LaunchUT, Launch(again.RelaunchSchedule, 0).LaunchUT);
            Assert.True(again.StationApproach.IsSameApproach(unit.StationApproach));
            Assert.Equal(higherMeters != 0.0, unit.StationApproach.RampStartUT != again.StationApproach.RampStartUT);
            // The dock and everything beside the live station come from the recording alone.
            Assert.Equal(unit.StationApproach.MeetingUT, again.StationApproach.MeetingUT);
            Assert.Equal(unit.StationApproach.HandOverEndUT, again.StationApproach.HandOverEndUT);
            Assert.Equal(unit.StationApproach.DockUT, again.StationApproach.DockUT);
        }

        // catches: a stretch flown beside the live destination drawn over the ground it flew over
        // instead of where it was in space. The first LSD-11 flight jumped 1342 km there for the
        // 20 s hand-over: the launch is phased to the stations, so the planet has turned 196
        // degrees more than the recording had, and the coast before the approach is drawn in
        // space. Also the map's own body-fixed shift not carrying a run's extra laps.
        [Theory]
        [InlineData(false, -78.0)]
        [InlineData(true, -60.0)]
        public void ApproachBesideTheLiveStation_IsDrawnWhereTheRecordingHadItInSpace(bool circles, double degrees)
        {
            StationLadder.CirclingEnabledForTesting = circles;
            F.Loaded f = F.Load(Fixture, TreeId);
            MoveStationB(f, degrees);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                f.Source.Live[StationBPid].Elements, StationMeetingPointTests.Kerbin.GravParameter, out BallisticExtrapolator.TwoBodyOrbit station));
            Route route = PhasingRoute(f);
            route.LoopAnchorUT = 13110.0;
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { RouteBackingMission.BuildMission(route, 13110.0) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(set.UnitsByOwner.Values);
            LadderLaunch run = Launch(unit.RelaunchSchedule, 0);
            Assert.Equal(circles ? 3 : 2, run.Rung);
            int tug = F.IndexOf(f, TugToB);
            Assert.Equal(tug, unit.StationApproach.CarrierIndex);
            Assert.False(unit.StationApproach.IsReanchored);
            double extra = unit.RelaunchSchedule.LadderExtraSeconds(0);
            var list = f.Committed.Cast<IPlaybackTrajectory>().ToList();
            var cache = new LoopTurnBackBodiesCache();
            cache.BeginFrame();
            LoopTurnBackBodies bodies = GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, tug, list, set);
            Assert.True(bodies.IsOrbitOnly("Kerbin"));

            var kerbin = StationMeetingPointTests.Kerbin;
            double worst = 0.0, worstKnobOnly = 0.0;
            for (int s = unit.StationApproach.SectionIndex; s <= unit.StationApproach.RunLastSectionIndex; s++)
            {
                TrackSection section = f.Committed[tug].TrackSections[s];
                Assert.True(string.IsNullOrEmpty(section.anchorRecordingId));
                string key = GhostPlaybackLogic.TurnBackAnchorKey(section);
                foreach (TrajectoryPoint p in section.bodyFixedFrames)
                {
                    double live = run.LaunchUT + (p.ut - unit.SpanStartUT) + extra;
                    double knob = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(tug, live, p.ut, set);
                    Assert.Equal(extra, knob, 6);
                    double shift = new LoopTurnBack(live - p.ut, bodies).AnchoredShiftFor(key, p.bodyName, knob).Seconds;
                    Assert.Equal(live - p.ut, shift, 9);
                    worst = Math.Max(worst, Gap(p, shift, live));
                    worstKnobOnly = Math.Max(worstKnobOnly, Gap(p, knob, live));
                }
            }
            // The recorded offset at the meeting plus the launch's 1.2 s miss.
            Assert.True(worst < 6000.0, "worst gap " + worst);
            Assert.True(worstKnobOnly > 1000000.0, "the knob-only gap " + worstKnobOnly);

            // Another live vessel the loop is not timed to meet keeps the old rule.
            var other = new TrackSection { referenceFrame = ReferenceFrame.Relative, anchorVesselId = 77u };
            Assert.Equal(5.0, new LoopTurnBack(9999.0, bodies).AnchoredShiftFor(
                GhostPlaybackLogic.TurnBackAnchorKey(other), "Kerbin", 5.0));

            double Gap(TrajectoryPoint p, double shift, double live)
            {
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(station.GetPositionAtUT(live),
                    kerbin, live, out double lat, out double lon, out double alt));
                Vector3d st = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(lat, lon, alt, kerbin.Radius);
                Vector3d ship = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(p.latitude,
                    p.longitude - shift * 360.0 / kerbin.RotationPeriod, p.altitude, kerbin.Radius);
                return (ship - st).magnitude;
            }
        }

        // catches: the return dock of a round trip read from a stop before the destination, from
        // another station, or from a surface stop.
        [Fact]
        public void ReturnDock_IsTheFirstLaterStopAtTheStartStation()
        {
            RouteStop Stop(uint pid, double dockUT, bool surface = false) => new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = pid, IsSurface = surface }, RecordedDockUT = dockUT,
            };
            Route Trip(params RouteStop[] stops) => new Route
            {
                Origin = new RouteEndpoint { VesselPersistentId = StationAPid }, Stops = new List<RouteStop>(stops),
            };
            RouteStop b = Stop(StationBPid, 8000.0), a = Stop(StationAPid, 12000.0);
            Assert.Equal(12000.0, RouteBackingMission.ResolveReturnDockUT(Trip(b, a), 0));
            Assert.Equal(12000.0, RouteBackingMission.ResolveReturnDockUT(Trip(b, Stop(7u, 9000.0), a, Stop(StationAPid, 15000.0)), 0));
            Assert.True(double.IsNaN(RouteBackingMission.ResolveReturnDockUT(Trip(b), 0)));
            Assert.True(double.IsNaN(RouteBackingMission.ResolveReturnDockUT(Trip(a, b), 1)));
            Assert.True(double.IsNaN(RouteBackingMission.ResolveReturnDockUT(Trip(b, Stop(StationAPid, 12000.0, true)), 0)));
            Assert.True(double.IsNaN(RouteBackingMission.ResolveReturnDockUT(Trip(b, Stop(StationAPid, double.NaN)), 0)));
            Assert.True(double.IsNaN(RouteBackingMission.ResolveReturnDockUT(Trip(b, a), -1)));
        }
    }
}
