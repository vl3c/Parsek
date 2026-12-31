using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using C = Parsek.Tests.RouteStationLadderCoastFixtureTests;
using D = Parsek.Tests.RouteStationLadderDirectLaneTests;
using F = Parsek.Tests.RouteDestinationLockTests;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// Rung 3 of the station ladder (docs/dev/plans/plan-route-catch-up-hop.md step G2) through the
    /// loop builder on the committed recorded flights, Station B moved along its orbit: the circling
    /// orbit starts where the recording has the ship and the speed step is the fuel it names.
    /// </summary>
    [Collection("Sequential")]
    public class RouteStationLadderCirclingFixtureTests : IDisposable
    {
        private readonly List<string> lines = new List<string>();

        public RouteStationLadderCirclingFixtureTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            StationLadder.CirclingEnabledForTesting = true;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            StationLadder.CirclingEnabledForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            NewSession();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        private static void NewSession()
        {
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
        }

        private sealed class Flown
        {
            public F.Loaded Save;
            public Route Route;
            public string Tug;
            public double ActivateUT;
            public Recording Ship => Save.Committed[F.IndexOf(Save, Tug)];

            public GhostPlaybackLogic.LoopUnit Build(double ut, Route route = null)
                => Assert.Single(MissionLoopUnitBuilder.Build(
                    new List<Mission> { RouteBackingMission.BuildMission(route ?? Route, ut) },
                    new[] { Save.Tree }, Save.Committed, 30.0, Save.Source).UnitsByOwner.Values);

            public void MoveB(double degrees)
            {
                uint pid = Route.Stops[0].Endpoint.VesselPersistentId;
                StationLiveOrbit o = Save.Source.Live[pid];
                o.Elements.meanAnomalyAtEpoch += degrees * Math.PI / 180.0;
                Save.Source.Live[pid] = o;
            }
        }

        private static Flown Load(string fixture)
        {
            var x = new Flown();
            if (fixture == C.Fixture)
            {
                x.Save = F.Load(C.Fixture, C.TreeId);
                x.Route = C.PhasingRoute(x.Save);
                x.Tug = C.TugToB;
            }
            else if (fixture == D.Fixture)
            {
                x.Save = D.LoadLane();
                x.Route = D.DirectRoute(x.Save, D.TugToB);
                x.Tug = D.TugToB;
            }
            else
            {
                x.Save = F.Load();
                x.Route = RouteStationLadderFixtureTests.Lsd6Route(x.Save);
                x.Tug = F.TugToB;
            }
            x.ActivateUT = x.Route.LoopAnchorUT;
            return x;
        }

        private static LadderLaunch Launch(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "no launch " + cycle);
            return l;
        }

        // B moved by `degrees` of its orbit ahead of where the save has it: the first run's launch, its
        // place P, laps, their length and both burns.
        [Theory]
        [InlineData("station-direct-recorded", 0, 8874.01, 1121.93, 13, 2020.59, 44.78)]
        [InlineData("station-direct-recorded", 10, 8874.01, 1121.93, 13, 2016.54, 41.85)]
        [InlineData("station-direct-recorded", 50, 8874.01, 1121.93, 11, 2019.64, 44.09)]
        [InlineData("station-direct-recorded", 180, 8874.01, 1121.93, 6, 2010.13, 37.19)]
        [InlineData("station-phasing-recorded", 0, 14695.34, 3027.63, 13, 2010.76, 38.64)]
        [InlineData("station-phasing-recorded", 10, 14695.34, 3027.63, 12, 2016.09, 42.52)]
        [InlineData("station-phasing-recorded", 50, 14695.34, 3027.63, 11, 2008.05, 36.66)]
        [InlineData("station-phasing-recorded", 180, 14695.34, 3027.63, 5, 2007.97, 36.59)]
        [InlineData("bdock-redock-transfer-recorded", 0, 4385.25, 0, 0, 0, 0)]
        [InlineData("bdock-redock-transfer-recorded", 10, 4385.25, 484.47, 2, 1930.32, 17.78)]
        [InlineData("bdock-redock-transfer-recorded", 50, 4385.25, 484.47, 6, 1911.95, 32.47)]
        [InlineData("bdock-redock-transfer-recorded", 180, 4385.25, 471.83, 17, 2014.73, 43.56)]
        public void TheFirstRun_CirclesFromItsRecordedPlace(
            string fixture, double degrees, double launchUT, double at, long laps, double lap, double fuel)
        {
            Flown x = Load(fixture);
            x.MoveB(degrees);
            GhostPlaybackLogic.LoopUnit unit = x.Build(x.ActivateUT);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            LadderLaunch l = Launch(s, 0);
            Assert.InRange(l.LaunchUT - launchUT, -0.01, 0.01);
            if (laps == 0)
            {
                Assert.Equal(1, l.Rung);
                Assert.Null(l.Circling);
                return;
            }
            LadderCircling c = l.Circling;
            Assert.Equal(3, l.Rung);
            Assert.Equal(laps, c.Laps);
            Assert.InRange(c.AtUT - at, -0.01, 0.01);
            Assert.InRange(c.LapSeconds - lap, -0.01, 0.01);
            Assert.InRange(c.DeltaV - fuel, -0.01, 0.01);
            Assert.InRange(l.DestinationErrorSeconds, -1e-4, 1e-4);

            // Never beside Station B: a ship that has arrived would leave a station that is not there yet.
            Assert.True(c.AtUT < x.Route.RecordedDockUT - CirclingDeparture.ArrivalSecondsUnread);

            // The orbit against the recorded points: the same place, and the speed step is the fuel.
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(c.Orbit, StationMeetingPointTests.KerbinMu, out TwoBodyOrbit orbit));
            Vector3d recorded = CirclingDepartureTests.DrawnAt(x.Ship, c.AtUT);
            Assert.InRange((orbit.GetPositionAtUT(c.AtUT) - recorded).magnitude, 0.0, 1.0);
            Assert.InRange((orbit.GetPositionAtUT(c.AtUT + c.Seconds) - recorded).magnitude, 0.0, 1.0);
            orbit.GetStateAtUT(c.AtUT, out _, out Vector3d circling);
            const double step = 0.05;
            double speed = (recorded - CirclingDepartureTests.DrawnAt(x.Ship, c.AtUT - step)).magnitude / step;
            Assert.InRange(2.0 * Math.Abs(circling.magnitude - speed) - c.DeltaV, -0.5, 0.5);
            Assert.InRange(c.Orbit.semiMajorAxis * (1.0 - c.Orbit.eccentricity), 670000.0, 750000.0);

            // The cargo is delivered when the drawn ship docks, that many laps later.
            double dockUT = x.Route.RecordedDockUT;
            double dock = l.LaunchUT + (dockUT - unit.SpanStartUT) + c.Seconds;
            Assert.True(RouteLoopClock.TryGetDockInstant(unit, dockUT, 0, l.LaunchUT, dock + 500.0, out double delivered, out _, out DockInstantRefusal why), why.ToString());
            Assert.InRange(delivered - dock, -1e-6, RouteLoopClock.DockInstantToleranceSeconds);
            Assert.Contains(lines, z => z.Contains("station ladder: base=[none]") && z.Contains(" circling=[") && !z.Contains("circling=[none"));
        }

        // The pick and the drawing together: while the clock stands at P the route's ship, and no other
        // vessel of the recording, is on the orbit the launch picked, back at P after each lap, and
        // Station A's recorded piece is gone from the first burn on.
        [Theory]
        [InlineData("station-direct-recorded")]
        [InlineData("station-phasing-recorded")]
        [InlineData("bdock-redock-transfer-recorded")]
        public void TheDrawingFliesTheOrbitTheLaunchPicked(string fixture)
        {
            Flown x = Load(fixture);
            x.MoveB(50.0);
            GhostPlaybackLogic.LoopUnit unit = x.Build(x.ActivateUT);
            GhostPlaybackLogic.CirclingBodyForTesting = name => name == "Kerbin"
                ? new UnrecordedCoastBridge.BridgeBody { Rotation = StationMeetingPointTests.Kerbin } : (UnrecordedCoastBridge.BridgeBody?)null;
            GhostPlaybackLogic.CirclingMemberPidForTesting = i => x.Save.Committed[i].VesselPersistentId;
            Assert.True(unit.RelaunchSchedule.TryGetLadderStartStation(out uint stationA, out _, out _));
            int circled = 0;
            for (long cycle = 0; cycle < 3; cycle++)
            {
                LadderLaunch l = Launch(unit.RelaunchSchedule, cycle);
                LadderCircling c = l.Circling;
                if (c == null)
                    continue;
                circled++;
                double begin = l.LaunchUT + (c.AtUT - unit.SpanStartUT);
                double LoopUT(double ut) => GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(ut, unit.PhaseAnchorUT,
                    unit.SpanStartUT, unit.SpanEndUT - unit.SpanStartUT, unit.RelaunchSchedule, null, 0.0).LoopUT;
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(c.Orbit, StationMeetingPointTests.KerbinMu, out TwoBodyOrbit orbit));
                foreach (double lead in new[] { 1.0, 0.5 * c.LapSeconds, c.LapSeconds, c.Seconds - 1.0 })
                {
                    double now = begin + lead;
                    Assert.Equal(c.AtUT, LoopUT(now), 5);
                    foreach (int i in unit.MemberIndices)
                    {
                        Recording member = x.Save.Committed[i];
                        bool circles = GhostPlaybackLogic.TryGetCirclingOrbit(unit, member, now, LoopUT(now), null, 0, out LoopCircling circling);
                        Assert.True(circles == (member == x.Ship) || member.LoopSyncParentIdx >= 0
                            || GhostPlaybackLogic.IsStartStationPieceHiddenByCircling(unit, i, now, LoopUT(now)),
                            member.VesselName + " " + member.RecordingId + " circles=" + circles + " at lead " + lead);
                        if (!circles)
                            continue;
                        Assert.Equal(lead, circling.LeadSeconds, 4);
                        Vector3d place = orbit.GetPositionAtUT(circling.OrbitUT), start = orbit.GetPositionAtUT(c.AtUT);
                        double gone = (place - start).magnitude;
                        if (lead == c.LapSeconds)
                            Assert.InRange(gone, 0.0, 1.0);
                        else if (lead == 0.5 * c.LapSeconds)
                            Assert.True(gone > 2.0 * 670000.0);
                    }
                }
                Assert.False(GhostPlaybackLogic.TryGetCirclingOrbit(unit, x.Ship, begin - 0.01, LoopUT(begin - 0.01), null, 0, out _));
                Assert.False(GhostPlaybackLogic.TryGetCirclingOrbit(unit, x.Ship, begin + c.Seconds + 0.01, LoopUT(begin + c.Seconds + 0.01), null, 0, out _));
                foreach (int i in unit.MemberIndices)
                    if (x.Save.Committed[i].VesselPersistentId == stationA && unit.StationApproachOf(i) == null)
                    {
                        Assert.False(GhostPlaybackLogic.IsStartStationPieceHiddenByCircling(unit, i, begin - 1.0, LoopUT(begin - 1.0)));
                        Assert.True(GhostPlaybackLogic.IsStartStationPieceHiddenByCircling(unit, i, begin + 1.0, LoopUT(begin + 1.0)));
                        Assert.True(GhostPlaybackLogic.IsStartStationPieceHiddenByCircling(unit, i, begin + c.Seconds + 20.0, LoopUT(begin + c.Seconds + 20.0)));
                    }
            }
            Assert.True(circled > 0);
        }

        // Saved in the middle of the laps, then loaded with B somewhere else: the run under way ends
        // as it would have, to the bit; the announced one is met again.
        [Theory]
        [InlineData("station-direct-recorded")]
        [InlineData("station-phasing-recorded")]
        [InlineData("bdock-redock-transfer-recorded")]
        public void AColdLoadWhileCircling_KeepsTheRun(string fixture)
        {
            Flown x = Load(fixture);
            x.MoveB(50.0);
            GhostPlaybackLogic.LoopUnit unit = x.Build(x.ActivateUT);
            LadderLaunch l = Launch(unit.RelaunchSchedule, 0), next = Launch(unit.RelaunchSchedule, 1);
            double saveUT = l.LaunchUT + (l.Circling.AtUT - unit.SpanStartUT) + 0.4 * l.Circling.Seconds;
            RouteOrchestrator.ReconcileCursorClock(x.Route, unit, saveUT);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(x.Route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);

            foreach (double moved in new[] { 0.0, 0.2, 40.0 })
            {
                NewSession();
                Flown y = Load(fixture);
                y.MoveB(50.0 + moved);
                GhostPlaybackLogic.LoopUnit after = y.Build(saveUT + 1.0, loaded);
                LadderLaunch again = Launch(after.RelaunchSchedule, 0), nextAgain = Launch(after.RelaunchSchedule, 1);
                Assert.Equal(l.LaunchUT, again.LaunchUT);
                Assert.Equal(3, again.Rung);
                Assert.True(LadderCircling.Same(l.Circling, again.Circling));
                Assert.Equal(l.Circling.Orbit.semiMajorAxis, again.Circling.Orbit.semiMajorAxis, 3);
                Assert.Equal(l.Circling.Orbit.startUT, again.Circling.Orbit.startUT);
                Assert.Equal(unit.RelaunchSchedule.LadderExtraSeconds(0), after.RelaunchSchedule.LadderExtraSeconds(0));
                Assert.Equal(GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(saveUT + 1.0, unit.PhaseAnchorUT, unit.SpanStartUT,
                        unit.SpanEndUT - unit.SpanStartUT, unit.RelaunchSchedule, null, 0.0).LoopUT,
                    GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(saveUT + 1.0, after.PhaseAnchorUT, after.SpanStartUT,
                        after.SpanEndUT - after.SpanStartUT, after.RelaunchSchedule, null, 0.0).LoopUT, 6);
                if (moved < 40.0)
                {
                    Assert.Equal(next.LaunchUT, nextAgain.LaunchUT, 6);
                    Assert.Equal(next.Circling?.Laps, nextAgain.Circling?.Laps);
                    Assert.Equal(LadderLaunchSource.Commitment, nextAgain.Source);
                }
                Assert.InRange(Math.Abs(nextAgain.DestinationErrorSeconds), 0.0, 20.0);
            }
        }

        // The refusal is named beside the coast; the switch is on, and off nothing asks and nothing is said.
        [Fact]
        public void TheBuildLineNamesARefusal_AndTheSwitchIsOn()
        {
            Flown x = Load(D.Fixture);
            // Velocities that do not fit the recorded positions, and no coast: no orbit to be had.
            x.Ship.OrbitSegments.Clear();
            foreach (TrackSection section in x.Ship.TrackSections)
                foreach (List<TrajectoryPoint> points in new[] { section.frames, section.bodyFixedFrames })
                    for (int i = 0; i < (points?.Count ?? 0); i++)
                    {
                        TrajectoryPoint p = points[i];
                        p.velocity *= 0.5f;
                        points[i] = p;
                    }
            Assert.True(x.Build(x.ActivateUT).RelaunchSchedule.IsStationLadder);
            Assert.Contains(lines, z => z.Contains("station ladder: base=[none]") && z.Contains(" circling=[none: NoInstants] "));

            StationLadder.CirclingEnabledForTesting = null;
            Assert.True(StationLadder.CirclingEnabled);
            StationLadder.CirclingEnabledForTesting = false;
            NewSession();
            lines.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            x = Load(D.Fixture);
            x.MoveB(50.0);
            LadderLaunch l = Launch(x.Build(x.ActivateUT).RelaunchSchedule, 0);
            Assert.NotEqual(3, l.Rung);
            Assert.DoesNotContain(lines, z => z.Contains("ircling"));
        }
    }
}
