using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Lane RDK-8 headless: the third Kerbal X of `bdock-second-dock-recorded` was launched, docked
    /// with the Station and saved docked. The pair is loaded, 10 LiquidFuel go over, it undocks.
    /// </summary>
    [Collection("Sequential")]
    public class RouteSavedWhileDockedFixtureTests : IDisposable
    {
        private const string TreeId = "ac9641d6642c4853aaed10f8054995a5";
        private const string DockedId = "30b49a24c3214903aa9e1f61a1f3b258";
        private const string VisitId = "0123456789abcdef0123456789abcdef";
        private const uint PairPid = 3620499050u;
        private const uint ShipTank = 1883198940u;
        private const uint StationTank = 3176939159u;
        private readonly List<string> logLines = new List<string>();

        public RouteSavedWhileDockedFixtureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Lane RDK-9's preset: a crew ship of another mission docked to the pair after it was saved, and
        // left. The switch to the pair still goes on in the mission of the docked ship.
        private static RecordingTree CommitTheCrewShipsVisit(RecordingTree docked)
        {
            string sidecars = Path.Combine(FixtureCorpus.HarnessSavesRoot(), DockedPairVisitedFixture.Host, "Parsek", "Recordings", DockedId);
            FixtureCorpus.LoadSnapshotSidecars(docked.Recordings[DockedId], sidecars + "_vessel.craft", sidecars + "_ghost.craft");
            RecordingBuilder[] legs = DockedPairVisitedFixture.Mission();
            RecordingTree visit = ScenarioWriter.MaterializeTree(legs, null, DockedPairVisitedFixture.Branches());
            foreach (RecordingBuilder leg in legs)
            {
                Recording rec = visit.Recordings[leg.GetRecordingId()];
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(leg.BuildTrajectoryNode(), rec);
                rec.VesselSnapshot = leg.GetVesselSnapshot();
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            }
            RecordingStore.AddCommittedTreeForTesting(visit);
            return visit;
        }

        // The pair's VESSEL of the save with only the parts one side of the dock had.
        private static ConfigNode Half(ConfigNode pair, ICollection<uint> parts)
        {
            ConfigNode half = pair.CreateCopy();
            half.RemoveNodes("PART");
            foreach (ConfigNode part in pair.GetNodes("PART"))
                if (parts.Contains(uint.Parse(part.GetValue("persistentId"))))
                    half.AddNode(part.CreateCopy());
            return half;
        }

        private static void AddFuel(ConfigNode pair, uint partPid, double amount)
        {
            ConfigNode tank = pair.GetNodes("PART").Single(p => p.GetValue("persistentId") == partPid.ToString());
            ConfigNode fuel = tank.GetNodes("RESOURCE").Single(r => r.GetValue("name") == "LiquidFuel");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            fuel.SetValue("amount", (double.Parse(fuel.GetValue("amount"), inv) + amount).ToString("R", inv));
        }

        // catches: the undock of a later visit refusing the flight (no window closed; the docks of the
        // Station's other missions taken for visitors), and a fixture
        // change that would leave the lane nothing to prove.
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void UndockOfALaterVisit_MakesTheLaunchARoute(bool undockTold, bool crewShipCameAndLeft)
        {
            List<RecordingTree> trees = FixtureCorpus.HarnessScenarioNode("bdock-second-dock-recorded")
                .GetNodes("RECORDING_TREE").Select(n => RecordingTree.Load(n)).ToList();
            RecordingTree tree = trees.Single(t => t.Id == TreeId);
            // The missions that built the Station and docked there before are committed too.
            foreach (RecordingTree other in trees)
            {
                RecordingStore.AddCommittedTreeForTesting(other);
                foreach (Recording rec in other.Recordings.Values)
                    RecordingStore.AddRecordingWithTreeForTesting(rec);
            }
            RecordingTree visitors = crewShipCameAndLeft ? CommitTheCrewShipsVisit(tree) : null;
            RecordingStore.BumpStateVersion();
            Assert.True(ParsekFlight.TryFindCommittedTreeForSpawnedVessel(RecordingStore.CommittedTrees, PairPid,
                out RecordingTree goesOn, out string from, DockedPairVisitedFixture.PairGuid, DockedPairVisitedFixture.HostSaveUT));
            Assert.Equal((TreeId, DockedId), (goesOn.Id, from));
            Assert.Contains(EffectiveState.ComputeERS(), r => r.TreeId != TreeId
                && r.RouteConnectionWindows?.Any(w => w.DockUT < 11794.0) == true);
            ConfigNode save = FixtureCorpus.LoadNode(Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), "bdock-second-dock-recorded", "persistent.sfs"));
            ConfigNode pair = (save.GetNode("GAME") ?? save).GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .Single(v => v.GetValue("persistentId") == PairPid.ToString());
            var saved = new HashSet<string>(tree.Recordings.Keys);
            RouteConnectionWindow open = Assert.Single(tree.Recordings[DockedId].RouteConnectionWindows);
            Assert.False(open.IsComplete);

            const double back = 11807.5, undock = 11830.0;
            var made = SwitchSegmentBuilder.CreateSwitchContinuationSegment(
                tree, DockedId, PairPid, "Kerbal X", back, SwitchSegmentEntryReason.TrackingStationFly,
                Guid.NewGuid(), Guid.NewGuid(), VisitId, "bp-visit",
                ut => new TrajectoryPoint { ut = ut, bodyName = "Kerbin" });
            Assert.True(made.Created, made.FailureReason);
            Recording visit = tree.Recordings[VisitId];
            visit.GhostVisualSnapshot = pair.CreateCopy();
            AddFuel(pair, ShipTank, -10.0);
            AddFuel(pair, StationTank, 10.0);
            ConfigNode ship = Half(pair, open.TransportPartPersistentIds);
            ConfigNode station = Half(pair, open.EndpointPartPersistentIds);
            if (undockTold)
                Assert.Same(visit, RouteSplitStay.TryCompleteWindowAtUndock(
                    tree, visit, undock, saved.Contains, station, ship));
            var (bp, active, background) = ParsekFlight.BuildSplitBranchData(
                visit.RecordingId, TreeId, undock, BranchPointType.Undock, PairPid, "Station", 1704411774u, "Kerbal X");
            visit.ExplicitEndUT = undock;
            visit.ChildBranchPointId = bp.Id;
            tree.BranchPoints.Add(bp);
            tree.AddOrReplaceRecording(active);
            tree.AddOrReplaceRecording(background);
            tree.ActiveRecordingId = active.RecordingId;

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(tree);
            if (!undockTold)
            {
                Assert.Equal(RouteAnalysisStatus.MissingRouteProof, result.Status);
                return;
            }
            Assert.True(result.IsEligible, "analysis " + result.Status + " " + result.RejectDetail);
            Assert.Equal(DockedId, result.SourceRecording.RecordingId);
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal(10.0, stop.ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Equal(PairPid, stop.EndpointAtDock.VesselPersistentId);
            Assert.Contains(logLines, l => l.Contains("Route window of a split stay completed:")
                && l.Contains("carrier=" + DockedId) && l.Contains("writtenOn=" + VisitId));
            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                result, tree, RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX,
                idFactory: () => "rdk8", initialStatus: RouteStatus.Paused, allowIntervalBelowTransit: true);
            Assert.True(outcome.RejectReason == null, "reject " + outcome.RejectReason);
            Assert.Single(outcome.Route.Stops);
            if (!crewShipCameAndLeft)
                return;
            // The commit passes the pair on, so a rewind puts the Station back once.
            TreeCommitService.MarkSupersededTerminalSpawnsForContinuedSources(tree);
            Assert.Equal(VisitId, visitors.Recordings[DockedPairVisitedFixture.PairId].TerminalSpawnSupersededByRecordingId);
            string log = string.Join("\n", logLines);
            List<string> gates = DepartureTurnLaneSyncTests.Patterns(
                DepartureTurnLaneSyncTests.ReadSpec("RDK-9-tanker-goes-home-after-a-crew-visit.toml"), "required");
            string[] read = gates.Where(p => p.StartsWith("Route window of") || p.StartsWith("terminal spawn")).ToArray();
            Assert.Equal(2, read.Length);
            Assert.Contains("saved missions recorded pid=3620499050: tree=" + TreeId + " rec=" + DockedId, log);
            Assert.All(read, p => Assert.Matches(p, log));
        }
    }
}
