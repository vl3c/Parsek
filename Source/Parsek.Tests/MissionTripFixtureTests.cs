using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Step 1 of the one launch planner (docs/dev/plans/plan-one-launch-planner.md): on every
    /// committed flight a supply route can be made from, the trip read from the recording alone
    /// names the same start station, destination, return dock and next station as the route.
    /// </summary>
    [Collection("Sequential")]
    public class MissionTripFixtureTests : IDisposable
    {
        private readonly List<string> lines = new List<string>();
        private readonly ITestOutputHelper output;

        public MissionTripFixtureTests(ITestOutputHelper output)
        {
            this.output = output;
            ResetAll();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ResetAll();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            ParsekTimeFormat.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        // Every committed flight a supply route repeats, with and without its snapshots. The 8c677bba
        // flight only took cargo: a route made of it before 2026-12-29 still runs, a new one is refused,
        // so the routes here are read as stored ones.
        public static IEnumerable<object[]> RouteFlights() =>
            from flight in new[]
            {
                ("bdock-origin-redock-recorded", "0e655dc8"),
                ("bdock-recorded", "8c677bba"),
                ("bdock-recorded-career", "8c677bba"),
                ("bdock-redock-transfer-recorded", "78573ea3"),
                ("bdock-relative-recorded", "55111233"),
                ("bdock-second-dock-recorded", "8c677bba"),
                ("bdock-station-flown-recorded", "b2e446d0"),
                ("depot-route-ground-stop-derived", "c9ef80ee"),
                ("depot-route-recorded", "c9ef80ee"),
                ("depot-route-recorded-career", "c9ef80ee"),
                ("duna-station-ike-recorded", "3daf0cff"),
                ("ike-station-recorded", "3daf0cff"),
                ("duna-station-landing-recorded", "3daf0cff"),
                ("duna-two-stations-recorded", "3daf0cff"),
                ("interbody-route-recorded", "02382fcd"),
                ("interbody-route-recorded", "3daf0cff"),
                ("rover-relay-c-recorded", "88c012a6"),
                ("rover-relay-c-recorded-career", "88c012a6"),
                ("rover-relay-recorded", "87fba47a"),
                ("rover-route-recorded", "73e50f1e"),
                ("rover-route-recorded-career", "73e50f1e"),
                ("station-direct-recorded", "52781a54"),
                ("station-phasing-recorded", "d06a8384"),
                ("station-stay-recorded", "fc76ecde"),
                ("station-trio-recorded", "5dbf9479"),
            }
            from snapshots in new[] { false, true }
            select new object[] { flight.Item1, flight.Item2, snapshots };

        [Theory]
        [MemberData(nameof(RouteFlights))]
        public void RouteFlight_TripNamesTheRoutesStations(string fixture, string treePrefix, bool snapshots)
        {
            F.Loaded f = Load(fixture, treePrefix, snapshots);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(f.Tree, storedWhole: true);
            Assert.True(analysis.IsEligible, analysis.RejectDetail);
            Route route = RouteBuilder.BuildRoute(analysis, f.Tree,
                new RouteBuilder.RouteCreationInputs { Name = "Trip", DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => "route-trip", RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
            Assert.NotNull(route);
            RouteStore.AddRoute(route);

            MissionLoopUnitBuilder.Build(new List<Mission> { RouteBackingMission.BuildMission(route, f.Committed.Max(r => r.EndUT)) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source);

            string line = lines.Last(l => l.Contains("Mission trip: "));
            output.WriteLine(line);
            Assert.Contains("problem=none", line);
            Assert.EndsWith("route=same", line);
        }

        // catches: a launch timed to another station when the stations come from the recording and not
        // from the cargo. Every trim of every route flight builds the same loop unit and the same
        // station readings from the trip it reads as from the one the route knows, which times it once
        // the recording cannot be read.
        [Theory]
        [MemberData(nameof(RouteFlights))]
        public void EveryTrimOfARoute_IsTimedTheSameByTheReadTripAndTheKnownOne(string fixture, string treePrefix, bool snapshots)
        {
            RecordingTree whole = Load(fixture, treePrefix, false).Tree;
            List<string> windows = RouteTrimService.CargoWindowIds(whole, RouteAnalysisEngine.AnalyzeTree(whole, RouteAnalysisLogMode.Quiet));
            int built = 0;
            for (int start = 0; start <= windows.Count; start++)
                for (int end = start + 1; end <= windows.Count; end++)
                {
                    var trim = new RouteTrimChoice
                    {
                        Start = start == 0 ? new RouteStartChoice()
                            : new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = windows[start - 1] },
                        EndWindowId = end < windows.Count ? windows[end - 1] : null,
                    };
                    string read = TimedBy(fixture, treePrefix, snapshots, trim, true, out string readLine);
                    if (read == null)
                        continue;
                    built++;
                    output.WriteLine($"start={start} end={end} {readLine}");
                    Assert.EndsWith("route=same", readLine);
                    Assert.Equal(TimedBy(fixture, treePrefix, snapshots, trim, false, out string knownLine), read);
                    Assert.EndsWith(MissionTripReader.ProblemDockPartner + " route=used", knownLine);
                }
            Assert.True(built > 0);
        }

        // catches: the time between runs told before the route exists that is not the one the created
        // route flies, and a look at it that leaves something behind for the next build.
        [Theory]
        [MemberData(nameof(RouteFlights))]
        public void TheTimeBetweenRunsInTheCreateWindow_IsTheCreatedRoutes(string fixture, string treePrefix, bool snapshots)
        {
            F.Loaded f = Load(fixture, treePrefix, snapshots);
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            f.Committed.ForEach(RecordingStore.AddCommittedInternal);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = f.Source;
            double now = f.Committed.Max(r => r.EndUT) + 100.0;
            RouteTrimPreview preview = RouteTrimService.Preview(f.Tree, null, storedWhole: true);
            Assert.True(preview.Eligible, preview.Sentence);
            Route scratch = preview.Scratch;
            var before = (scratch.RunLengthSeconds, scratch.DispatchInterval, scratch.LoopAnchorUT);
            string scratchMission = RouteBackingMission.MissionIdFor(scratch);

            RouteTrimService.FillRunGaps(preview, now);

            string line = lines.Last(l => l.Contains("Trim run gaps: "));
            output.WriteLine(RouteTrimPresentation.SummaryLine("Route", preview, null) + " | " + line);
            Assert.Equal(before, (scratch.RunLengthSeconds, scratch.DispatchInterval, scratch.LoopAnchorUT));
            Assert.Null(StationLaunchCommitment.LaunchesForTesting(scratchMission));
            Assert.False(StationLoopCancel.TryGetRouteBackingReading(scratchMission, out _)
                || StationLoopCancel.TryGetRouteBackingOriginReading(scratchMission, out _)
                || StationLoopCancel.TryGetRouteBackingNextReading(scratchMission, out _));

            // The route itself, switched on at that moment, on the run length it settles on.
            Route route = RouteBuilder.BuildRoute(RouteAnalysisEngine.AnalyzeTree(f.Tree, storedWhole: true), f.Tree,
                new RouteBuilder.RouteCreationInputs { Name = "Trip", DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => "route-trip", RouteStatus.Active, allowIntervalBelowTransit: true).Route;
            if (preview.TransitSeconds < route.TransitDuration)
                route.RunLengthSeconds = preview.TransitSeconds;
            route.DispatchInterval = RouteCadence.DeriveDispatchInterval(route.CadenceMultiplier, route.RunSeconds);
            route.LoopAnchorUT = now;
            RouteStore.AddRoute(route);
            LaunchTimings launches = RouteOrchestrator.ResolveLoopUnit(route, now).Value.Launches;
            double first = launches.NextLaunchUT(now - 1.0), at = first, longest = 0.0;
            Assert.False(double.IsNaN(first));
            for (int i = 0; i < 8; i++)
            {
                double next = launches.NextLaunchUT(at + 1.0);
                longest = Math.Max(longest, next - at);
                at = next;
            }
            Assert.False(preview.NoLaunchFound);
            Assert.InRange(preview.RunGapSeconds, (at - first) / 8.0 - 1.0, (at - first) / 8.0 + 1.0);
            Assert.InRange(preview.LongestRunGapSeconds, longest - 1.0, longest + 1.0);
        }

        // A flight between planets, over the stock planets the save itself does not name.
        [Fact]
        public void TheTimeBetweenRunsOfATransferRoute_IsItsWindow()
        {
            F.Loaded f = Load("interbody-route-recorded", "3daf0cff", false);
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            f.Committed.ForEach(RecordingStore.AddCommittedInternal);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            RouteTrimPreview preview = RouteTrimService.Preview(f.Tree, null);

            RouteTrimService.FillRunGaps(preview, f.Committed.Max(r => r.EndUT) + 100.0);

            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            Assert.Contains("basis=ReaimWindows", lines.Last(l => l.Contains("Trim run gaps: ")));
            Assert.InRange(preview.RunGapSeconds, 19.6e6, 19.7e6); // the Kerbin to Duna synodic period
            Assert.EndsWith(" Runs about every 2y 57d.", RouteTrimPresentation.SummaryLine("Route", preview, null));
        }

        // The loop unit and the station readings of the route a trim makes, null when it makes none.
        // Its first ten launches and when each comes to the end of its run.
        private static List<double> LaunchesOf(GhostPlaybackLogic.LoopUnit unit)
        {
            var times = new List<double>();
            double at = unit.PhaseAnchorUT - 1.0;
            for (int i = 0; i < 10; i++)
            {
                at = unit.Launches.NextLaunchUT(at + 1.0);
                times.Add(at);
                times.Add(unit.Launches.TryGetEventUT(i, unit.SpanEndUT, out double endUT) ? endUT : double.NaN);
            }
            return times;
        }

        private string TimedBy(
            string fixture, string treePrefix, bool snapshots, RouteTrimChoice trim, bool readable, out string line)
        {
            ResetAll();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetRateLimitsForTesting();
            lines.Clear();
            line = null;
            F.Loaded f = Load(fixture, treePrefix, snapshots);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(f.Tree, RouteAnalysisLogMode.Quiet, trim, storedWhole: true);
            if (!analysis.IsEligible)
                return null;
            Route route = RouteBuilder.BuildRoute(analysis, f.Tree,
                new RouteBuilder.RouteCreationInputs { Name = "Trip", DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => "route-trip", RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
            if (route == null)
                return null;
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = f.Source;
            RouteStore.AddRoute(route);
            Mission mission = RouteBackingMission.BuildMission(route, f.Committed.Max(r => r.EndUT));
            if (!readable)
                MissionTripTestSupport.MakeUnreadable(f.Tree);

            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

            line = lines.Last(l => l.Contains("Mission trip: "));
            StationLoopCancel.TryGetRouteBackingOriginReading(mission.Id, out StationLoopReading origin);
            StationLoopCancel.TryGetRouteBackingReading(mission.Id, out StationLoopReading destination);
            StationLoopCancel.TryGetRouteBackingNextReading(mission.Id, out StationLoopReading next);
            // A route's own trip does not know when its ship leaves a later stop. So it cannot turn its path there, tell
            // when a ship is on its way, or wait for a pushed station; the launches of these flights are the same without that.
            return MissionTripTestSupport.Describe(
                new object[] { set.UnitsByOwner.Values.ToList(), origin, destination, next, set.UnitsByOwner.Values.Select(u => LaunchesOf(u)).ToList() },
                nameof(MissionRelaunchSchedule.StopUTs), "AfterDock", "Undocks");
        }

        [Theory]
        [InlineData("bdock-origin-redock-recorded", "0e655dc8", true, "Space()|2710512000x2 2710513000x1|dest=0 next=1")]
        [InlineData("station-stay-recorded", "fc76ecde", false, "Space()|2710512000x1 2710513000x1 2710512000x1|dest=0 next=1")]
        public void WholeFlight_TripNamesEveryStation(string fixture, string treePrefix, bool snapshots, string expected)
        {
            F.Loaded f = Load(fixture, treePrefix, snapshots);
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            for (int i = 0; i < f.Committed.Count; i++)
                windows[i] = new GhostPlaybackLogic.LoopUnit.MemberWindow(f.Committed[i].StartUT, f.Committed[i].EndUT);

            MissionTrip trip = MissionTripReader.Read(f.Tree, windows, f.Committed);

            output.WriteLine(trip.ToString());
            Assert.Null(trip.Problem);
            Assert.Equal(expected, trip.Start + "(" + (trip.StartStation != null ? trip.StartStationPid.ToString() : "") + ")|"
                + string.Join(" ", trip.Stops.Select(s => s.StationPid + "x" + s.Docks))
                + "|dest=" + trip.DestinationIndex + " next=" + trip.NextStationIndex);
        }

        // Every tree of every committed fixture reads without a circle, and a tree with a problem
        // says which: the list is what step 2 must refuse or solve.
        [Fact]
        public void EveryFixture_Reads()
        {
            var problems = new List<string>();
            int read = 0, withStops = 0;
            foreach (string dir in Directory.GetDirectories(FixtureCorpus.HarnessSavesRoot())
                         .OrderBy(d => d, StringComparer.Ordinal))
            {
                ConfigNode scenario = File.Exists(Path.Combine(dir, "persistent.sfs")) ? FixtureCorpus.ScenarioNode(dir) : null;
                if (scenario == null)
                    continue;
                foreach (ConfigNode treeNode in scenario.GetNodes("RECORDING_TREE"))
                {
                    RecordingTree tree = RecordingTree.Load(treeNode);
                    List<Recording> committed = tree.Recordings.Values.ToList();
                    var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
                    for (int i = 0; i < committed.Count; i++)
                        windows[i] = new GhostPlaybackLogic.LoopUnit.MemberWindow(double.NegativeInfinity, double.PositiveInfinity);
                    MissionTrip trip = MissionTripReader.Read(tree, windows, committed);
                    if (trip == null)
                        continue;
                    read++;
                    if (trip.Stops.Count > 0)
                        withStops++;
                    if (trip.Problem != null)
                        problems.Add(Path.GetFileName(dir) + " " + tree.Id.Substring(0, 8) + " " + trip.Problem);
                }
            }
            output.WriteLine("read=" + read + " withStops=" + withStops);
            foreach (string p in problems)
                output.WriteLine(p);
            Assert.True(read > 100 && withStops > 20, "read=" + read + " withStops=" + withStops);
            Assert.Empty(problems);
        }

        // With snapshots an undock is divided by the recorded parts, as in the game; without, by
        // who each half is.
        private static F.Loaded Load(string fixture, string treePrefix, bool snapshots)
        {
            string saveDir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            string id = FixtureCorpus.ScenarioNode(saveDir).GetNodes("RECORDING_TREE").Select(n => n.GetValue("id"))
                .Distinct() // a tree still being recorded is saved a second time, as its in-flight copy
                .Single(i => i.StartsWith(treePrefix, StringComparison.Ordinal));
            F.Loaded f = F.Load(fixture, id);
            if (snapshots)
            {
                foreach (Recording rec in f.Committed)
                {
                    string sidecar = Path.Combine(saveDir, "Parsek", "Recordings", rec.RecordingId);
                    FixtureCorpus.LoadSnapshotSidecars(rec, sidecar + "_vessel.craft", sidecar + "_ghost.craft");
                }
                Assert.Contains(f.Committed, r => VesselIdentity.PartPids(r).Count > 0);
            }
            return f;
        }
    }
}
