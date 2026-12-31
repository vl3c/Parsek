using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Ships a base built (todo USI-KONSTRUCTION-AND-MKS): the ship's recording starts at the build and
    /// the base joins its tree as an InventoryTransfer member marked SHIPYARD. The rewind cells use one
    /// flight: built at 500, parked (its recording ends at 510), first flown at 800.
    /// </summary>
    [Collection("Sequential")]
    public class ShipyardBuildTests : IDisposable
    {
        private const uint ShipPid = 11u, BasePid = 22u;
        private const string ShipGuid = "11111111111111111111111111111111";
        private const string BaseGuid = "22222222222222222222222222222222";
        private const double BuiltUT = 500.0, ParkedUT = 510.0, FlownUT = 800.0;

        private readonly List<string> logLines = new List<string>();

        public ShipyardBuildTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ShipyardBuilds.Forget();
        }

        public void Dispose()
        {
            ShipyardBuilds.Forget();
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
        }

        private static ShipyardBuild Build(string shipGuid = ShipGuid) => new ShipyardBuild
        {
            ShipPid = ShipPid, ShipGuid = shipGuid, YardPid = BasePid, YardGuid = BaseGuid,
            YardName = "Orbital Yard", Mod = "Konstruction", UT = BuiltUT
        };

        // The parked ship's own flight, with the base as its member (what LinkShipyardOfStartedShip does).
        private static (RecordingTree tree, Recording ship, Recording yard) ParkedShip(
            double end = ParkedUT, double from = BuiltUT)
        {
            var tree = new RecordingTree { Id = "t", TreeName = "Tug", RootRecordingId = "ship" };
            var ship = Rec("ship", tree.Id, ShipPid, ShipGuid, "Tug", from, end);
            tree.AddOrReplaceRecording(ship);
            var (bp, yard) = ForeignInventoryTransfer.BuildMemberBranchData(
                ship.RecordingId, tree.Id, from, BasePid, "Orbital Yard", ship.Generation);
            bp.SplitCause = BranchPoint.ShipyardSplitCause;
            yard.RecordedVesselGuid = BaseGuid;
            yard.VesselSnapshot = new ConfigNode("VESSEL");
            yard.Points = new List<TrajectoryPoint>();
            ForeignInventoryTransfer.AttachMember(tree, ship, bp, yard, ShipyardBuilds.BuildEvent(Build(), from));
            yard.ExplicitEndUT = end;
            yard.TerminalStateValue = TerminalState.Orbiting;
            return (tree, ship, yard);
        }

        private static Recording Rec(string id, string tree, uint pid, string guid, string name, double from, double to)
            => new Recording
            {
                RecordingId = id, TreeId = tree, VesselPersistentId = pid, RecordedVesselGuid = guid,
                VesselName = name, ExplicitStartUT = from, ExplicitEndUT = to,
                TerminalStateValue = TerminalState.Orbiting,
                VesselSnapshot = new ConfigNode("VESSEL"), Points = new List<TrajectoryPoint>()
            };

        private static RecordingTree TreeOf(Recording rec)
        {
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = rec.VesselName, RootRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            return tree;
        }

        private static List<ReFlyHoldEntry> Held(double rewindUT, List<Recording> committed, params (uint, string)[] save)
            => ReFlyInvokeHold.Classify(new List<(uint, string)>(save), null, committed,
                new List<GameAction>(), null, rewindUT, out _);

        // ---- which ship a build made ----

        [Fact]
        public void ABuildIsFoundByItsShipsGuidAlone()
        {
            ShipyardBuild build = Build();
            ShipyardBuilds.Note(build);
            Assert.Same(build, ShipyardBuilds.Find(ShipGuid));
            // The same craft file built again carries the same pid: another guid is another ship.
            Assert.Null(ShipyardBuilds.Find(BaseGuid));
            Assert.Null(ShipyardBuilds.Find(null));
            Assert.Contains(logLines, l => l.Contains("[Shipyard]") && l.Contains("Ship built:")
                && l.Contains("base='Orbital Yard'") && l.Contains("ut=500.00"));
        }

        [Fact]
        public void ABuildWithoutAShipOrThatIsTheBaseItself_IsRefused()
        {
            ShipyardBuilds.Note(Build(BaseGuid));
            ShipyardBuilds.Note(Build(null));
            Assert.Null(ShipyardBuilds.Find(BaseGuid));
            Assert.False(ShipyardBuilds.AnyStartDue());
            Assert.Equal(2, logLines.FindAll(l => l.Contains("Build not noted:")).Count);
        }

        [Fact]
        public void BuiltThenFlownAfterTheGameWasClosed_TheShipStillKnowsItsBase_AndWaitsForItsFirstChange()
        {
            ShipyardBuilds.Note(Build());
            Assert.True(ShipyardBuilds.AnyStartDue());
            var save = new ConfigNode("PARSEK");
            ShipyardBuilds.SaveInto(save);
            ShipyardBuilds.Forget();

            ShipyardBuilds.LoadFrom(save, "test");
            ShipyardBuild loaded = ShipyardBuilds.Find(ShipGuid);
            Assert.Equal((BasePid, BaseGuid, BuiltUT), (loaded.YardPid, loaded.YardGuid, loaded.UT));
            Assert.False(ShipyardBuilds.AnyStartDue());
            // No flight holds ship and base (none was started, or it was thrown away): the next one links them.
            Assert.False(ParsekFlightSurfaceCapture.IsShipyardSettled(loaded, new[]
                { TreeOf(Rec("first-flight", "t2", ShipPid, ShipGuid, "Tug", FlownUT, 900.0)) }));
        }

        [Fact]
        public void OnlyAFlightWithBothShipAndBase_SettlesABuild()
        {
            var (tree, _, _) = ParkedShip();
            RecordingTree later = TreeOf(Rec("later", "t2", ShipPid, ShipGuid, "Tug", FlownUT, 900.0));
            Assert.True(ParsekFlightSurfaceCapture.IsShipyardSettled(Build(), new[] { later, tree }));
            // A second ship from the same craft file (same pid) is another build.
            Assert.False(ParsekFlightSurfaceCapture.IsShipyardSettled(
                Build("44444444444444444444444444444444"), new[] { later, tree }));

            // A kerbal of another flight took a part from the ship: that flight holds the ship, not the
            // base. A third holds the base alone. The build is still open.
            RecordingTree visit = TreeOf(Rec("kerbal", "t3", 33u, "33333333333333333333333333333333", "Bob", 600.0, 650.0));
            visit.AddOrReplaceRecording(Rec("ship-member", "t3", ShipPid, ShipGuid, "Tug", 610.0, 650.0));
            RecordingTree baseAlone = TreeOf(Rec("base", "t4", BasePid, BaseGuid, "Orbital Yard", 400.0, 450.0));
            Assert.False(ParsekFlightSurfaceCapture.IsShipyardSettled(Build(), new[] { visit, baseAlone, later }));
        }

        [Fact]
        public void FirstRecordedAt800_ARewindToBeforeTheBuildStillHoldsTheBase_WithTheRefillOf700TakenOff()
        {
            // Built at 500 with no recording, refilled by a route at 700, flown at 800 for the first time.
            var (tree, _, yard) = ParkedShip(end: 900.0, from: FlownUT);
            ReFlyHoldEntry held = Assert.Single(
                Held(300.0, new List<Recording>(tree.Recordings.Values), (BasePid, BaseGuid)));
            Assert.Equal((BasePid, FlownUT), (held.Pid, held.FirstClaimUT));
            Dictionary<uint, GhostChain> chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 300.0, supersedes: null);
            Assert.True(GhostChainWalker.ShouldGhostChainAtUT(chains[BasePid], 300.0));
            // The end form was taken at 900, so a delivery at 700 counts as inside it.
            Assert.Equal(900.0, ChainTipRouteCargo.BuildTipIdentity(yard, chains, new List<RecordingTree> { tree }).CaptureUT);
        }

        [Fact]
        public void ACraftOnItsWayToTheDockIsNoLaunch_AndTheReleasedShipIsNotIt()
        {
            ShipyardBuilds.NoteAttaching(ShipGuid);
            Assert.True(ShipyardBuilds.IsAttaching(ShipGuid));
            Assert.False(ShipyardBuilds.IsAttaching(BaseGuid));
            Assert.False(ShipyardBuilds.IsAttaching((string)null));
            ShipyardBuilds.Forget();
            Assert.False(ShipyardBuilds.IsAttaching(ShipGuid));
        }

        // ---- after a rewind ----

        [Fact]
        public void RewindToBeforeTheBuild_HoldsTheBaseFromTheRewindOn_ThoughTheShipFlewMuchLater()
        {
            var (tree, ship, yard) = ParkedShip();
            var committed = new List<Recording>(tree.Recordings.Values)
                { Rec("first-flight", "t2", ShipPid, ShipGuid, "Tug", FlownUT, 900.0) };

            // Rewind to 300: that save has the base with its materials, and no ship.
            ReFlyHoldEntry held = Assert.Single(Held(300.0, committed, (BasePid, BaseGuid)));
            Assert.Equal((BasePid, ReFlyInvokeHold.EvidenceFlies, yard.RecordingId),
                (held.Pid, held.Evidence, held.RecordingId));
            Assert.Equal(BuiltUT, held.FirstClaimUT);

            // The base comes back as its member left it: paid, at the end of the parked ship's flight.
            GhostChain chain = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 300.0, supersedes: null)[BasePid];
            Assert.Equal((yard.RecordingId, ParkedUT, false), (chain.TipRecordingId, chain.SpawnUT, chain.IsTerminated));
            Assert.NotNull(ship);
        }

        [Fact]
        public void RewindToBetweenTheBuildAndTheFirstFlight_HoldsTheShipOnly()
        {
            var (tree, _, _) = ParkedShip();
            var committed = new List<Recording>(tree.Recordings.Values)
                { Rec("first-flight", "t2", ShipPid, ShipGuid, "Tug", FlownUT, 900.0) };
            // That save has both: the ship waits for its flight at 800, the paid base stays usable.
            ReFlyHoldEntry held = Assert.Single(
                Held(600.0, committed, (BasePid, BaseGuid), (ShipPid, ShipGuid)));
            Assert.Equal((ShipPid, "first-flight"), (held.Pid, held.RecordingId));
            GhostChain chain = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 600.0, supersedes: null)[BasePid];
            Assert.False(GhostChainWalker.ShouldGhostChainAtUT(chain, 600.0));
            Assert.True(GhostChainWalker.ShouldGhostChainAtUT(chain, 300.0));
        }

        [Fact]
        public void ARefillByAVisitAfterTheBuild_IsTheOneTheBaseComesBackWith()
        {
            // A tanker's crew stocks the base at 700: the later flight's member is the chain's tip, so
            // the base comes back once, with the refill.
            var (tree, _, _) = ParkedShip();
            var visit = new RecordingTree { Id = "t3", TreeName = "Tanker", RootRecordingId = "tanker" };
            Recording tanker = Rec("tanker", visit.Id, 33u, "33333333333333333333333333333333", "Tanker", 690.0, 750.0);
            visit.AddOrReplaceRecording(tanker);
            var (bp, stocked) = ForeignInventoryTransfer.BuildMemberBranchData(
                tanker.RecordingId, visit.Id, 700.0, BasePid, "Orbital Yard", 0);
            stocked.RecordedVesselGuid = BaseGuid;
            stocked.VesselSnapshot = new ConfigNode("VESSEL");
            ForeignInventoryTransfer.AttachMember(visit, tanker, bp, stocked,
                ForeignInventoryTransfer.BuildTransferSegmentEvent(700.0, SegmentEventType.PartAdded, "kit", 0, 1, 5u));
            stocked.ExplicitEndUT = 750.0;
            stocked.TerminalStateValue = TerminalState.Orbiting;

            GhostChain chain = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree, visit }, 300.0, supersedes: null)[BasePid];
            Assert.Equal((stocked.RecordingId, 750.0), (chain.TipRecordingId, chain.SpawnUT));
        }

        [Fact]
        public void ARouteRefillWhileTheShipStillFlies_IsTakenOffTheBasesEndForm()
        {
            // The ship flies on from the build to 900; a route stocks the base at 700, inside the base's
            // own recording. After a rewind that delivery is flown again, so the end form is asked for it.
            var (tree, _, yard) = ParkedShip(end: 900.0);
            Dictionary<uint, GhostChain> chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 300.0, supersedes: null);
            ChainTipCargoIdentity tip = ChainTipRouteCargo.BuildTipIdentity(yard, chains, new List<RecordingTree> { tree });
            Assert.NotNull(tip);
            Assert.Equal(900.0, tip.CaptureUT);
            Assert.Contains(tip.Vessels, v => v.Key == BasePid && v.Value == BaseGuid);
        }

        // ---- the readers of the link ----

        [Fact]
        public void TheMark_SurvivesTheTree_AndNamesOnlyABuild()
        {
            var (tree, _, _) = ParkedShip();
            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            BranchPoint loaded = Assert.Single(RecordingTree.Load(node).BranchPoints);
            Assert.True(loaded.IsShipyardBuild);
            loaded.SplitCause = null;
            Assert.False(loaded.IsShipyardBuild);
            Assert.False(new BranchPoint { Type = BranchPointType.JointBreak,
                SplitCause = BranchPoint.ShipyardSplitCause }.IsShipyardBuild);
        }

        [Fact]
        public void TheBuildReadsAsABuild_NotAsCargo()
        {
            Assert.Equal("Built a ship", MissionCompositionBuilder.BranchEventName(
                BranchPointType.InventoryTransfer, BranchPoint.ShipyardSplitCause));
            string Label(string cause) => ProfileLabels.EventLabel(new ProfileEvent
            {
                Kind = ProfileEventKind.InventoryTransfer,
                Anchor = new ProfileAnchorInput { Kind = ProfileEventKind.InventoryTransfer, Cause = cause }
            }, "Orbital Yard", null);
            Assert.Equal("Built at base: Orbital Yard", Label(BranchPoint.ShipyardSplitCause));
            Assert.Equal("Inventory transfer", Label(null));
        }

        [Fact]
        public void TheMissionsStepOfABuild_IsTheShips_AndNamesTheBase()
        {
            var (tree, _, _) = ParkedShip();
            List<StructureStep> steps = MissionStructureListBuilder.Build(tree, MissionStructureBuilder.Build(tree));
            StructureStep step = Assert.Single(steps, s => s.Label.StartsWith("Built"));
            Assert.Equal(("Built at base (Orbital Yard)", "Tug", BuiltUT), (step.Label, step.VesselName, step.UT));
        }

        // ---- the mods, as read from Konstruction and USITools 112.0.1 and Extraplanetary Launchpads 6.99.3 ----

        private interface IDock { bool capture { get; } }
        private class PadControl
        {
            public IDock builder { get; private set; }
            internal void BuildAndLaunchCraft() { }
            public void ReleaseVessel(bool switchVessel = true) { }
        }
        private class OtherControl { public string builder => null; internal void BuildAndLaunchCraft(int pad) { } }
        private class Logistics
        {
            public static bool AnyNearbyVessels(double range, Vessel reference) => false;
        }
        private class OtherLogistics { public static bool AnyNearbyVessels(float range) => false; }

        /// <summary>
        /// Every way a built ship gets on record: flown, by Fly or Switch To (the click's own segment),
        /// boarded or docked with by a flight, also by a ship of it nobody flies, and as the vessel a
        /// kerbal takes parts from or pockets whole.
        /// </summary>
        [Theory]
        [InlineData("ParsekFlight.RecorderSession.cs", "public void StartRecording(")]
        [InlineData("ParsekFlightSwitchContinuation.cs", "internal bool BindLiveRecorderToSwitchSegment(")]
        [InlineData("ParsekFlightSplitBrancher.cs", "internal void CreateMergeBranch(")]
        [InlineData("ParsekFlightSurfaceCapture.cs", "void AdoptForeignCargoPartner(Recording")]
        [InlineData("ParsekFlightSurfaceCapture.cs", "internal void LinkShipyardsOfMemberDock(")]
        [InlineData("ParsekFlightSurfaceCapture.cs", "internal bool TryAdoptForeignConstructionPickup(")]
        public void EveryWayOnRecordAsksForTheShipsBase(string file, string method)
        {
            string code = SourceScanText.StripCommentsAndMaskLiterals(SourceScanText.ReadSourceText(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", file)));
            int at = code.IndexOf(method, StringComparison.Ordinal);
            Assert.True(at >= 0, method);
            Assert.Contains("LinkShipyardOfStartedShip(",
                SourceScanText.BraceMatchedBlock(code, code.IndexOf('{', at)));
        }

        // catches: a background recorder made without the dock callback, whose docks then ask for no base.
        [Fact]
        public void EveryBackgroundRecorderOfAFlightReportsItsDocks()
        {
            var makers = new List<string>();
            foreach (string path in Directory.GetFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"), "*.cs"))
            {
                string code = SourceScanText.ReadCode(path);
                for (int at = code.IndexOf("new BackgroundRecorder(", StringComparison.Ordinal); at >= 0;
                     at = code.IndexOf("new BackgroundRecorder(", at + 1, StringComparison.Ordinal))
                    makers.Add(code.Substring(at, code.IndexOf(';', at) - at));
            }
            Assert.Contains("MemberDockBranched = SurfaceCapture.LinkShipyardsOfMemberDock", Assert.Single(makers));
        }

        [Theory]
        [InlineData(typeof(KonstructionShipyardPatch))]
        [InlineData(typeof(LaunchpadsBuildPatch))]
        [InlineData(typeof(LaunchpadsReleasePatch))]
        [InlineData(typeof(NearbyVesselsReplayPatch))]
        public void WithoutTheModThePatchIsSkippedInSilence(Type patch)
        {
            MethodInfo prepare = patch.GetMethod("Prepare", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.Equal(false, prepare.Invoke(null, null));
            Assert.Empty(logLines);
        }

        [Fact]
        public void TheModsMethodsAreFoundByShape_AndAChangedOneIsSaid()
        {
            Assert.NotNull(ShipyardMods.Find(typeof(PadControl), ShipyardMods.PadBuildMethod, ShipyardMods.TakesNothing, "x"));
            Assert.NotNull(ShipyardMods.Builder(typeof(PadControl)));
            Assert.Null(ShipyardMods.Builder(typeof(OtherControl)));
            Assert.NotNull(ShipyardMods.Find(typeof(Logistics), ShipyardMods.NearbyMethod, NearbyVesselsReplayPatch.Known, "x"));
            Assert.Empty(logLines);

            Assert.Null(ShipyardMods.Find(typeof(OtherControl), ShipyardMods.PadBuildMethod, ShipyardMods.TakesNothing, "x"));
            Assert.Null(ShipyardMods.Find(typeof(OtherLogistics), ShipyardMods.NearbyMethod, NearbyVesselsReplayPatch.Known, "x"));
            Assert.Equal(2, logLines.FindAll(l => l.Contains("is not the known one")).Count);
        }
    }
}
