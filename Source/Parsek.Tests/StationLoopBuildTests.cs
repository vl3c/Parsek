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
            Assert.Contains("method=both-stations refused=[long-wait: ", PlanLine());
            Assert.Contains(lines, l => l.Contains(" loops between its stations: start=2710512000 destination=2710513000 "));
            Assert.Equal(471.57, unit.SpanStartUT, 2);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.Null(s.PathTurn);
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

        // The recorded stations line up every 1.35 years, and the loop waits for that.
        [Fact]
        public void StationsThatLineUpLessThanOnceAYear_AreWaitedFor()
        {
            F.Loaded f = Flight(raised: false);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Build(f, Loop(f)).UnitsByOwner.Values);
            Assert.Contains("method=both-stations refused=[long-wait: ", PlanLine());
            OrbitSegment a = f.Source.Live[F.StationAPid].Elements, b = f.Source.Live[F.StationBPid].Elements;
            double at = 4201.56 + 0.5 * BallisticExtrapolator.KerbinCalendarSecondsPerYear;
            for (int i = 0; i < 5; i++)
            {
                at = unit.Launches.NextLaunchUT(at + 1.0);
                double shift = at - unit.SpanStartUT;
                Assert.InRange((At(a, at) - At(a, unit.SpanStartUT)).magnitude, 0.0, 500.0);
                Assert.InRange((At(b, F.FirstBDockUT + shift) - At(b, F.FirstBDockUT)).magnitude, 0.0, 41000.0);
            }
        }

        // Two stations on one orbit that are never in place together: Station A is, every time.
        [Fact]
        public void StationsThatNeverLineUp_LeaveTheRealStart()
        {
            F.Loaded f = Flight(raised: false);
            OrbitSegment a = f.Source.Live[F.StationAPid].Elements;
            Change(f, F.StationBPid, o =>
            {
                o.Elements.semiMajorAxis = a.semiMajorAxis;
                o.Elements.meanAnomalyAtEpoch += 0.5;
                return o;
            });
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Build(f, Loop(f)).UnitsByOwner.Values);
            Assert.Contains("method=both-stations refused=[long-wait: ", PlanLine());
            Assert.Contains(lines, l => l.Contains(" (takes the closest launch) "));
            double at = 4201.56;
            for (int i = 0; i < 5; i++)
            {
                double next = unit.Launches.NextLaunchUT(at + 1.0);
                Assert.InRange(next - at, 0.0, 1.01 * Lap(a));
                at = next;
                Assert.InRange((At(a, at) - At(a, unit.SpanStartUT)).magnitude, 0.0, 500.0);
            }
        }

        // A loop asked for more often than its flight is long flies copies side by side, and keeps them.
        [Fact]
        public void CopiesThatOverlap_KeepTheTimingTheyHave()
        {
            F.Loaded f = Flight();
            Mission m = Loop(f, 60.0);
            Assert.Single(Build(f, m).UnitsByOwner);
            Assert.Contains("; both-stations: copies-overlap; ", PlanLine());
            Assert.DoesNotContain(lines, l => l.Contains("Loop destination lock:"));
            m.LoopIntervalSeconds = 5000.0;
            Assert.Single(Build(f, m).UnitsByOwner);
            Assert.Contains("method=both-stations refused=[long-wait: ", PlanLine());
        }

        // A loop the player only switched on flies one ship after the other between its real stations.
        [Theory]
        [InlineData(LoopTimeUnit.Sec, 10.0)]
        [InlineData(LoopTimeUnit.Auto, 0.0)]
        public void AnIntervalNobodySet_IsTimedByBothStations(LoopTimeUnit unit, double interval)
        {
            F.Loaded f = Flight();
            Mission m = Loop(f, interval);
            m.LoopTimeUnit = unit;
            Assert.Single(Build(f, m).UnitsByOwner);
            Assert.Contains("method=both-stations refused=[long-wait: ", PlanLine());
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
            Assert.Contains("2710512000=Match", first);
            Assert.Contains("2710513000=Match", first);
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

        // ---- on to a third station: lane LSD-18's flight, A 471.6, B 646.25 for two laps, C 8806.99 ----

        private const uint TrioA = 2710512000u, TrioB = 2710513000u, TrioC = 2710514000u;
        private const double TrioDockB = 646.25, TrioDockC = 8806.99;

        /// <summary>The flight, Station B raised so that A and B line up more than once a year.</summary>
        private static F.Loaded Trio()
        {
            ConfigNode tree = Assert.Single(FixtureCorpus.ScenarioNode(System.IO.Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), RouteThreeStationStayLaneTests.Fixture)).GetNodes("RECORDING_TREE"));
            F.Loaded f = F.Load(RouteThreeStationStayLaneTests.Fixture, tree.GetValue("id"));
            Change(f, TrioB, o => { o.Elements.semiMajorAxis += 350.0; return o; });
            return f;
        }

        // Trimmed to what the tug flew from its undock at A to its dock with C.
        private static Mission TrioLoop(F.Loaded f)
        {
            var m = new Mission("m", f.Tree.Id, "Tug")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 20000.0, LoopAnchorUT = 16870.0,
            };
            foreach (MissionCompositionNode node in Nodes(MissionCompositionBuilder.Build(MissionStructureBuilder.Build(f.Tree))))
                if (node.IsSelectable && (node.StartUT < 471.0 || node.EndUT > 8810.0 || node.HeadLegId.EndsWith("/seg1")))
                    m.ExcludedIntervalKeys.Add(node.HeadLegId);
            return m;
        }

        private string LoopLine() => lines.Last(l => l.Contains(" loops between its stations: "));

        // The dock at C falls when the real C is where it was, by the unit's own clock, on every launch. These three
        // stand on almost one orbit, where docked laps move little (StationLoopChainTests has the pairs they do):
        // a launch meets all three about once in 24 days, by hundreds of docked laps or a few of the coast after B.
        [Fact]
        public void OnToAThirdStation_EveryLaunchWaitsUntilItIsInPlace()
        {
            F.Loaded f = Trio();
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Build(f, TrioLoop(f)).UnitsByOwner.Values);
            Assert.Contains("method=both-stations refused=[long-wait: ", PlanLine());
            Assert.Contains(" next=2710514000 in place stay=[653.43..6523.49 lap=1958.57s recorded=2] coast=[6614.63..8552.49 ", LoopLine());
            OrbitSegment b = f.Source.Live[TrioB].Elements, c = f.Source.Live[TrioC].Elements;
            double at = 16869.0;
            for (int i = 0; i < 30; i++)
            {
                at = unit.Launches.NextLaunchUT(at + 1.0);
                Assert.True(unit.RelaunchSchedule.TryGetLadderLaunchAfter(at - 0.5, out LadderLaunch launch));
                Assert.Equal(at, launch.LaunchUT);
                double shift = at - unit.SpanStartUT;
                double later = (launch.Later ?? new LadderWait[0]).Sum(w => w.Steps * w.StepSeconds) + (launch.UndockWaits?.Sum() ?? 0.0);
                Assert.InRange((At(b, TrioDockB + shift) - At(b, TrioDockB)).magnitude, 0.0, 41000.0);
                Assert.InRange((At(c, TrioDockC + shift + later) - At(c, TrioDockC)).magnitude, 0.0, 41000.0);
            }
            Assert.DoesNotContain(lines, l => l.Contains("flies on to station 2710514000 as recorded"));
            // Drawn against the real station at both docks.
            Assert.Equal(TrioB, unit.StationApproach.StationPid);
            Assert.Equal(TrioC, unit.StationApproach.Next.StationPid);
        }

        // Back at A before or after C is a leg like the others; a stop on the ground before C is none.
        [Fact]
        public void WithAThirdStation_TheNextStopInOrbitIsWaitedFor()
        {
            int WayOn(params uint[] stops)
            {
                var trip = new MissionTrip { StartStation = new MissionTripStation(1u, null), StartStationPid = 1u, StartUndockUT = 1.0 };
                for (int i = 0; i < stops.Length; i++)
                    trip.AddStop(stops[i], null, 100.0 * (i + 1), stops[i] == 9u);
                Assert.Equal(trip.WayOnIndex >= 0, MissionLoopUnitBuilder.WaitsForNext(trip));
                return trip.WayOnIndex;
            }
            Assert.Equal(1, WayOn(2u, 3u));
            Assert.Equal(1, WayOn(2u, 3u, 4u));
            Assert.Equal(1, WayOn(2u, 1u, 3u));
            Assert.Equal(1, WayOn(2u, 3u, 1u));
            Assert.Equal(-1, WayOn(2u, 1u));
            Assert.Equal(-1, WayOn(2u, 9u, 3u));
            Assert.Equal(-1, WayOn(2u));
        }

        // catches: a loop kept from before the third station moved.
        [Fact]
        public void TheSignature_FollowsTheThirdStation()
        {
            F.Loaded f = Trio();
            Mission m = TrioLoop(f);
            Build(f, m);
            string first = Signature(f, m);
            Assert.Equal(first, Signature(f, m));
            f.Source.Live.Remove(TrioC);
            Assert.NotEqual(first, Signature(f, m));
        }

        // The lane's drive: Station A's own row taken out as its include click does, an interval as long as
        // the flight, switched on at about UT 7360.
        [Fact]
        public void LaneLsd23_LeavesTheRealStationA_AndDocksWithTheRealStationB()
        {
            F.Loaded f = RouteStationLadderDirectLaneTests.LoadLane();
            Mission Lane(double interval, double anchorUT)
            {
                var m = new Mission("m", f.Tree.Id, "LSD5 Tug")
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = interval, LoopAnchorUT = anchorUT,
                };
                MissionVesselRow row = Assert.Single(MissionVesselRowBuilder.Build(
                    MissionCompositionBuilder.Build(MissionStructureBuilder.Build(f.Tree))),
                    r => r.OwnerHeadId == "e6c11e6cd03545399e7608354c127c08");
                Assert.True(MissionVesselRowBuilder.ApplyVesselInclusion(row, false, m.ExcludedIntervalKeys) > 0);
                return m;
            }
            foreach (double anchorUT in new[] { 7350.0, 7440.0 })
            {
                StationLaunchCommitment.ResetForTesting();
                GhostPlaybackLogic.LoopUnit unit = Assert.Single(Build(f, Lane(20000.0, anchorUT)).UnitsByOwner.Values);
                Assert.Contains("method=both-stations refused=[long-wait: ", PlanLine());
                double launch = unit.Launches.NextLaunchUT(anchorUT), shift = launch - unit.SpanStartUT;
                Assert.Equal(59762.79, launch, 2);
                OrbitSegment a = f.Source.Live[TrioA].Elements, b = f.Source.Live[TrioB].Elements;
                Assert.InRange((At(a, launch) - At(a, unit.SpanStartUT)).magnitude, 0.0, 100.0);
                Assert.InRange((At(b, 2674.77 + shift) - At(b, 2674.77)).magnitude, 8000.0, 9000.0);
                LoopStationApproachPlan plan = unit.StationApproach;
                Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
                Assert.Equal(new[] { "1133.18", "1153.18", "1629.82" }, new[] { plan.MeetingUT, plan.HandOverEndUT, plan.DockUT }
                    .Select(ut => (ut - unit.SpanStartUT).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)));
            }
            // An interval the player set shorter than the flight: copies side by side, and no station times them.
            Build(f, Lane(60.0, 7360.0));
            Assert.Contains("method=none refused=[long-wait: ", PlanLine());
            Assert.Contains("; both-stations: copies-overlap; ", PlanLine());
        }

        // The same flight with no row touched: the tug flies up to Station A for 98.6 s, docks, leaves and docks
        // with Station B. It waits for both like the lane's, docks with the real A, and nothing the recording
        // has of A or of the docked pair is drawn beside the real one. A flight cut to begin docked, or right at
        // the undock, hides the same.
        [Theory]
        [InlineData(double.NegativeInfinity, 939.95, true)]
        [InlineData(1000.0, 1038.53, false)]
        [InlineData(1040.0, 1044.95, false)]
        public void AFlightWithStationAsOwnRowLeftIn_LeavesTheRealStationA(double cutUT, double startUT, bool fliesToA)
        {
            F.Loaded f = RouteStationLadderDirectLaneTests.LoadLane();
            var m = new Mission("m", f.Tree.Id, "LSD5 Tug")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = 7350.0,
            };
            foreach (MissionCompositionNode node in Nodes(MissionCompositionBuilder.Build(MissionStructureBuilder.Build(f.Tree))))
                if (node.IsSelectable && node.StartUT < cutUT)
                    m.ExcludedIntervalKeys.Add(node.HeadLegId);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Build(f, m).UnitsByOwner.Values);
            Assert.Contains("method=both-stations refused=[long-wait: ", PlanLine());
            Assert.Equal(startUT, unit.SpanStartUT, 2);
            // The lane's launch, as much earlier as the flight begins before the undock at 1044.95.
            Assert.Equal(59762.79 - (1044.95 - startUT), unit.Launches.NextLaunchUT(7350.0), 1);
            OrbitSegment a = f.Source.Live[TrioA].Elements, b = f.Source.Live[TrioB].Elements;
            double at = 7349.0;
            for (int i = 0; i < 20; i++)
            {
                at = unit.Launches.NextLaunchUT(at + 1.0);
                double shift = at - unit.SpanStartUT;
                Assert.InRange((At(a, 1038.53 + shift) - At(a, 1038.53)).magnitude, 0.0, 100.0);
                Assert.InRange((At(b, 2674.77 + shift) - At(b, 2674.77)).magnitude, 0.0, 41000.0);
            }

            LoopStationApproachPlan start = unit.StationApproach, next = start.Next;
            Assert.True(start.IsStartDock);
            Assert.Equal(TrioA, start.StationPid);
            Assert.Equal(fliesToA, start.CarrierIndex >= 0);
            Assert.Equal(TrioB, next.StationPid);
            Assert.Null(next.Next);
            if (fliesToA)
            {
                Assert.Equal(1038.53, start.DockUT, 2);
                LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(
                    unit, start.CarrierIndex, at + 1035.0 - unit.SpanStartUT, 1035.0);
                Assert.Equal(0.0, frame.LeftoverSeconds);
                Assert.True(frame.IsActive);
            }

            var live = new BothLive();
            foreach (int member in unit.MemberIndices)
            {
                Recording rec = f.Committed[member];
                double ut = 0.5 * (unit.MemberStartUT(member, rec.StartUT) + unit.MemberEndUT(member, rec.EndUT));
                bool ofAStation = rec.StartUT < 1045.0 && rec.StartUT > 1038.0 && !(rec.VesselPersistentId != TrioA && rec.StartUT > 1044.0)
                    || rec.StartUT > 2674.0 && !(rec.VesselPersistentId != TrioB && rec.StartUT > 2680.0);
                Assert.True(ofAStation == GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                    unit, member, at + ut - unit.SpanStartUT, ut, live), rec.RecordingId + " " + rec.VesselName);
            }
        }

        private sealed class BothLive : IStationApproachLiveQuery
        {
            public bool IsStationLive(LoopStationApproachPlan plan, double frameUT) => true;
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

        // From a station and back to it with no other on the way: the reading is held to that station at the return dock.
        // One that never comes back, and one left on the ground, has nothing in space to wait for.
        [Fact]
        public void BackToTheStationItLeft_IsATrip_HeldToTheReturnDock()
        {
            MissionTrip Trip(uint docksWith, bool onGround = false)
            {
                var station = new MissionTripStation(1u, null);
                var trip = new MissionTrip
                {
                    Start = MissionTripStart.Station, StartStation = station, StartStationPid = 1u, StartUndockUT = 100, StartOnGround = onGround,
                };
                trip.AddStop(docksWith, null, 500, false);
                return trip;
            }
            MissionTrip back = Trip(1u);
            Assert.Same(back, MissionLoopUnitBuilder.LoopTripOf(back, false, out string refusal));
            Assert.Null(refusal);
            Assert.False(back.DestinationFocus.IsSet);
            Assert.Equal((1u, 500.0), (back.LockFocus.StationPid, back.LockFocus.DockUT));
            Assert.Equal(2u, Trip(2u).LockFocus.StationPid);
            Assert.Null(MissionLoopUnitBuilder.LoopTripOf(Trip(1u, onGround: true), false, out refusal));
            Assert.Null(MissionLoopUnitBuilder.LoopTripOf(back, true, out refusal));
            Assert.Equal(LaunchRefusals.CopiesOverlap, refusal);
        }
    }
}
