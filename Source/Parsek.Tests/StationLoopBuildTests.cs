using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A looped mission between two orbiting stations through the whole unit build
    /// (docs/dev/route-and-loop-rules.md, station-to-station): lane LSD-6's flight, Station A 471.57 to
    /// Station B 633.95, with no route. The two recorded stations stand on almost one orbit and line up
    /// once in 1.35 Kerbin years, so the cells that need a loop timed by both raise Station B by 350 m.
    /// </summary>
    [Collection("Sequential")]
    public class StationLoopBuildTests : IDisposable
    {
        private const double SaveUT = 3901.57;
        private readonly List<string> lines = new List<string>();

        public StationLoopBuildTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        /// <summary>The flight with Station B raised so that both stations line up every few weeks, B still
        /// passing its recorded place; or as recorded.</summary>
        private static F.Loaded Flight(bool raised = true)
        {
            F.Loaded f = F.Load();
            if (raised)
                Change(f, F.StationBPid, o =>
                {
                    // The same place at the first dock after the save, on a slightly longer lap.
                    double at = o.Elements.epoch, lap = Lap(o.Elements), k = Math.Ceiling((at - F.FirstBDockUT) / lap);
                    double back = F.FirstBDockUT + k * lap - at;
                    o.Elements.semiMajorAxis += 350.0;
                    o.Elements.meanAnomalyAtEpoch += 2.0 * Math.PI * (back / lap - back / Lap(o.Elements));
                    return o;
                });
            return f;
        }

        private static void Change(F.Loaded f, uint pid, Func<StationLiveOrbit, StationLiveOrbit> change)
            => f.Source.Live[pid] = change(f.Source.Live[pid]);

        private static double Lap(OrbitSegment o) => 2.0 * Math.PI
            * Math.Sqrt(Math.Pow(o.semiMajorAxis, 3) / StationMeetingPointTests.KerbinMu);

        private static Vector3d At(OrbitSegment o, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                o, StationMeetingPointTests.KerbinMu, out BallisticExtrapolator.TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        // The mission trimmed to the tug's leg from A to its first dock with B, 162.38 s long.
        private static Mission Loop(F.Loaded f, double interval = 200.0)
        {
            var m = new Mission("m", F.TreeId, "Tug")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = interval, LoopAnchorUT = 4201.57,
            };
            foreach (MissionCompositionNode node in Nodes(MissionCompositionBuilder.Build(MissionStructureBuilder.Build(f.Tree))))
                if (node.IsSelectable && node.HeadLegId != F.TugToB)
                    m.ExcludedIntervalKeys.Add(node.HeadLegId);
            return m;
        }

        private static IEnumerable<MissionCompositionNode> Nodes(IEnumerable<MissionCompositionNode> roots)
            => roots.SelectMany(n => new[] { n }.Concat(Nodes(n.Children)));

        private static GhostPlaybackLogic.LoopUnitSet Build(F.Loaded f, Mission m) => MissionLoopUnitBuilder.Build(
            new List<Mission> { m }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        private static string Signature(F.Loaded f, Mission m) => MissionLoopUnitBuilder.BuildSignature(
            new List<Mission> { m }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        private string PlanLine() => lines.Last(l => l.Contains("Launch plan: "));

        [Fact]
        public void TheLoop_LeavesTheRealStart_WhenTheDestinationIsWhereItWas()
        {
            F.Loaded f = Flight();
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Build(f, Loop(f)).UnitsByOwner.Values);
            Assert.Contains("method=both-stations refused=[]", PlanLine());
            Assert.Contains(lines, l => l.Contains(" loops between its stations: start=2710512000 destination=2710513000 "));
            Assert.Equal(471.57, unit.SpanStartUT, 2);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.False(s.TurnsWithGround);
            OrbitSegment a = f.Source.Live[F.StationAPid].Elements, b = f.Source.Live[F.StationBPid].Elements;
            double at = 4201.56, previousEnd = 4201.57;
            for (int i = 0; i < 40; i++)
            {
                at = unit.Launches.NextLaunchUT(at + 1.0);
                Assert.True(at >= previousEnd - 1e-3);
                double shift = at - unit.SpanStartUT;
                previousEnd = at + unit.SpanEndUT - unit.SpanStartUT;
                Assert.InRange((At(a, at) - At(a, unit.SpanStartUT)).magnitude, 0.0, 500.0);
                Assert.InRange((At(b, F.FirstBDockUT + shift) - At(b, F.FirstBDockUT)).magnitude, 0.0, 41000.0);
            }
            // The approach is the destination's.
            Assert.Equal(F.StationBPid, unit.StationApproach.StationPid);
        }

        // The recorded stations: only the destination is timed, and the reason is in the log once.
        [Fact]
        public void StationsThatLineUpLessThanOnceAYear_TimeTheDestinationAlone()
        {
            F.Loaded f = Flight(raised: false);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Build(f, Loop(f)).UnitsByOwner.Values);
            Assert.Contains("refused=[both-stations: stations-never-line-up; ", PlanLine());
            Assert.Contains("method=whole-periods", PlanLine());
            Assert.Single(lines, l => l.Contains(" loops by its destination alone: " + StationLadder.LoopNeverLinesUp));
            OrbitSegment b = f.Source.Live[F.StationBPid].Elements;
            double at = 4201.56;
            for (int i = 0; i < 5; i++)
            {
                at = unit.Launches.NextLaunchUT(at + 1.0);
                double shift = at - unit.SpanStartUT;
                Assert.InRange((At(b, F.FirstBDockUT + shift) - At(b, F.FirstBDockUT)).magnitude, 0.0, 41000.0);
            }
        }

        // Only the destination stops a loop: with the start station gone or moved it flies on by the
        // destination alone, and with the destination moved it stops.
        [Fact]
        public void TheStartStationGoneOrMoved_KeepsTheLoopFlying_TheDestinationMovedStopsIt()
        {
            foreach (Action<F.Loaded> change in new Action<F.Loaded>[]
            {
                g => g.Source.Live.Remove(F.StationAPid),
                g => Change(g, F.StationAPid, o => { o.Elements.semiMajorAxis += 20000.0; return o; }),
            })
            {
                Reset();
                ParsekLog.TestSinkForTesting = l => lines.Add(l);
                ParsekLog.VerboseOverrideForTesting = true;
                lines.Clear();
                F.Loaded f = Flight();
                change(f);
                Assert.Single(Build(f, Loop(f)).UnitsByOwner);
                Assert.Contains("method=whole-periods refused=[both-stations: st", PlanLine());
                Assert.Single(lines, l => l.Contains(" loops by its destination alone: "));
            }
            F.Loaded moved = Flight();
            Change(moved, F.StationBPid, o => { o.Elements.semiMajorAxis += 20000.0; return o; });
            Assert.Empty(Build(moved, Loop(moved)).UnitsByOwner);
        }

        // A loop asked for more often than its flight is long flies copies side by side, and keeps them.
        [Fact]
        public void CopiesThatOverlap_KeepTheTimingTheyHave()
        {
            F.Loaded f = Flight();
            Mission m = Loop(f, 60.0);
            Assert.Single(Build(f, m).UnitsByOwner);
            Assert.Contains("refused=[both-stations: copies-overlap; ", PlanLine());
            Assert.DoesNotContain(lines, l => l.Contains("Loop destination lock:"));
            m.LoopIntervalSeconds = 5000.0;
            Assert.Single(Build(f, m).UnitsByOwner);
            Assert.Contains("method=both-stations refused=[]", PlanLine());
        }

        // An interval nobody set is shorter than any flight. Whether that asks for copies is one constant.
        [Theory]
        [InlineData(LoopTimeUnit.Sec, 10.0, 10.0, true, false)]
        [InlineData(LoopTimeUnit.Auto, 10.0, 30.0, true, false)]
        [InlineData(LoopTimeUnit.Sec, 60.0, 60.0, true, true)]
        [InlineData(LoopTimeUnit.Min, 10.0, 10.0, true, true)]
        [InlineData(LoopTimeUnit.Sec, 200.0, 200.0, false, false)]
        public void WhichIntervalsAskForCopies(LoopTimeUnit unit, double interval, double cadence, bool asks, bool asksWhenUntouchedDoesNot)
        {
            var m = new Mission("m", F.TreeId, "Tug") { LoopTimeUnit = unit, LoopIntervalSeconds = interval };
            Assert.Equal(asks, MissionLoopUnitBuilder.CopiesOverlap(m, cadence, 162.38, untouchedAsks: true));
            Assert.Equal(asksWhenUntouchedDoesNot, MissionLoopUnitBuilder.CopiesOverlap(m, cadence, 162.38, untouchedAsks: false));
        }

        // catches: a unit kept from before the start station moved along its orbit.
        [Fact]
        public void TheSignature_FollowsBothStations_AndNotTheClock()
        {
            F.Loaded f = Flight();
            Mission m = Loop(f);
            Build(f, m);
            string first = Signature(f, m);
            Assert.Contains("SO:", first);
            foreach (uint pid in f.Source.Live.Keys.ToList())
                Change(f, pid, o => { o.ReadUT = 9000.0; return o; });
            Assert.Equal(first, Signature(f, m));
            Change(f, F.StationAPid, o => { o.Elements.meanAnomalyAtEpoch += 0.05; return o; });
            string shifted = Signature(f, m);
            Assert.NotEqual(first, shifted);
            Change(f, F.StationBPid, o => { o.Elements.meanAnomalyAtEpoch += 0.05; return o; });
            Assert.NotEqual(shifted, Signature(f, m));
        }

        // A run that has left keeps its launch when the next reading of the stations would not have
        // launched it, whichever scene builds next.
        [Fact]
        public void ARunUnderWay_KeepsItsLaunch()
        {
            F.Loaded f = Flight();
            Mission m = Loop(f);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Build(f, m).UnitsByOwner.Values);
            double launch = unit.Launches.NextLaunchUT(4201.0), now = launch + 100.0;
            void Clock() { foreach (uint pid in f.Source.Live.Keys.ToList()) Change(f, pid, o => { o.ReadUT = now; return o; }); }
            Clock();
            StationLockMemo.ResetForTesting();
            Build(f, m);
            Change(f, F.StationAPid, o => { o.Elements.meanAnomalyAtEpoch += 0.2; return o; });
            StationLockMemo.ResetForTesting();
            GhostPlaybackLogic.LoopUnit again = Assert.Single(Build(f, m).UnitsByOwner.Values);
            Assert.True(again.Launches.TryGetActive(now, out long n));
            Assert.Equal(launch, again.Launches.LaunchUT(n));
        }

        // The setting off: the loop is timed as before 1.0.6, by no station at all here.
        [Fact]
        public void WhatIsNoTripBetweenStations_IsLeftAlone()
        {
            Assert.Null(MissionLoopUnitBuilder.LoopTripOf(null, false, out string refusal));
            Assert.Null(refusal);
            Assert.Null(MissionLoopUnitBuilder.LoopTripOf(new MissionTrip(), true, out refusal));
            Assert.Null(refusal);
        }
    }
}
