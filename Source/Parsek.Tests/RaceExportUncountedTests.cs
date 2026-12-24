using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The parts that keep a flight from scoring, from the player's own recordings into what is shared
    /// (multiplayer R3E-25; design 7.12): what is read from the snapshots, the part events and the notes of
    /// changed parts, and which recordings are on the way.
    /// </summary>
    [Collection("Sequential")]
    public class RaceExportUncountedTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly RaceContentTable table = SyntheticRaceContent.Table();
        private int hashes;

        public RaceExportUncountedTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            MissionStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        /// <param name="parts"><c>name</c>, or <c>name:MODULE</c>, or <c>name[stowed]</c>; the ids count up from 1.</param>
        internal static ConfigNode Craft(params string[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            for (int i = 0; i < parts.Length; i++)
            {
                string[] stowed = parts[i].Split('[', ']'), name = stowed[0].Split(':');
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("name", name[0]);
                part.AddValue("persistentId", (i + 1).ToString(CultureInfo.InvariantCulture));
                part.AddNode("MODULE").AddValue("name", name.Length > 1 ? name[1] : "ModuleCommand");
                if (stowed.Length == 1)
                    continue;
                ConfigNode inventory = part.AddNode("MODULE");
                inventory.AddValue("name", "ModuleInventoryPart");
                ConfigNode slot = inventory.AddNode("STOREDPARTS").AddNode("STOREDPART");
                slot.AddValue("slotIndex", "0");
                slot.AddValue("partName", stowed[1]);
            }
            return vessel;
        }

        private Recording Rec(string id, double start, double end, params string[] parts)
        {
            string hash = (++hashes).ToString("x16", CultureInfo.InvariantCulture);
            return new Recording
            {
                RecordingId = id, VesselName = "Ship", ExplicitStartUT = start, ExplicitEndUT = end, MergeState = MergeState.Immutable,
                PrecHash = hash, GhostSnapshotHash = hash, GhostVisualSnapshot = Craft(parts), VesselPersistentId = 7,
            };
        }

        private static RecordingTree AddTree(params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "t1", TreeName = "Trip", RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
            {
                rec.TreeId = "t1";
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            RecordingStore.AddCommittedTreeInternal(tree);
            return tree;
        }

        private static void Join(RecordingTree tree, BranchPointType type, double ut, string parents, string children)
        {
            var point = new BranchPoint
            {
                Id = "bp" + tree.BranchPoints.Count, UT = ut, Type = type,
                ParentRecordingIds = parents.Split(' ').ToList(), ChildRecordingIds = children.Split(' ').ToList(),
            };
            tree.BranchPoints.Add(point);
            foreach (string child in point.ChildRecordingIds)
                tree.Recordings[child].ParentBranchPointId = point.Id;
        }

        private static PartEvent Move(PartEventType type, double ut, uint id, string name)
        {
            return new PartEvent { ut = ut, eventType = type, partPersistentId = id, partName = name };
        }

        private RaceExportSource Source(bool hasTable = true)
        {
            return new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree,
                () => false, hasTable ? table : null, new[] { RacePartSets.MakingHistory });
        }

        private static string[] Shared(RaceExportSource source, bool prepared = false)
        {
            while (prepared && source.Prepare()) { }
            PublicState state = source.Snapshot(null).Shared;
            Assert.Empty(state.NotReadyTrees);
            Standing standing = RaceSync.Compose(state, new StandingLook(), default(StandingGame));
            return standing.Recordings.Select(r => (r.Id + ": " + string.Join(", ", r.Uncounted.Select(m =>
                m.MarkKind + " " + m.Detail + "@" + m.UT.ToString("R", CultureInfo.InvariantCulture)))).Trim()).ToArray();
        }

        [Fact]
        public void TheSnapshot_SaysWhichPartsAreAboard_StowedOnesToo_AndAClampIsNone()
        {
            AddTree(Rec("a", 10, 20, "probeCore", "mod_engine_4294", "mod.clamp:LaunchClamp", "probeCore[mod.chip]", "liquidEngineT91[rtg]", "rotor"));
            Assert.Equal(new[] { "a: outside mod.chip@10, outside mod.engine@10, outside rotor@10" }, Shared(Source()));
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][RaceExport] uncounted parts: tree=t1 recordings=1 marked=1"));
        }

        [Fact]
        public void ARaceWithoutAContentTable_ListsNothing_AndAFlightOfCountedPartsNeither()
        {
            Recording a = Rec("a", 10, 20, "mod.engine");
            AddTree(a);
            Assert.Equal(new[] { "a:" }, Shared(Source(false)));
            a.GhostVisualSnapshot = Craft("probeCore");
            Assert.Equal(new[] { "a:" }, Shared(Source()));
        }

        /// <summary>
        /// An engineer's part is put into the snapshot of the whole recording, which every piece a later cut makes
        /// of it has (<c>ConstructionGhostShape</c>), so only the event says from when it was there.
        /// </summary>
        [Fact]
        public void AnAttachedPart_CountsFromTheAttach_AlsoWhenThePiecesOfTheRecordingShareTheSnapshot()
        {
            Recording before = Rec("a", 10, 20, "probeCore", "mod.antenna[mod.chip]"), after = Rec("b", 20, 40, "probeCore", "mod.antenna[mod.chip]");
            before.ChainId = after.ChainId = "chain";
            before.ChainIndex = 0;
            after.ChainIndex = 1;
            after.PartEvents.Add(Move(PartEventType.InventoryPartPlaced, 30, 2, "mod.antenna"));
            AddTree(before, after);
            Assert.Equal(new[] { "a:", "b: outside mod.antenna@30, outside mod.chip@30" }, Shared(Source()));

            // Taken off first, it was there from the start.
            before.PartEvents.Add(Move(PartEventType.InventoryPartRemoved, 15, 2, "mod.antenna"));
            Assert.Equal(new[] { "a: outside mod.antenna@10, outside mod.chip@10", "b: outside mod.antenna@10, outside mod.chip@10" }, Shared(Source()));
        }

        [Fact]
        public void APlacedPart_CountsByItsEventAlone_AndOneTheRecorderCouldNotNameDoesNot()
        {
            Recording a = Rec("a", 10, 40, "probeCore");
            a.PartEvents.Add(Move(PartEventType.InventoryPartPlaced, 12, 99, "unknown"));
            a.PartEvents.Add(Move(PartEventType.InventoryPartPlaced, 14, 98, null));
            a.PartEvents.Add(Move(PartEventType.InventoryPartPlaced, 25, 97, "mod_lamp"));
            a.PartEvents.Add(Move(PartEventType.InventoryPartRemoved, 26, 96, "mod.gone"));
            AddTree(a);
            Assert.Equal(new[] { "a: outside mod.lamp@25" }, Shared(Source()));
        }

        [Fact]
        public void ADock_MarksTheMergedVesselFromTheMerge_ThoughBothShipsAreOfOneCraftFile()
        {
            Recording ship = Rec("ship", 10, 80, "probeCore"), partner = Rec("partner", 5, 80, "mod.lab", "mod.booster"), docked = Rec("docked", 80, 90, "probeCore", "mod.lab");
            ship.RecordedVesselGuid = docked.RecordedVesselGuid = "0123456789abcdef0123456789abcdef";
            partner.RecordedVesselGuid = "fedcba9876543210fedcba9876543210";
            Join(AddTree(ship, partner, docked), BranchPointType.Dock, 80, "partner ship", "docked");
            Assert.Equal(new[] { "docked: outside mod.lab@80", "partner: outside mod.booster@5, outside mod.lab@5", "ship:" }, Shared(Source()));
        }

        /// <summary>A kerbal moved a part on a ship that was there before the mission: the ship came from nowhere in it.</summary>
        [Fact]
        public void AShipAKerbalTookSomethingFrom_DidNotComeFromTheKerbal_AndAPartHePlacedDid()
        {
            Recording kerbal = Rec("kerbal", 10, 40, "probeCore[mod.lamp]"), found = Rec("found", 20, 40, "rtg"), placed = Rec("placed", 30, 40, "rtg");
            RecordingTree tree = AddTree(kerbal, found, placed);
            Join(tree, BranchPointType.InventoryTransfer, 20, "kerbal", "found");
            Join(tree, BranchPointType.GroundPartPlaced, 30, "kerbal", "placed");
            Assert.Equal(new[] { "found:", "kerbal: outside mod.lamp@10", "placed: outside mod.lamp@10" }, Shared(Source()));
        }

        /// <summary>
        /// A flight flown again from a separation: the branch point names the half that was replaced, and the launch,
        /// which is kept, is the piece before it in the chain.
        /// </summary>
        [Fact]
        public void TheWayGoesThroughAReplacedRecording_ButNotToWhatWasFlownInIt()
        {
            Recording head = Rec("head", 10, 50, "mod.booster"), old = Rec("old", 50, 90, "mod.booster"), again = Rec("new", 50, 95, "probeCore");
            head.ChainId = old.ChainId = "chain";
            head.ChainIndex = 0;
            old.ChainIndex = 1;
            old.PartEvents.Add(Move(PartEventType.InventoryPartPlaced, 70, 97, "mod.lamp"));
            Join(AddTree(head, old, again), BranchPointType.Undock, 50, "old", "new");
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation> { new RecordingSupersedeRelation { RelationId = "r", OldRecordingId = "old", NewRecordingId = "new" } },
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(), LedgerTombstones = new List<LedgerTombstone>(), RewindPoints = new List<RewindPoint>(),
            });
            ParsekScenario.Instance.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            Assert.Equal(new[] { "head: outside mod.booster@10", "new: outside mod.booster@10" }, Shared(Source()));
        }

        /// <summary>A tool marks the whole mission (<see cref="FlightTools"/>), a changed part only the way of the vessels that had it.</summary>
        [Fact]
        public void AChangedPart_IsNoTool_AndAnotherTreeIs()
        {
            Recording ship = Rec("ship", 10, 50, "rtg"), left = Rec("left", 50, 60, "probeCore"), before = Rec("z", 1, 5, "probeCore");
            ship.ToolUses = new List<ToolUse>
            {
                new ToolUse { Kind = ToolKind.ContentDiffers, Detail = "tree", FirstUT = 10 },
                new ToolUse { Kind = ToolKind.ContentDiffers, Detail = "part:rtg", FirstUT = 12.5 },
            };
            Join(AddTree(ship, left, before), BranchPointType.Undock, 50, "ship", "left");
            Assert.Equal(new[] { "left: changed rtg@12.5", "ship: changed rtg@12.5", "z:" }, Shared(Source()));
            StandingMark tool = Assert.Single(Source().Snapshot(null).Shared.Recordings.Single(r => r.Id == "ship").Tools);
            Assert.Equal("ContentDiffers tree 10", tool.MarkKind + " " + tool.Detail + " " + tool.UT.ToString(CultureInfo.InvariantCulture));
        }

        [Fact]
        public void ASnapshotIsReadOnce_ForAsLongAsItsContentIsTheSame()
        {
            Recording a = Rec("a", 10, 20, "mod.engine");
            AddTree(a);
            RaceExportSource source = Source();
            Assert.Equal(new[] { "a: outside mod.engine@10" }, Shared(source, true));
            // The same name for other bytes, which no save has: what was read is not read again.
            a.GhostVisualSnapshot = Craft("mod.other");
            Assert.Equal(new[] { "a: outside mod.engine@10" }, Shared(source, true));
            Assert.Equal(new[] { "a: outside mod.engine@10" }, Shared(source));
            a.GhostSnapshotHash = "00000000000000ff";
            Assert.Equal(new[] { "a: outside mod.other@10" }, Shared(source));
        }

        [Fact]
        public void WithoutAGhostOfItsOwn_TheCraftsSnapshotIsRead()
        {
            Recording a = Rec("a", 10, 20);
            a.GhostVisualSnapshot = null;
            a.VesselSnapshot = Craft("mod.engine");
            AddTree(a);
            Assert.Equal(new[] { "a: outside mod.engine@10" }, Shared(Source()));
        }

        /// <summary>The craft's snapshot can be dropped from memory, and it is what the rivals get as the ghost.</summary>
        [Fact]
        public void ASnapshotThatIsNoLongerInMemory_IsReadFromItsFile()
        {
            string save = Path.Combine(Path.GetTempPath(), "parsek-race-stored-" + Path.GetRandomFileName());
            string rootBefore = RecordingPaths.SaveRootOverrideForTesting;
            Directory.CreateDirectory(save);
            RecordingPaths.SaveRootOverrideForTesting = save;
            try
            {
                string path = Path.Combine(save, RecordingPaths.BuildVesselSnapshotRelativePath("a"));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, SnapshotSidecarCodec.Encode(Craft("probeCore", "mod.engine")));
                Recording a = Rec("a", 10, 20);
                a.GhostVisualSnapshot = null;
                a.GhostSnapshotHash = null;
                a.GhostSnapshotMode = GhostSnapshotMode.AliasVessel;
                a.VesselSnapshotHash = SidecarContentHash.ComputeFile(path);
                AddTree(a);
                Assert.Equal(new[] { "a: outside mod.engine@10" }, Shared(Source()));
                // It cannot be read: the mission is held back, for its ghost can be shared already and shows the part.
                File.Delete(path);
                Assert.Equal(PublicPayloadJob.ReasonFileMissing, Assert.Single(Source().Snapshot(null).Shared.NotReadyTrees).Reason);
                Assert.Empty(Source(false).Snapshot(null).Shared.NotReadyTrees);
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = rootBefore;
                Directory.Delete(save, true);
            }
        }
    }
}
