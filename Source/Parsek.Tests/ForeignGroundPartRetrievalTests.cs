using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SEALED-FATE-RULINGS-2026-11-30 (ground science): the recorded kerbal retrieves a deployed
    /// ground part that an EARLIER flight placed, so it is not a member of his tree. Stock stores
    /// the part in his inventory (<c>ModuleGroundPart.RetrievePart</c>, first
    /// <c>onGroundSciencePartRemoved</c>) and kills its vessel about 4.7 s later from
    /// <c>OnRetractCompleted</c> with the construction panel closed, so neither the placed-part
    /// member seam nor the construction pick-up saw it, and a rewind to before the retrieval kept
    /// the deployed part real. The destroy seam now adopts it as the kerbal's InventoryTransfer
    /// member, stamped Disassembled at the retrieval, like the construction pick-up
    /// (<see cref="ForeignConstructionPickupTests"/>), so the rewind's vessel hold takes it.
    /// </summary>
    [Collection("Sequential")]
    public class ForeignGroundPartRetrievalTests : IDisposable
    {
        private const uint KerbalPid = 60u;
        private const string KerbalGuid = "60606060606060606060606060606060";
        private const uint GroundPid = 4242421u;
        private const string GroundGuid = "b1c2d3e4f5a60718293a4b5c6d7e8f91";
        private const string OtherLaunchGuid = "1f1e2d3c4b5a69788796a5b4c3d2e1f0";
        private const uint GroundPartPid = 9191919u;
        private const string GroundPart = "DeployedSeismicSensor";
        private const double LaunchUT = 1000.0;
        private const double SignalUT = 1095.3;
        private const double RetrieveUT = 1100.0;

        private readonly List<string> logLines = new List<string>();

        public ForeignGroundPartRetrievalTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
        }

        private static (RecordingTree tree, Recording kerbal) BuildKerbalTree()
        {
            var tree = new RecordingTree { Id = "tree-k", TreeName = "Bob Kerman", RootRecordingId = "kerbal" };
            var kerbal = new Recording
            {
                RecordingId = "kerbal", TreeId = tree.Id, VesselPersistentId = KerbalPid,
                RecordedVesselGuid = KerbalGuid, VesselName = "Bob Kerman", EvaCrewName = "Bob Kerman",
                ExplicitStartUT = LaunchUT, ExplicitEndUT = 1200.0, Generation = 0,
                TerminalStateValue = TerminalState.Landed,
                VesselSnapshot = new ConfigNode("VESSEL"), Points = new List<TrajectoryPoint>()
            };
            tree.AddOrReplaceRecording(kerbal);
            tree.ActiveRecordingId = kerbal.RecordingId;
            return (tree, kerbal);
        }

        private static TrajectoryPoint Pose(double ut)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = -0.097, longitude = -74.557, altitude = 68.0,
                rotation = UnityEngine.Quaternion.identity, bodyName = "Kerbin"
            };
        }

        // The destroy seam's pure half, as TryAdoptForeignGroundPartRetrieval drives it.
        private static Recording Retrieve(RecordingTree tree, Recording kerbal)
        {
            var (bp, member) = ForeignInventoryTransfer.BuildMemberBranchData(
                kerbal.RecordingId, tree.Id, RetrieveUT, GroundPid, "Seismic sensor", kerbal.Generation);
            member.VesselSnapshot = new ConfigNode("VESSEL");
            member.GhostVisualSnapshot = new ConfigNode("VESSEL");
            member.RecordedVesselGuid = GroundGuid;
            ForeignInventoryTransfer.AttachPickedUpMember(tree, kerbal, bp, member,
                GroundPartPlacement.BuildForeignRetrievalSegmentEvent(RetrieveUT, GroundPart, GroundPartPid),
                Pose(RetrieveUT), RetrieveUT, GroundPartPlacement.RetrievedTerminalReason);
            return member;
        }

        // ---- the signal ----

        [Fact]
        public void ShouldNoteForeignRetrieval_OnlyANonMemberTheTransferGateAdopts()
        {
            Assert.True(GroundPartPlacement.ShouldNoteForeignRetrieval(
                GroundPartPlacement.RemovedSignalOutcome.NotAMember, ForeignInventoryTransferVerdict.Adopt));

            // A placed-part member records on itself and is never noted as foreign.
            Assert.False(GroundPartPlacement.ShouldNoteForeignRetrieval(
                GroundPartPlacement.RemovedSignalOutcome.Recorded, ForeignInventoryTransferVerdict.Adopt));
            Assert.False(GroundPartPlacement.ShouldNoteForeignRetrieval(
                GroundPartPlacement.RemovedSignalOutcome.Deduplicated, ForeignInventoryTransferVerdict.Adopt));

            foreach (ForeignInventoryTransferVerdict v in Enum.GetValues(typeof(ForeignInventoryTransferVerdict)))
            {
                if (v == ForeignInventoryTransferVerdict.Adopt) continue;
                Assert.False(GroundPartPlacement.ShouldNoteForeignRetrieval(
                    GroundPartPlacement.RemovedSignalOutcome.NotAMember, v), v.ToString());
            }
        }

        [Fact]
        public void NoteForeignRetrievalSignal_KeepsTheFirstSignal()
        {
            var pending = new Dictionary<uint, GroundPartPlacement.ForeignRetrievalSignal>();
            Assert.True(GroundPartPlacement.NoteForeignRetrievalSignal(pending, GroundPid, "tree-k", "kerbal", SignalUT));
            // The retract-completed repeat 4.7 s later keeps the first.
            Assert.False(GroundPartPlacement.NoteForeignRetrievalSignal(pending, GroundPid, "tree-k", "kerbal", SignalUT + 4.7));
            var signal = Assert.Single(pending).Value;
            Assert.Equal(SignalUT, signal.SignalUT);
            Assert.Equal("tree-k", signal.TreeId);
            Assert.Equal("kerbal", signal.KerbalRecordingId);

            Assert.False(GroundPartPlacement.NoteForeignRetrievalSignal(pending, 0u, "tree-k", "kerbal", SignalUT));
            Assert.False(GroundPartPlacement.NoteForeignRetrievalSignal(pending, 7u, null, "kerbal", SignalUT));
            Assert.False(GroundPartPlacement.NoteForeignRetrievalSignal(pending, 7u, "tree-k", "", SignalUT));
            Assert.False(GroundPartPlacement.NoteForeignRetrievalSignal(null, 7u, "tree-k", "kerbal", SignalUT));
        }

        [Theory]
        [InlineData(true, null, true)]     // the Removed signal alone
        [InlineData(true, true, true)]
        [InlineData(false, false, true)]   // RetrievePart cleared deployedOnGround (no signal fired)
        [InlineData(false, true, false)]   // a crash leaves it deployed
        [InlineData(false, null, false)]   // not a ground part: no evidence
        public void IsForeignRetrievalDeath_TruthTable(bool signalled, bool? deployed, bool expected)
        {
            Assert.Equal(expected, GroundPartPlacement.IsForeignRetrievalDeath(signalled, deployed));
        }

        [Fact]
        public void ResolveSignalledRetrievalParent_IsTheSignalledKerbal_InTheSameTreeOnly()
        {
            var (tree, kerbal) = BuildKerbalTree();
            var signal = new GroundPartPlacement.ForeignRetrievalSignal
            {
                TreeId = tree.Id, KerbalRecordingId = kerbal.RecordingId, SignalUT = SignalUT
            };
            Assert.Same(kerbal, GroundPartPlacement.ResolveSignalledRetrievalParent(tree, signal));

            Assert.Null(GroundPartPlacement.ResolveSignalledRetrievalParent(tree, null));
            Assert.Null(GroundPartPlacement.ResolveSignalledRetrievalParent(null, signal));
            signal.TreeId = "another-tree";
            Assert.Null(GroundPartPlacement.ResolveSignalledRetrievalParent(tree, signal));
            signal.TreeId = tree.Id;
            signal.KerbalRecordingId = "gone";
            Assert.Null(GroundPartPlacement.ResolveSignalledRetrievalParent(tree, signal));
        }

        [Fact]
        public void BuildForeignRetrievalSegmentEvent_IsAPartRemoval_WithInvariantDetails()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                SegmentEvent e = GroundPartPlacement.BuildForeignRetrievalSegmentEvent(1100.5, GroundPart, GroundPartPid);
                Assert.Equal(1100.5, e.ut);
                Assert.Equal(SegmentEventType.PartRemoved, e.type);
                Assert.Equal("groundpart part=DeployedSeismicSensor action=retrieve pid=9191919", e.details);
                Assert.Equal("groundpart part=unknown action=retrieve pid=0",
                    GroundPartPlacement.BuildForeignRetrievalSegmentEvent(1.0, null, 0u).details);

                Assert.Equal(
                    "Foreign ground part retrieval signalled: part='DeployedSeismicSensor' vesselPid=4242421 " +
                    "kerbalRec=kerbal ut=1095.30; adopting it at its destroy",
                    GroundPartPlacement.FormatForeignRetrievalNotedLog(GroundPart, GroundPid, "kerbal", SignalUT));
                Assert.Equal(
                    "Foreign ground part retrieval not recorded: stage=signal reason=NotRecording " +
                    "vesselPid=4242421 part='DeployedSeismicSensor'",
                    GroundPartPlacement.FormatForeignRetrievalSkipLog(
                        "signal", ForeignInventoryTransferVerdict.NotRecording, GroundPid, GroundPart));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void SameTreeRetrieval_StaysOnTheMemberPath_AndIsNeverAdoptedAsForeign()
        {
            // A part the kerbal placed in this tree: the Removed signal records on the member, and
            // the transfer gate refuses it as a tree vessel, so it is never adopted twice.
            var (tree, kerbal) = BuildKerbalTree();
            var (bp, member) = GroundPartPlacement.BuildPlacementBranchData(
                kerbal.RecordingId, tree.Id, 1050.0, GroundPid, "Seismic sensor", kerbal.Generation);
            GroundPartPlacement.AttachMember(tree, kerbal, bp, member, GroundPartPid, GroundPart, 1050.0);

            var pending = new HashSet<uint>();
            var outcome = GroundPartPlacement.HandleRemovedSignal(
                tree, GroundPid, GroundPartPid, GroundPart, SignalUT, pending);
            Assert.Equal(GroundPartPlacement.RemovedSignalOutcome.Recorded, outcome);
            Assert.Contains(GroundPid, pending);

            ForeignInventoryTransferVerdict verdict = ForeignInventoryTransfer.Evaluate(
                true, true, false, true, KerbalPid, KerbalPid, GroundPid, false,
                ForeignInventoryTransfer.ResolveMembership(tree, GroundPid));
            Assert.Equal(ForeignInventoryTransferVerdict.ChangedVesselIsTreeMember, verdict);
            Assert.False(GroundPartPlacement.ShouldNoteForeignRetrieval(outcome, verdict));
        }

        [Fact]
        public void AForeignPartsSignal_IsNotAMember_AndTheGateAdoptsIt()
        {
            var (tree, _) = BuildKerbalTree();
            var outcome = GroundPartPlacement.HandleRemovedSignal(
                tree, GroundPid, GroundPartPid, GroundPart, SignalUT, new HashSet<uint>());
            Assert.Equal(GroundPartPlacement.RemovedSignalOutcome.NotAMember, outcome);
            ForeignInventoryTransferVerdict verdict = ForeignInventoryTransfer.Evaluate(
                true, true, false, true, KerbalPid, KerbalPid, GroundPid, false,
                ForeignInventoryTransfer.ResolveMembership(tree, GroundPid));
            Assert.True(GroundPartPlacement.ShouldNoteForeignRetrieval(outcome, verdict));
        }

        // ---- the member ----

        [Fact]
        public void TheAdoptedMember_EndsDisassembledAtTheRetrieval_AndNeverSpawns()
        {
            var (tree, kerbal) = BuildKerbalTree();
            Recording member = Retrieve(tree, kerbal);

            Assert.True(ForeignInventoryTransfer.IsTransferMember(tree, member));
            Assert.Equal(member.RecordingId, tree.BackgroundMap[GroundPid]);
            Assert.Null(kerbal.ChildBranchPointId);
            Assert.Equal(TerminalState.Disassembled, member.TerminalStateValue);
            Assert.Equal(RetrieveUT, member.StartUT);
            Assert.Equal(RetrieveUT, member.EndUT);
            Assert.False(member.VesselDestroyed);
            Assert.Single(member.Points);
            Assert.False(ParsekFlight.IsZeroPointLeaf(member));
            Assert.False(GhostPlaybackLogic.IsSpawnableTerminal(member.TerminalStateValue.Value));

            SegmentEvent e = Assert.Single(member.SegmentEvents);
            Assert.Equal(SegmentEventType.PartRemoved, e.type);
            Assert.Contains("action=retrieve", e.details);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("Foreign inventory transfer: vessel joined the tree vesselPid=4242421")
                && l.Contains("groundpart part=DeployedSeismicSensor action=retrieve pid=9191919"));
        }

        [Fact]
        public void TheStampLine_CarriesTheForeignRetrievalReason()
        {
            Assert.Equal(
                "Recording terminal: kind=Disassembled reason=foreign-ground-part-retrieved " +
                "vessel='Seismic sensor' pid=4242421 parts=1 rec=m1 ut=1100.000",
                ParsekFlight.FormatDisassembledTerminalLog(
                    "Seismic sensor", GroundPid, 1, "m1", RetrieveUT, GroundPartPlacement.ForeignRetrievedLogReason));
        }

        // ---- after a rewind to before the retrieval ----

        [Fact]
        public void RewindToBeforeTheRetrieval_HoldsTheRealGroundPart()
        {
            var (tree, kerbal) = BuildKerbalTree();
            Recording member = Retrieve(tree, kerbal);
            var committed = new List<Recording> { kerbal, member };

            int matchedWithoutFuture;
            var held = ReFlyInvokeHold.Classify(
                new List<(uint, string)> { (GroundPid, GroundGuid), (KerbalPid, KerbalGuid) },
                null, committed, new List<GameAction>(), null, LaunchUT, out matchedWithoutFuture);

            ReFlyHoldEntry entry = held.Find(h => h.Pid == GroundPid);
            Assert.NotNull(entry);
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, entry.Evidence);
            Assert.Equal(member.RecordingId, entry.RecordingId);
            Assert.Equal(RetrieveUT, entry.FirstClaimUT);
            Assert.Contains(member.RecordingId, entry.FlyingRecordingIds);
            Assert.True(RewindSpawnScope.WillReplayAfterRewind(member, LaunchUT));
        }

        [Fact]
        public void Control_WithoutTheMember_TheRewindHoldsNothing()
        {
            var (_, kerbal) = BuildKerbalTree();
            int matchedWithoutFuture;
            var held = ReFlyInvokeHold.Classify(
                new List<(uint, string)> { (GroundPid, GroundGuid) },
                null, new List<Recording> { kerbal }, new List<GameAction>(), null, LaunchUT,
                out matchedWithoutFuture);
            Assert.Empty(held);
        }

        [Fact]
        public void ARewindAfterTheRetrieval_HoldsNothing()
        {
            var (tree, kerbal) = BuildKerbalTree();
            Retrieve(tree, kerbal);
            int matchedWithoutFuture;
            var held = ReFlyInvokeHold.Classify(
                new List<(uint, string)> { (GroundPid, GroundGuid) },
                null, new List<Recording>(tree.Recordings.Values), new List<GameAction>(), null,
                RetrieveUT + 10.0, out matchedWithoutFuture);
            Assert.Empty(held);
        }

        [Fact]
        public void AnotherLaunchOnTheSamePid_IsNeverHeld()
        {
            var (tree, kerbal) = BuildKerbalTree();
            Retrieve(tree, kerbal);
            int matchedWithoutFuture;
            var held = ReFlyInvokeHold.Classify(
                new List<(uint, string)> { (GroundPid, OtherLaunchGuid) },
                null, new List<Recording>(tree.Recordings.Values), new List<GameAction>(), null,
                LaunchUT, out matchedWithoutFuture);
            Assert.DoesNotContain(held, h => h.Pid == GroundPid);
        }

        [Fact]
        public void TheChainClaim_IsTerminated_SoTheHoldComesFromTheMembersLaunch()
        {
            var (tree, kerbal) = BuildKerbalTree();
            Recording member = Retrieve(tree, kerbal);
            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, LaunchUT, supersedes: null);
            Assert.True(chains.ContainsKey(GroundPid));
            Assert.Equal(member.RecordingId, chains[GroundPid].TipRecordingId);
            Assert.True(chains[GroundPid].IsTerminated);
            Assert.Empty(RewindVesselHold.CollectChainHolds(chains, LaunchUT, pid => GroundGuid));
        }

        [Fact]
        public void TheEarlierFlightsPlacedPart_IsKeptForTheHold_AndItsEndSpawnIsSuperseded()
        {
            // The earlier flight placed the part (a GroundPartPlaced member) and spawned it real at
            // its end under a KSP-unique spawn pid; the retrieval member flies that pid.
            const uint PlacedPid = 777u;
            var earlierTree = new RecordingTree { Id = "tree-a", TreeName = "Earlier", RootRecordingId = "kerbalA" };
            var kerbalA = new Recording
            {
                RecordingId = "kerbalA", TreeId = earlierTree.Id, VesselPersistentId = 61u,
                ExplicitStartUT = 400.0, ExplicitEndUT = 600.0, TerminalStateValue = TerminalState.Boarded
            };
            earlierTree.AddOrReplaceRecording(kerbalA);
            var (placeBp, placed) = GroundPartPlacement.BuildPlacementBranchData(
                kerbalA.RecordingId, earlierTree.Id, 500.0, PlacedPid, "Seismic sensor", 0);
            GroundPartPlacement.AttachMember(earlierTree, kerbalA, placeBp, placed, 5u, GroundPart, 500.0);
            placed.ExplicitEndUT = 600.0;
            placed.TerminalStateValue = TerminalState.Landed;
            placed.SpawnedVesselPersistentId = GroundPid;
            placed.VesselSpawned = true;

            var (tree, kerbal) = BuildKerbalTree();
            Recording member = Retrieve(tree, kerbal);

            var trees = new List<RecordingTree> { earlierTree, tree };
            var all = new List<Recording>(earlierTree.Recordings.Values);
            all.AddRange(tree.Recordings.Values);
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                all, LaunchUT, ForeignInventoryTransfer.CollectForeignAdoptedVesselMemberRecordingIds(trees));
            Assert.DoesNotContain(GroundPid, scope.StripPids);
            Assert.Contains(GroundPid, scope.KeptPids);

            string reason;
            Assert.True(TreeCommitService.ShouldMarkSupersededTerminalSpawn(placed, member, LaunchUT, out reason));
        }

        // ---- the live seam's wiring ----

        [Fact]
        public void TheSeams_RouteAForeignGroundPartToTheAdoption()
        {
            string terminal = ReadSource("Controllers/ParsekFlight.TerminalEvents.cs").Replace("\r\n", "\n");
            Assert.Contains(
                "return SurfaceCapture.TryAdoptForeignConstructionPickup(v)\n" +
                "                    || SurfaceCapture.TryAdoptForeignGroundPartRetrieval(v);",
                terminal);

            string seam = ReadSource("Controllers/ParsekFlightSurfaceCapture.cs");
            Assert.Contains("GroundPartPlacement.ShouldNoteForeignRetrieval(outcome, verdict)", seam);
            Assert.Contains("GroundPartPlacement.NoteForeignRetrievalSignal(", seam);
            Assert.Contains("GroundPartPlacement.IsForeignRetrievalDeath(signalled, deployedOnGround)", seam);
            Assert.Contains("GroundPartPlacement.RetrievedTerminalReason);", seam);
        }

        private static string ReadSource(string fileName)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = System.IO.Path.Combine(dir, "Source", "Parsek", fileName);
                if (System.IO.File.Exists(candidate))
                    return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(candidate));
                dir = System.IO.Path.GetDirectoryName(dir);
            }
            throw new System.IO.FileNotFoundException(fileName + " not found above " +
                AppDomain.CurrentDomain.BaseDirectory);
        }
    }
}
