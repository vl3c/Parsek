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

        // ---- The flight is saved while the ship stands docked, and the undock comes in a later visit.

        private const uint Target = 301u;

        private sealed class LaterVisit
        {
            public RecordingTree Tree;
            public Recording Visit, Away;
            public bool Bound;
        }

        /// <summary>Docked from the start with 10 aboard, loaded to <paramref name="leftWith"/>, saved
        /// and left at 600; flown again from 5000 and undocked at 5100; what is aboard then goes to
        /// another ship at 5300.</summary>
        private static LaterVisit LoadsLeavesAndUndocksLater(
            (double ship, double depot) leftWith, (double ship, double depot) parted,
            Action<LaterVisit> meanwhile = null, bool saved = true, BranchPointType backBy = BranchPointType.VesselSwitchContinuation)
        {
            var f = new LaterVisit { Tree = Tree(out _) };
            RecorderStarts(f.Tree, Pair(10, 900), Start, out _, out _);
            f.Tree = SavedAndLoaded(f.Tree);
            Recording root = f.Tree.Recordings["run"];
            root.ExplicitEndUT = 600.0;
            root.StartBodyName = "Mun";
            root.ChildBranchPointId = "back";
            f.Visit = new Recording
            {
                RecordingId = "visit", TreeId = "tree", VesselName = "Tanker", VesselPersistentId = 77u,
                ParentBranchPointId = "back", ExplicitStartUT = 5000.0, ExplicitEndUT = 5100.0, StartBodyName = "Mun",
            };
            f.Tree.BranchPoints.Add(new BranchPoint
            {
                Id = "back", Type = backBy, UT = 5000.0,
                ParentRecordingIds = new List<string> { "run" }, ChildRecordingIds = new List<string> { "visit" },
            });
            f.Tree.AddOrReplaceRecording(f.Visit);
            f.Tree.ActiveRecordingId = "visit";
            RecorderStarts(f.Tree, Pair(leftWith.ship, leftWith.depot), 5000.0, out _, out _);
            meanwhile?.Invoke(f);

            ConfigNode ship = Vessel((101u, -1), (102u, parted.ship)), depot = Vessel((201u, parted.depot));
            f.Visit.VesselSnapshot = Pair(parted.ship, parted.depot);
            f.Bound = RouteSplitStay.TryBindStartDockedOrigin(f.Tree, f.Visit, 5100.0,
                77u, "aaaa", ship, 88u, "bbbb", depot, "Flight", id => saved && id == "run");

            var (left, away, stays) = ParsekFlight.BuildSplitBranchData(
                "visit", "tree", 5100.0, BranchPointType.Undock, 77u, "Tanker", 88u, "Depot");
            f.Visit.ChildBranchPointId = left.Id;
            away.ExplicitEndUT = 5300.0;
            away.StartBodyName = "Mun";
            away.GhostVisualSnapshot = ship;
            stays.ExplicitEndUT = 5110.0;
            stays.GhostVisualSnapshot = depot;
            f.Tree.BranchPoints.Add(left);
            f.Tree.AddOrReplaceRecording(away);
            f.Tree.AddOrReplaceRecording(stays);

            var (met, docked) = ParsekFlight.BuildMergeBranchData(new List<string> { away.RecordingId }, "tree",
                5300.0, BranchPointType.Dock, 77u, "Tanker", 99u, RouteConnectionKind.DockingPort);
            away.ChildBranchPointId = met.Id;
            RouteConnectionWindow window = RouteProofCapture.BuildDockRouteConnectionWindow(
                5300.0, 99u, RouteConnectionKind.DockingPort, Vessel((101u, -1), (102u, parted.ship), (Target, 0)),
                ShipParts.ToArray(), new[] { Target },
                new RouteEndpoint { VesselPersistentId = 99u, BodyName = "Mun", Latitude = 4, Longitude = 5, Altitude = 6, IsSurface = true }, 1);
            window.EndpointRootPartUId = 3000u;
            docked.ExplicitEndUT = 5400.0;
            docked.RouteConnectionWindows = new List<RouteConnectionWindow> { window };
            f.Tree.BranchPoints.Add(met);
            f.Tree.AddOrReplaceRecording(docked);

            ConfigNode empty = Vessel((101u, -1), (102u, 0)), filled = Vessel((Target, parted.ship));
            Assert.NotNull(RouteSplitStay.TryCompleteWindowAtUndock(f.Tree, docked, 5400.0, id => false, empty, filled));
            var (done, home, other) = ParsekFlight.BuildSplitBranchData(
                docked.RecordingId, "tree", 5400.0, BranchPointType.Undock, 77u, "Tanker", 99u, "Target");
            docked.ChildBranchPointId = done.Id;
            home.ExplicitEndUT = other.ExplicitEndUT = 5410.0;
            f.Tree.BranchPoints.Add(done);
            f.Tree.AddOrReplaceRecording(home);
            f.Tree.AddOrReplaceRecording(other);
            f.Tree.ActiveRecordingId = home.RecordingId;
            f.Away = away;
            return f;
        }

        private static void AssertDepotOffered(LaterVisit f)
        {
            Assert.True(f.Bound);
            AssertPaidOrigin(f.Visit, 10, 400);
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(r.IsEligible, r.Status + " " + r.RejectDetail);
            Assert.Equal(400.0, Assert.Single(r.Stops).ResourceDeliveryManifest["LiquidFuel"]);
            RouteCreationFormatters.RouteOriginIdentity id = RouteCreationFormatters.ResolveOriginIdentity(r, f.Tree);
            Assert.Equal(RouteCreationFormatters.RouteOriginKind.Depot, id.Kind);
            Assert.Equal(DepotRoot, id.DepotRootPartUId);
        }

        // catches: load at a depot, look at the Space Center, come back and undock: the visit opens
        // with full tanks, nothing rose, and the flight is offered from nowhere.
        [Theory]
        [InlineData(BranchPointType.VesselSwitchContinuation, true)]
        [InlineData(BranchPointType.EVA, false)]
        public void LoadedThenSavedWhileDocked_TheLaterUndockStillStartsAtTheDepot(BranchPointType backBy, bool saved)
        {
            AssertDepotOffered(LoadsLeavesAndUndocksLater((400, 510), (400, 510), saved: saved, backBy: backBy));
            Assert.Contains(log, l => l.Contains("measured from its first recording: recording=visit stayBegan=run legs=2"));
        }

        // Mirrors: nothing was loaded; the ship gave more than it took; the tanks filled with more than
        // the depot lost while nobody looked (the last visit alone saw a load of 50 then).
        [Theory]
        [InlineData(10, 900, 10, 900, null)]
        [InlineData(0, 910, 5, 905, null)]
        [InlineData(350, 900, 400, 850, "the ship gained cargo the other vessel did not lose")]
        public void WhatTheWholeStayDidNotLoad_IsNoOrigin(
            double leftWith, double leftDepot, double parted, double partedDepot, string why)
        {
            LaterVisit f = LoadsLeavesAndUndocksLater((leftWith, leftDepot), (parted, partedDepot));
            Assert.False(RouteAnalysisEngine.HasDockedOriginProof(f.Visit));
            Assert.Same(f.Tree.Recordings["run"], RouteAnalysisEngine.ResolveOriginRecording(f.Tree, null));
            Assert.Equal(why != null, log.Any(l => l.Contains("RouteOriginProof of a split stay not bound: " + why)));
        }

        // catches: cargo another flight's ship may have brought read as loaded from the depot.
        [Fact]
        public void AnotherFlightsShipDockedMeanwhile_IsNoOrigin()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = "tug", TreeId = "tugs", ExplicitStartUT = 700, ExplicitEndUT = 800,
                RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "w", DockUT = 700, UndockUT = 800,
                        TransportPartPersistentIds = new List<uint> { 901u }, EndpointPartPersistentIds = new List<uint> { 201u },
                    },
                },
            });
            RecordingStore.BumpStateVersion();
            LaterVisit f = LoadsLeavesAndUndocksLater((400, 510), (400, 510));
            Assert.False(f.Bound);
            Assert.False(RouteAnalysisEngine.HasDockedOriginProof(f.Visit));
            Assert.Contains(log, l => l.Contains("not bound: a ship of another flight docked during the stay"));
        }

        // Mirror: the ship was away in between, or its parts are not those it had: two stays.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnotherStay_OrOtherParts_StartsFromItsOwnTanks(bool undockedBetween)
        {
            LaterVisit f = LoadsLeavesAndUndocksLater((400, 510), (400, 510),
                g =>
                {
                    if (undockedBetween)
                        g.Tree.BranchPoints.Single(b => b.Id == "back").Type = BranchPointType.Undock;
                    else
                        g.Tree.Recordings["run"].RouteOriginProof.StartDockedPair.HalfA.PartPersistentIds.Add(103u);
                });
            Assert.False(RouteAnalysisEngine.HasDockedOriginProof(f.Visit));
        }

        // The undock after a return within 10 s is recorded into the saved recording's live copy; the
        // commit keeps the saved row and appends the rest, and the depot goes with that.
        [Theory]
        [InlineData(false, true, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        public void AppendedPiece_TakesTheDepotItsUndockBound(bool row, bool live, bool takes)
        {
            Recording With(bool bound) => new Recording
            {
                RouteOriginProof = new RouteOriginProof
                {
                    StartDockedOriginBindState = bound ? StartDockedOriginBindState.BoundAtUndock
                        : StartDockedOriginBindState.PairPendingBinding,
                    StartDockedOriginRootPartUId = bound ? 42u : 0u,
                },
            };
            var piece = new Recording();
            piece.TakeBoundOriginProof(With(row), With(live));
            Assert.Equal(takes, piece.RouteOriginProof != null);
        }

        private static RouteRunCargoManifest Aboard(double atStart, double atEnd, params uint[] parts) => new RouteRunCargoManifest
        {
            TransportPartPersistentIds = new List<uint>(parts), EndCaptured = true,
            StartTransportResources = Fuel(atStart), EndTransportResources = Fuel(atEnd),
        };

        private static Dictionary<string, ResourceAmount> Fuel(double amount)
            => new Dictionary<string, ResourceAmount> { ["LiquidFuel"] = new ResourceAmount { amount = amount, maxAmount = 9000 } };

        // The ship brings 400 to two stops, 200 each: at 5300 and at 5600. With flownFromStation the
        // station is one vessel both times and its half flew the first dock (the ship is its target).
        private static void DeliversInTwoStops(LaterVisit f, bool flownFromStation)
        {
            Recording docked = f.Tree.Recordings.Values.Single(r => r.RouteConnectionWindows?.Count > 0);
            Recording home = f.Tree.Recordings[f.Tree.ActiveRecordingId];
            uint[] ship = ShipParts.ToArray();
            uint other = flownFromStation ? Target : 302u;
            uint otherPid = flownFromStation ? 99u : 98u;
            RouteConnectionWindow Dock(double ut, uint pid, uint rootPart, ConfigNode pair, uint[] own, uint[] theirs)
            {
                RouteConnectionWindow w = RouteProofCapture.BuildDockRouteConnectionWindow(
                    ut, pid, RouteConnectionKind.DockingPort, pair, own, theirs,
                    new RouteEndpoint
                    {
                        VesselPersistentId = pid, BodyName = "Mun", Latitude = pid == 98u ? 14 : 4, Longitude = 5,
                        Altitude = 6, IsSurface = true, RootPartUId = rootPart,
                    }, 1);
                w.EndpointRootPartUId = rootPart;
                return w;
            }

            ConfigNode first = Vessel((101u, -1), (102u, 400), (Target, 0));
            docked.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                flownFromStation
                    ? Dock(5300.0, 77u, ShipRoot, first, new[] { Target }, ship)
                    : Dock(5300.0, 99u, 3000u, first, ship, new[] { Target }),
            };
            Assert.NotNull(RouteSplitStay.TryCompleteWindowAtUndock(f.Tree, docked, 5400.0, id => false,
                Vessel((101u, -1), (102u, 200)), Vessel((Target, 200))));

            home.ExplicitEndUT = 5600.0;
            home.StartBodyName = "Mun";
            home.GhostVisualSnapshot = Vessel((101u, -1), (102u, 200));
            var (met, last) = ParsekFlight.BuildMergeBranchData(new List<string> { home.RecordingId }, "tree",
                5600.0, BranchPointType.Dock, 77u, "Tanker", otherPid, RouteConnectionKind.DockingPort);
            home.ChildBranchPointId = met.Id;
            double had = flownFromStation ? 200 : 0;
            last.ExplicitEndUT = 5700.0;
            last.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                Dock(5600.0, otherPid, flownFromStation ? 3000u : 4000u,
                    Vessel((101u, -1), (102u, 200), (other, had)), ship, new[] { other }),
            };
            f.Tree.BranchPoints.Add(met);
            f.Tree.AddOrReplaceRecording(last);
            Assert.NotNull(RouteSplitStay.TryCompleteWindowAtUndock(f.Tree, last, 5700.0, id => false,
                Vessel((101u, -1), (102u, 0)), Vessel((other, had + 200))));
            var (parted, flownHome, left) = ParsekFlight.BuildSplitBranchData(
                last.RecordingId, "tree", 5700.0, BranchPointType.Undock, 77u, "Tanker", otherPid, "Station");
            last.ChildBranchPointId = parted.Id;
            flownHome.ExplicitEndUT = left.ExplicitEndUT = 5710.0;
            f.Tree.BranchPoints.Add(parted);
            f.Tree.AddOrReplaceRecording(flownHome);
            f.Tree.AddOrReplaceRecording(left);
            f.Tree.ActiveRecordingId = flownHome.RecordingId;
        }

        // catches: what the depot made while the ship stood at it (in the visit and while the player
        // was away) taken for the ship's mining, so the depot pays for less than the flight took from it.
        [Fact]
        public void WhatTheDepotMadeDuringTheStay_IsNotTheShips_TheDepotPaysForAllOfIt()
        {
            LaterVisit f = LoadsLeavesAndUndocksLater((400, 510), (400, 810), g =>
                g.Visit.RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    new RouteHarvestWindow
                    {
                        WindowId = "depot-drill", StartUT = 5000, EndUT = 5100, OpenedAtRecordingStart = true,
                        BodyName = "Mun", StartTransportResources = Fuel(910), EndTransportResources = Fuel(1210),
                        PlausibleRates = new Dictionary<string, double> { ["LiquidFuel"] = 1.0 },
                    },
                });
            Assert.True(f.Bound);
            DeliversInTwoStops(f, flownFromStation: false);
            f.Tree.Recordings["run"].RouteRunManifest = Aboard(910, 910, 101u, 102u, 201u);
            f.Visit.RouteRunManifest = Aboard(910, 1210, 101u, 102u, 201u);

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(f.Tree);

            Assert.True(result.IsEligible, result.RejectDetail);
            Assert.Equal(new[] { 200.0, 200.0 }, result.Stops.Select(x => x.ResourceDeliveryManifest["LiquidFuel"]));
            Assert.Equal(400.0, result.DefaultDepotDrawManifest["LiquidFuel"], 6);
        }

        // catches: the readers of the recorded windows telling ship and station apart by the root
        // alone, which names neither when the depot was bound in a later visit.
        [Fact]
        public void ADockFlownFromTheStation_IsReadTheSameByTheAnalysisAndTheReadersOfItsWindows()
        {
            LaterVisit f = LoadsLeavesAndUndocksLater((400, 510), (400, 510));
            DeliversInTwoStops(f, flownFromStation: true);
            string flown = f.Tree.Recordings.Values.SelectMany(r => r.RouteConnectionWindows ?? new List<RouteConnectionWindow>())
                .Single(w => w.DockUT == 5300.0).WindowId;
            Assert.Equal(new[] { flown }, RouteAnalysisEngine.CollectFlippedWindowIds(f.Tree));
        }
    }
}
