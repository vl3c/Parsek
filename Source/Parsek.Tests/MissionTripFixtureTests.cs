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
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        [Theory]
        [InlineData("bdock-origin-redock-recorded", "0e655dc8")]
        [InlineData("bdock-recorded", "8c677bba")]
        [InlineData("bdock-recorded-career", "8c677bba")]
        [InlineData("bdock-redock-transfer-recorded", "78573ea3")]
        [InlineData("bdock-relative-recorded", "55111233")]
        [InlineData("bdock-second-dock-recorded", "8c677bba")]
        [InlineData("bdock-station-flown-recorded", "b2e446d0")]
        [InlineData("depot-route-ground-stop-derived", "c9ef80ee")]
        [InlineData("depot-route-recorded", "c9ef80ee")]
        [InlineData("depot-route-recorded-career", "c9ef80ee")]
        [InlineData("interbody-route-recorded", "02382fcd")]
        [InlineData("interbody-route-recorded", "3daf0cff")]
        [InlineData("rover-relay-c-recorded", "88c012a6")]
        [InlineData("rover-relay-c-recorded-career", "88c012a6")]
        [InlineData("rover-relay-recorded", "87fba47a")]
        [InlineData("rover-route-recorded", "73e50f1e")]
        [InlineData("rover-route-recorded-career", "73e50f1e")]
        [InlineData("station-direct-recorded", "52781a54")]
        [InlineData("station-phasing-recorded", "d06a8384")]
        [InlineData("station-stay-recorded", "fc76ecde")]
        [InlineData("station-trio-recorded", "5dbf9479")]
        public void RouteFlight_TripNamesTheRoutesStations(string fixture, string treePrefix)
        {
            F.Loaded f = Load(fixture, treePrefix);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(f.Tree);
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

        [Theory]
        [InlineData("bdock-origin-redock-recorded", "0e655dc8", "Space()|2710512000x2 2710513000x1|dest=0 next=1")]
        [InlineData("station-stay-recorded", "fc76ecde", "Space()|2710512000x1 2710513000x1 2710512000x1|dest=0 next=1")]
        public void WholeFlight_TripNamesEveryStation(string fixture, string treePrefix, string expected)
        {
            F.Loaded f = Load(fixture, treePrefix);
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

        private static F.Loaded Load(string fixture, string treePrefix)
        {
            ConfigNode scenario = FixtureCorpus.ScenarioNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            string id = scenario.GetNodes("RECORDING_TREE").Select(n => n.GetValue("id"))
                .Single(i => i.StartsWith(treePrefix, StringComparison.Ordinal));
            return F.Load(fixture, id);
        }
    }
}
