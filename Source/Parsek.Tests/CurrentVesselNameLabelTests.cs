using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The two stored-text labels that show a ship's CURRENT display name
    /// (design-vessel-and-mission-names.md 7.11): the career log's "Vessel recovered /
    /// terminated: X" through the row's recording id, and a supply route's depot origin
    /// through the depot's launch guid (or its dock-absorb row). The stored values never
    /// change; each label falls back to them when nothing names the ship.
    /// </summary>
    [Collection("Sequential")]
    public class CurrentVesselNameLabelTests : IDisposable
    {
        private const string G1 = "000000000000000000000000000000a1";
        private const string G2 = "000000000000000000000000000000a2";
        private const string GUnknown = "000000000000000000000000000000ff";

        public CurrentVesselNameLabelTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            VesselNameStore.NowUtProviderForTesting = () => 1000.0;
            DisplayNames.ResetSubscribersForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            DisplayNames.ResetSubscribersForTesting();
            MissionStructureBuilder.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Ship(string id, string name, string guid)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = name,
                VesselPersistentId = 1u,
                RecordedVesselGuid = guid,
                ExplicitStartUT = 0.0,
                ExplicitEndUT = 100.0,
                TerminalStateValue = TerminalState.Orbiting,
                StartBodyName = "Kerbin",
            };
        }

        private static RecordingTree CommitShip(Recording rec)
        {
            RecordingStore.AddRecordingWithTreeForTesting(rec, "T-" + rec.RecordingId);
            foreach (RecordingTree t in RecordingStore.CommittedTrees)
                if (t.Id == rec.TreeId) return t;
            throw new InvalidOperationException("tree not committed");
        }

        private static void Rename(Recording rec, RecordingTree tree, string name)
        {
            Assert.True(VesselNameStore.RecordParsekRename(rec, name, new[] { tree }, out string refusal), refusal);
        }

        private static GameAction Row(GameActionType type, string recordingId, string storedName)
            => new GameAction
            {
                UT = 500.0,
                Type = type,
                RecordingId = recordingId,
                RecoveredVesselName = storedName,
                RecoveredVesselPid = 7u,
            };

        // ---------------------------------------------------------------- career log rows

        [Theory]
        [InlineData(GameActionType.VesselRecovered, "Vessel recovered: ")]
        [InlineData(GameActionType.VesselTerminated, "Vessel terminated: ")]
        [InlineData(GameActionType.VesselDestroyed, "Vessel destroyed: ")]
        [InlineData(GameActionType.VesselDamaged, "Vessel damaged: ")]
        public void RecoveryRow_ShowsTheShipsCurrentName_StoredTextUntouched(GameActionType type, string prefix)
        {
            Recording rec = Ship("rec-a", "Ship", G1);
            RecordingTree tree = CommitShip(rec);
            GameAction row = Row(type, "rec-a", "Ship");
            if (type == GameActionType.VesselDestroyed || type == GameActionType.VesselDamaged)
            {
                // The row's own recording is the flight that hit the ship.
                row.RecordingId = "rec-attacker";
                row.LostRecordingId = "rec-a";
            }
            Assert.Equal(prefix + "Ship", GameActionDisplay.GetDescription(row, null));

            Rename(rec, tree, "Relay");

            Assert.Equal("Relay", rec.VesselName);
            Assert.Equal(prefix + "Relay", GameActionDisplay.GetDescription(row, null));
            Assert.Equal("Ship", row.RecoveredVesselName);
        }

        [Fact]
        public void RecoveryRow_NoCommittedRecording_FallsBackToStoredText()
        {
            Assert.Equal("Vessel recovered: Old Name",
                GameActionDisplay.GetDescription(Row(GameActionType.VesselRecovered, "gone", "Old Name"), null));
            Assert.Equal("Vessel terminated: Old Name",
                GameActionDisplay.GetDescription(Row(GameActionType.VesselTerminated, null, "Old Name"), null));
            Assert.Equal("Vessel recovered: unknown",
                GameActionDisplay.GetDescription(Row(GameActionType.VesselRecovered, "gone", null), null));
        }

        [Fact]
        public void RecoveryRow_OwnerWithoutAName_FallsBackToStoredText()
        {
            CommitShip(Ship("rec-b", null, G1));
            Assert.Equal("Vessel recovered: Stored",
                GameActionDisplay.GetDescription(Row(GameActionType.VesselRecovered, "rec-b", "Stored"), null));
        }

        // ---------------------------------------------------------------- depot identity

        [Fact]
        public void DecisionNameForVessel_ByGuid_ByLink_ByDockAbsorb()
        {
            Recording rec = Ship("rec-depot", "Depot", G1);
            RecordingTree tree = CommitShip(rec);
            Assert.Null(VesselNameStore.DecisionNameForVessel(G1, 0u));

            Rename(rec, tree, "Mun Depot");

            Assert.Equal("Mun Depot", VesselNameStore.DecisionNameForVessel(G1, 0u));
            // A re-keyed ship (spawn / resume / undock) reaches the decision along its link rows.
            Assert.True(VesselNameStore.AddLink(G2, G1, VesselIdentityLinkKind.UndockReturn, "test"));
            Assert.Equal("Mun Depot", VesselNameStore.DecisionNameForVessel(G2, 0u));
            // No stored guid: the depot's root part flightID through its dock-absorb row.
            Assert.True(VesselNameStore.RecordDockAbsorb(4243u, G1, "test"));
            Assert.Equal("Mun Depot", VesselNameStore.DecisionNameForVessel(null, 4243u));
            // Nothing names it: null, the caller shows its stored text.
            Assert.Null(VesselNameStore.DecisionNameForVessel(GUnknown, 0u));
            Assert.Null(VesselNameStore.DecisionNameForVessel(null, 9999u));
            Assert.Null(VesselNameStore.DecisionNameForVessel(null, 0u));
        }

        [Fact]
        public void DepotOrigin_ShowsTheDepotsCurrentName_ProofTextUntouched()
        {
            Recording depot = Ship("rec-depot", "Depot", G1);
            RecordingTree depotTree = CommitShip(depot);
            RouteAnalysisResult analysis = DepotRoute(out RecordingTree routeTree, out RouteOriginProof proof);

            Assert.Equal("depot Depot", LogisticsWindowUI.FormatCandidateOrigin(analysis, routeTree));

            Rename(depot, depotTree, "Mun Depot");

            Assert.Equal("depot Mun Depot", LogisticsWindowUI.FormatCandidateOrigin(analysis, routeTree));
            Assert.Equal("Mun Depot", RouteCreationFormatters.FormatOriginName(
                RouteCreationFormatters.ResolveOriginIdentity(analysis, routeTree), true, "unknown"));
            Assert.Equal("Depot", proof.StartDockedOriginVesselName);
        }

        [Fact]
        public void DepotOrigin_NoDecision_ShowsTheStoredPreDockName()
        {
            RouteAnalysisResult analysis = DepotRoute(out RecordingTree routeTree, out _);
            RouteCreationFormatters.RouteOriginIdentity id =
                RouteCreationFormatters.ResolveOriginIdentity(analysis, routeTree);
            Assert.Equal(RouteCreationFormatters.RouteOriginKind.Depot, id.Kind);
            Assert.Equal("Depot", id.DepotVesselName);
        }

        private static RouteAnalysisResult DepotRoute(out RecordingTree tree, out RouteOriginProof proof)
        {
            proof = new RouteOriginProof
            {
                StartDockedOriginVesselPid = 4242u,
                StartDockedOriginVesselGuid = G1,
                StartDockedOriginRootPartUId = 4243u,
                StartDockedOriginVesselName = "Depot",
                StartDockedOriginBindState = StartDockedOriginBindState.BoundAtUndock,
                StartDockedOriginPickupValidated = true,
                StartDockedOriginPickupKind = OriginPickupKind.Gain,
            };
            var root = new Recording
            {
                RecordingId = "route-root",
                TreeId = "tree-route",
                StartBodyName = "Mun",
                RouteOriginProof = proof,
                ExplicitStartUT = 0.0,
                ExplicitEndUT = 300.0,
            };
            var window = new RouteConnectionWindow
            {
                TransferTargetVesselPid = 7007,
                TransferKind = RouteConnectionKind.DockingPort,
                EndpointAtDock = new RouteEndpoint { BodyName = "Mun", Altitude = 5000.0 },
            };
            var child = new Recording
            {
                RecordingId = "route-child",
                TreeId = "tree-route",
                StartBodyName = "Mun",
                ExplicitStartUT = 300.0,
                ExplicitEndUT = 600.0,
                RouteConnectionWindows = new List<RouteConnectionWindow> { window },
            };
            tree = new RecordingTree
            {
                Id = "tree-route",
                RootRecordingId = root.RecordingId,
                ActiveRecordingId = child.RecordingId,
            };
            tree.AddOrReplaceRecording(root);
            tree.AddOrReplaceRecording(child);
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.Eligible,
                SourceRecording = child,
                ConnectionWindow = window,
                ResourceDeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 25.0 } },
                InventoryDeliveryManifest = new List<InventoryPayloadItem>(),
            };
        }
    }
}
