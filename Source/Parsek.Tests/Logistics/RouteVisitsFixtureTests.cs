using System;
using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The negative checks of the repeated-dock visit rule over committed harness fixtures
    /// (todo ROUTES-FINISH-1-0-6 item A7, <c>docs/dev/done/plans/plan-route-repeated-docking.md</c>
    /// section 6 PR 5): flown trees with docks at DIFFERENT vessels, or a second dock that never
    /// completed, keep the stops they had before the fold existed. Every tree of the fixture's
    /// ParsekScenario node goes through the production analysis (Diagnostic mode).
    /// </summary>
    [Collection("Sequential")]
    public class RouteVisitsFixtureTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteVisitsFixtureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
        }

        public void Dispose()
        {
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Dictionary<string, RouteAnalysisResult> AnalyzeFixture(string fixture)
        {
            ConfigNode scenario = FixtureCorpus.HarnessScenarioNode(fixture);
            Assert.NotNull(scenario);
            var results = new Dictionary<string, RouteAnalysisResult>(StringComparer.Ordinal);
            foreach (ConfigNode treeNode in scenario.GetNodes("RECORDING_TREE"))
            {
                RecordingTree tree = RecordingTree.Load(treeNode);
                Assert.NotNull(tree);
                results[tree.Id] = RouteAnalysisEngine.AnalyzeTree(tree);
            }
            return results;
        }

        private static int CountEligible(Dictionary<string, RouteAnalysisResult> results)
        {
            int n = 0;
            foreach (RouteAnalysisResult r in results.Values)
                if (r.Status == RouteAnalysisStatus.Eligible)
                    n++;
            return n;
        }

        // catches: the fold joining two docks at DIFFERENT rovers (B, then A) into one stop.
        [Fact]
        public void RoverRelayC_TwoDocksAtTwoVessels_StayTwoStops()
        {
            Dictionary<string, RouteAnalysisResult> results = AnalyzeFixture("rover-relay-c-recorded");

            Assert.Equal(1, CountEligible(results));
            RouteAnalysisResult relay = results[RoverRelayCOracleTests.TreeId];
            Assert.Equal(RouteAnalysisStatus.Eligible, relay.Status);
            Assert.Equal(2, relay.Stops.Count);
            Assert.Equal(RoverRelayCOracleTests.RoverBPid, relay.Stops[0].EndpointAtDock.VesselPersistentId);
            Assert.Equal(RoverRelayCOracleTests.LanderAPid, relay.Stops[1].EndpointAtDock.VesselPersistentId);
            Assert.Contains(logLines, l => l.Contains("[INFO][Route]")
                && l.Contains("Route visits: windows=2 visits=2 folded=0 mining=0"));
            Assert.DoesNotContain(logLines, l => l.Contains("Route visits: one stop for windows="));
        }

        // catches: the fold reaching a dock whose second window never completed (one complete
        // window is one visit and logs no visit line at all).
        [Fact]
        public void BdockSecondDock_IncompleteSecondWindow_StaysOneStop()
        {
            Dictionary<string, RouteAnalysisResult> results = AnalyzeFixture("bdock-second-dock-recorded");

            // The one complete dock only took cargo, so no new route can be made of it (owner,
            // 2026-12-29).
            Assert.Equal(0, CountEligible(results));
            RouteAnalysisResult refused = results["8c677bba0ec04e558c6ebec4ad8c3c9f"];
            Assert.Equal(RouteAnalysisStatus.LastStopOnlyLoads, refused.Status);
            Assert.Contains(logLines, l => l.Contains("the last stop only loads") && l.Contains("stops=1"));
            Assert.DoesNotContain(logLines, l => l.Contains("Route visits"));
        }
    }
}
