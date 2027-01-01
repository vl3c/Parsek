using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The save lane MINE-23 loads: a flown miner whose mining record is gone (todo
    /// MINER-ROUTE-HAS-NO-MINING-SECTION). It was launched with 40 Ore, mined 3.06 and handed over
    /// 43.06 at the depot. Holds the lane's numbers.
    /// </summary>
    [Collection("Sequential")]
    public class LostMiningFixtureTests : IDisposable
    {
        private const string Saved = "miner-launch-lost-record", Source = "miner-launch-recorded";
        private const string Tree = "e7f855565a644118b4ba71f36f23bf99";
        private const double DrillUT = 60.040000000004341, DrillStopUT = 1799.9161644744902;

        private readonly LoopWorld world;
        private readonly List<string> lines = new List<string>();
        private bool laneLines;

        public LostMiningFixtureTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = lines.Add;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
        }

        public void Dispose()
        {
            string dump = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            if (!string.IsNullOrEmpty(dump) && laneLines)
                File.WriteAllLines(Path.Combine(dump, "mine23.txt"), lines);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static RouteTrimSectionSet Sections(RecordingTree tree)
            => RouteTrimService.BuildSections(tree, RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet), null);

        [Fact]
        public void LaneMine23_TheFlightHasItsMiningRow_AndTheRouteDeliversWhatWasMined()
        {
            laneLines = true;
            RecordingTree tree = LoopFlight.Fixture(world, Saved, Tree).Tree;
            Assert.DoesNotContain(tree.Recordings.Values, r => r.RouteHarvestWindows != null && r.RouteHarvestWindows.Count > 0);

            // The whole flight brought ore nobody saw it load, so the part from the drill is offered.
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, whole.Status);
            var search = RouteTrimService.SearchOffer(tree, whole);
            int choices = 100, builds = 100;
            search.Step(ref choices, ref builds);
            RouteCandidate offered = search.Offer;
            Assert.Equal("start=Harvest", RouteTrimChoice.Describe(offered.OfferedTrim));

            List<RouteTrimSection> rows = RouteTrimService.BuildSections(tree, whole, offered.OfferedTrim).Rows;
            Assert.Equal(4, rows.Count);
            Assert.Equal(DrillUT, rows[1].StartUT, 6);
            Assert.Equal(DrillStopUT, rows[1].StartUT + rows[1].DurationSeconds, 6);
            Assert.Equal("0110", RouteTrimPresentation.TicksToken(
                RouteTrimService.NormalizeTicks(rows, RouteTrimService.TicksOf(rows), -1)));

            Route route = RouteCreationService.CreatePausedFromCandidate(offered, "MINE23 Ore Run",
                RouteCreationDialog.ComputeRootToUndockSpan(offered.Analysis, offered.Tree),
                Game.Modes.SANDBOX, 1850.0, offered.OfferedTrim).Route;
            Assert.True(route.IsHarvestOrigin);
            Assert.Equal(DrillUT, route.SpanStartFloorUT, 6);
            Assert.Equal(3.0637618627477, Assert.Single(route.Stops).DeliveryManifest["Ore"], 6);
        }

        // catches: the flight without its record cut elsewhere, or paying more, than the one that kept it.
        [Fact]
        public void TheRowsAreTheOnesOfTheFlightThatKeptItsRecord()
        {
            string Read(string fixture)
            {
                RecordingTree tree = LoopFlight.Fixture(world, fixture, Tree).Tree;
                RouteAnalysisResult mined = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet,
                    new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });
                string read = string.Join("\n", Sections(tree).Rows.Select(r =>
                    r.Kind + " " + r.StartUT.ToString("R") + " " + r.DurationSeconds.ToString("R")))
                    + "\n" + mined.Status + " " + mined.Stops[0].ResourceDeliveryManifest["Ore"].ToString("F3");
                LoopFlight.ResetProduct();
                return read;
            }

            Assert.Equal(Read(Source), Read(Saved));
        }
    }
}
