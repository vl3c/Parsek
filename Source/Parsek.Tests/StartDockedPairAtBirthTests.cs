using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight that starts docked to a depot no recording saw it dock to (finding A-1 / B2): the
    /// pair's start cargo is on the tree recording from the first moment, so a quickload or a
    /// switch away and back between loading and undocking keeps the depot as the paid origin.
    /// </summary>
    [Collection("Sequential")]
    public class StartDockedPairAtBirthTests : IDisposable
    {
        private const uint ShipRoot = 1000u, DepotRoot = 2000u;
        private static readonly List<uint> ShipParts = new List<uint> { 101u, 102u };
        private static readonly List<uint> DepotParts = new List<uint> { 201u };
        private const double Start = 500.0, Undock = 900.0;

        private readonly List<string> log = new List<string>();

        public StartDockedPairAtBirthTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode Vessel(params (uint part, double fuel)[] parts)
        {
            var v = new ConfigNode("VESSEL");
            foreach ((uint part, double fuel) in parts)
            {
                ConfigNode p = v.AddNode("PART");
                p.AddValue("name", "fuelTank");
                p.AddValue("persistentId", part.ToString(CultureInfo.InvariantCulture));
                if (fuel < 0)
                    continue;
                ConfigNode r = p.AddNode("RESOURCE");
                r.AddValue("name", "LiquidFuel");
                r.AddValue("amount", fuel.ToString("R", CultureInfo.InvariantCulture));
                r.AddValue("maxAmount", "1000");
            }
            return v;
        }

        private static ConfigNode Pair(double ship, double depot) => Vessel((101u, -1), (102u, ship), (201u, depot));

        /// <summary>What the recorder takes at its start from the docked pair it finds.</summary>
        private static RouteOriginProof PairFoundAtStart(ConfigNode pair, out List<uint> parts)
        {
            RouteProofCapture.BuildStartRouteOriginProof((int)global::Vessel.Situations.LANDED, false,
                new List<DockSeamPairCandidate>
                {
                    new DockSeamPairCandidate(102u,
                        new DockSeamHalfIdentity(true, "Tanker", (int)VesselType.Ship, ShipRoot),
                        new DockSeamHalfIdentity(true, "Depot", (int)VesselType.Base, DepotRoot),
                        ShipParts, DepotParts, (int)global::Vessel.Situations.LANDED, "Mun", 1, 2, 3),
                }, 1, pair, "Tanker", 77u, out RouteOriginProof proof, out parts);
            Assert.NotNull(proof);
            return proof;
        }

        private static RecordingTree Tree(out Recording rec)
        {
            rec = new Recording
            {
                RecordingId = "run", TreeId = "tree", VesselName = "Tanker",
                VesselPersistentId = 77u, ExplicitStartUT = Start,
            };
            var tree = new RecordingTree { Id = "tree", RootRecordingId = "run", ActiveRecordingId = "run" };
            tree.AddOrReplaceRecording(rec);
            return tree;
        }

        /// <summary>A recorder starts on the active recording of the tree, docked.</summary>
        private static bool RecorderStarts(RecordingTree tree, ConfigNode pair, double ut, out RouteOriginProof pending, out List<uint> parts)
        {
            pending = PairFoundAtStart(pair, out parts);
            return RouteProofCapture.WriteStartDockedPairAtBirth(tree, tree.Recordings[tree.ActiveRecordingId], pending, ut);
        }

        private static void Sample(Recording rec, double ut) => rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Mun" });

        /// <summary>The quicksave and its load: the tree recording as the save keeps it.</summary>
        private static RecordingTree SavedAndLoaded(RecordingTree tree)
        {
            Recording rec = tree.Recordings["run"];
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);
            RecordingTree back = Tree(out Recording loaded);
            RecordingTreeRecordCodec.LoadRecordingFrom(node, loaded);
            loaded.Points.AddRange(rec.Points);
            return back;
        }

        /// <summary>The recorder stops for the undock, what it holds is copied over, the undock binds.</summary>
        private static bool Undocks(RecordingTree tree, RouteOriginProof pending, List<uint> parts, double ship, double depot)
        {
            Recording rec = tree.Recordings["run"];
            var capture = new Recording { RecordingId = "capture", VesselSnapshot = Pair(ship, depot) };
            RouteProofCapture.AttachEndManifestsAndForwardToCapture(capture, pending, parts);
            ParsekFlight.ApplyCapturedLogisticsMetadataToRecording(rec, capture, "AppendCapturedDataToRecording");
            rec.VesselSnapshot = Pair(ship, depot);
            return RouteSplitStay.TryBindStartDockedOrigin(tree, rec, Undock,
                77u, "aaaa", Vessel((101u, -1), (102u, ship)), 88u, "bbbb", Vessel((201u, depot)), "Flight");
        }

        private static void AssertPaidOrigin(Recording rec, double startFuel, double endFuel)
        {
            Assert.True(RouteAnalysisEngine.HasDockedOriginProof(rec));
            Assert.Equal(DepotRoot, rec.RouteOriginProof.StartDockedOriginRootPartUId);
            Assert.Equal(OriginPickupKind.Gain, rec.RouteOriginProof.StartDockedOriginPickupKind);
            Assert.Equal(startFuel, rec.RouteOriginProof.StartTransportResources["LiquidFuel"].amount);
            Assert.Equal(endFuel, rec.RouteOriginProof.EndTransportResources["LiquidFuel"].amount);
            // Where the depot stood: the route finds it by this place when its ids are gone.
            Assert.Equal("Mun", rec.RouteOriginProof.StartDockedOriginBodyName);
            Assert.Equal(1.0, rec.RouteOriginProof.StartDockedOriginLatitude);
            Assert.True(rec.RouteOriginProof.StartDockedOriginIsSurface);
        }

        // catches: F5 after loading, F9, undock: the recorder after the load takes the full tank as
        // the start, no cargo rose, and the depot is no origin.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LoadedThenQuickloaded_OrLeftAndComeBackTo_TheDepotIsStillTheOrigin(bool quickload)
        {
            RecordingTree tree = Tree(out Recording rec);
            RecorderStarts(tree, Pair(10, 900), Start, out _, out _);
            Sample(rec, 510);
            if (quickload)
                tree = SavedAndLoaded(tree);

            Assert.False(RecorderStarts(tree, Pair(400, 510), 600, out RouteOriginProof later, out List<uint> parts));
            Assert.True(Undocks(tree, later, parts, 400, 510));
            AssertPaidOrigin(tree.Recordings["run"], 10, 400);
        }

        // Mirror: nothing was loaded, before or after the quickload: still no origin.
        [Fact]
        public void NothingLoaded_StaysNoOrigin()
        {
            RecordingTree tree = Tree(out Recording rec);
            RecorderStarts(tree, Pair(400, 510), Start, out _, out _);
            Sample(rec, 510);
            tree = SavedAndLoaded(tree);
            RecorderStarts(tree, Pair(400, 510), 600, out RouteOriginProof later, out List<uint> parts);
            Undocks(tree, later, parts, 400, 510);
            Assert.False(RouteAnalysisEngine.HasDockedOriginProof(tree.Recordings["run"]));
        }

        // Mirror: the flight nobody interrupts ends with the proof it always had.
        [Fact]
        public void Uninterrupted_EndsAsWithoutTheEarlyWrite()
        {
            RecordingTree early = Tree(out Recording a);
            RecorderStarts(early, Pair(10, 900), Start, out RouteOriginProof pa, out List<uint> partsA);
            Assert.NotNull(a.RouteOriginProof);
            Assert.NotSame(pa, a.RouteOriginProof);
            RecordingTree late = Tree(out Recording b);
            RouteOriginProof pb = PairFoundAtStart(Pair(10, 900), out List<uint> partsB);
            Assert.True(Undocks(early, pa, partsA, 400, 510));
            Assert.True(Undocks(late, pb, partsB, 400, 510));
            AssertPaidOrigin(a, 10, 400);
            var na = new ConfigNode("RECORDING");
            var nb = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(na, a);
            RecordingTreeRecordCodec.SaveRecordingInto(nb, b);
            Assert.Equal(nb.GetNode("ROUTE_ORIGIN_PROOF").ToString(), na.GetNode("ROUTE_ORIGIN_PROOF").ToString());
        }

        // catches: a recording that already flew taking the tanks of a later moment as its start.
        [Fact]
        public void NotAtBirth_OrAlreadyWritten_IsLeftAlone()
        {
            RecordingTree tree = Tree(out Recording rec);
            Sample(rec, 450);
            Assert.False(RecorderStarts(tree, Pair(10, 900), Start, out _, out _));
            Assert.Null(rec.RouteOriginProof);

            tree = Tree(out rec);
            Assert.True(RecorderStarts(tree, Pair(10, 900), Start, out _, out _));
            RouteOriginProof first = rec.RouteOriginProof;
            Assert.False(RecorderStarts(tree, Pair(400, 510), Start, out _, out _));
            Assert.Same(first, rec.RouteOriginProof);
            Assert.Contains(log, l => l.Contains("RouteOriginProof start written to tree recording: recording=run")
                && l.Contains("halfARoot=1000 halfBRoot=2000"));
        }

        [Fact]
        public void NoPairOrNoTreeRecording_WritesNothing()
        {
            RecordingTree tree = Tree(out Recording rec);
            Assert.False(RouteProofCapture.WriteStartDockedPairAtBirth(tree, rec, null, Start));
            Assert.False(RouteProofCapture.WriteStartDockedPairAtBirth(null, null, PairFoundAtStart(Pair(1, 1), out _), Start));
            Assert.Null(rec.RouteOriginProof);
        }

        // Mirror: the tree recorded the dock of this stay. Its window says what was loaded, also
        // for a later leg of the stay; the recording takes the pair at its stop, as before.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DockHeldByTheTree_WritesNothing(bool laterLeg)
        {
            RecordingTree tree = Tree(out Recording rec);
            rec.ParentBranchPointId = "dock";
            tree.BranchPoints.Add(new BranchPoint { Id = "dock", Type = BranchPointType.Dock, UT = Start });
            if (laterLeg)
            {
                var leg = new Recording { RecordingId = "leg", TreeId = "tree", ParentBranchPointId = "eva", ExplicitStartUT = 600 };
                tree.AddOrReplaceRecording(leg);
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "eva", Type = BranchPointType.EVA, UT = 600, ParentRecordingIds = new List<string> { "run" },
                });
                tree.ActiveRecordingId = "leg";
            }
            Assert.False(RecorderStarts(tree, Pair(10, 900), 600, out _, out _));
            Assert.Null(tree.Recordings[tree.ActiveRecordingId].RouteOriginProof);
        }

        // A switch segment is made with one sample at its start; that is still its birth.
        [Fact]
        public void SwitchSegment_IsAtBirthWithItsBoundarySample()
        {
            RecordingTree tree = Tree(out Recording rec);
            rec.SwitchSegmentSessionId = "session";
            Sample(rec, Start);
            Assert.True(RecorderStarts(tree, Pair(10, 900), Start, out _, out _));
        }

        // catches: after a load an empty hold reading as "never looked at", so a part stored later
        // is no gain, or a part that was there from the start reading as one.
        [Fact]
        public void AnEmptyHoldAtTheStart_SurvivesTheSave()
        {
            RecordingTree tree = Tree(out Recording rec);
            RecorderStarts(tree, Pair(10, 900), Start, out _, out _);
            StartDockedSeamPair pair = SavedAndLoaded(tree).Recordings["run"].RouteOriginProof.StartDockedPair;
            Assert.Equal(ShipParts, pair.HalfA.PartPersistentIds);
            Assert.Equal(DepotParts, pair.HalfB.PartPersistentIds);
            Assert.Equal(10.0, pair.HalfA.StartResources["LiquidFuel"].amount);
            Assert.Equal(900.0, pair.HalfB.StartResources["LiquidFuel"].amount);
            Assert.NotNull(pair.HalfA.StartInventory);
            Assert.Empty(pair.HalfA.StartInventory);

            rec.RouteOriginProof.StartDockedPair.HalfA.StartInventory = null;
            Assert.Null(SavedAndLoaded(tree).Recordings["run"].RouteOriginProof.StartDockedPair.HalfA.StartInventory);
            rec.RouteOriginProof.StartDockedPair.HalfA.StartInventory = new List<InventoryPayloadItem>
                { new InventoryPayloadItem { IdentityHash = "h", PartName = "evaChute", Quantity = 2 } };
            InventoryPayloadItem item = Assert.Single(
                SavedAndLoaded(tree).Recordings["run"].RouteOriginProof.StartDockedPair.HalfA.StartInventory);
            Assert.Equal(2, item.Quantity);
        }

        // The working data goes with the bind: a finished flight's save is what it always was.
        [Fact]
        public void ABoundPair_SavesItsIdentityOnly()
        {
            RecordingTree tree = Tree(out Recording rec);
            RecorderStarts(tree, Pair(10, 900), Start, out RouteOriginProof pending, out List<uint> parts);
            Undocks(tree, pending, parts, 400, 510);
            StartDockedSeamPair pair = SavedAndLoaded(tree).Recordings["run"].RouteOriginProof.StartDockedPair;
            Assert.Equal(ShipRoot, pair.HalfA.RootPartUId);
            Assert.Null(pair.HalfA.PartPersistentIds);
            Assert.Null(pair.HalfA.StartResources);
            Assert.Null(pair.HalfA.StartInventory);
        }
    }
}
