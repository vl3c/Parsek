using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using Parsek.Tests.Generators;
using Parsek.Tests.SaveRoundTrip;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a player shares, read from their own model (multiplayer R3E-02; design 4.3, 7.5): which
    /// flights are in it, what holds a mission back, and that nothing private and no change of the
    /// model comes out of it.
    /// </summary>
    [Collection("Sequential")]
    public class RaceExportSourceTests : IDisposable
    {
        private const string Hash = "00ff00ff00ff00ff";
        private static readonly string LargestCareer =
            Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek.Tests", "Fixtures", "C1Career");
        private readonly List<string> logLines = new List<string>();

        public RaceExportSourceTests()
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
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            MissionStore.ResetForTesting();
            GroupHierarchyStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            GameStateStore.ResetForTesting();
            FactCapture.ArmForLoadedSave(false, "test");
        }

        // ------------------------------------------------------------------ a small model

        private static Recording Rec(string id, double start = 10, double end = 20, string name = "Ship",
            MergeState state = MergeState.Immutable)
        {
            return new Recording
            {
                RecordingId = id, VesselName = name, ExplicitStartUT = start, ExplicitEndUT = end,
                MergeState = state, PrecHash = Hash, GhostSnapshotHash = Hash,
            };
        }

        private static RecordingTree AddTree(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = "Tree " + id, RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
            {
                rec.TreeId = id;
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            RecordingStore.AddCommittedTreeInternal(tree);
            return tree;
        }

        private static ParsekScenario Scenario(ReFlySessionMarker marker, params string[] supersededByNew)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = supersededByNew.Select(old => new RecordingSupersedeRelation
                    { RelationId = "r_" + old, OldRecordingId = old, NewRecordingId = "new" }).ToList(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = marker,
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            return scenario;
        }

        private static PublicState Snapshot(params string[] sharedFlights)
        {
            PublicStateResult result = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false).Snapshot(sharedFlights);
            Assert.Null(result.NotReadyReason);
            return result.Shared;
        }

        private static ConfigNode TreeFile(PublicTree tree)
        {
            ConfigNode file;
            string reason;
            Assert.True(RaceCfgText.TryParse(tree.Bytes, StandingCodec.MaxLines, out file, out reason), reason);
            Assert.Equal(0, file.values.Count);
            return file;
        }

        /// <summary>Of a tree file whose flights have no files yet.</summary>
        private static ConfigNode TreeNode(PublicTree tree)
        {
            ConfigNode file = TreeFile(tree);
            Assert.Equal(1, file.nodes.Count);
            return file.GetNode("RECORDING_TREE");
        }

        private static string Text(PublicTree tree)
        {
            return Encoding.UTF8.GetString(tree.Bytes);
        }

        private static string Held(PublicState state)
        {
            return string.Join(" ", state.NotReadyTrees.Select(t => t.TreeId + ":" + t.Reason));
        }

        // ------------------------------------------------------------------ which flights

        [Fact]
        public void NothingFlown()
        {
            PublicState state = Snapshot();
            Assert.Empty(state.Recordings);
            Assert.Empty(state.Trees);
            Assert.Equal(0, state.FrontierUT);
        }

        [Fact]
        public void TheFlightsThatCount_AndNoOther()
        {
            AddTree("t1", Rec("old"), Rec("new", 12, 30), Rec("open", state: MergeState.NotCommitted),
                Rec("later", 30, 41.5, "Lander", MergeState.CommittedProvisional));
            Scenario(null, "old");
            PublicState state = Snapshot();
            Assert.Equal(new[] { "later", "new" }, state.Recordings.Select(r => r.Id));
            Assert.Equal(41.5, state.FrontierUT);
            PublicRecording later = state.Recordings[0];
            Assert.Equal("t1 30 41.5 Lander " + Hash + " 2 4",
                FormattableString.Invariant($"{later.TreeId} {later.StartUT} {later.EndUT} {later.VesselName} {later.PrecHash} {later.Format} {later.Generation}"));

            PublicTree shared = Assert.Single(state.Trees);
            Assert.Equal("Tree t1", shared.Name);
            Assert.Equal(RaceHash.Name64(shared.Bytes), shared.Name64);
            Assert.Equal(RaceHash.Proof256(shared.Bytes), shared.Proof);
            RecordingTree read = RecordingTree.Load(TreeNode(shared));
            Assert.Equal(new[] { "later", "new" }, read.Recordings.Keys.OrderBy(k => k, StringComparer.Ordinal));
            // The root is not shared: the first flight that is takes its place, or the reader drops the tree.
            Assert.Equal("new", read.RootRecordingId);
        }

        /// <summary>Both dates of a milestone reached again by an earlier flight after a rewind, and no row that is out of effect.</summary>
        [Fact]
        public void TheDates_AreTheOnceEverMilestonesInEffect()
        {
            AddTree("t1", Rec("a"));
            Func<string, double, string, GameAction> reach = (id, ut, flight) => new GameAction
                { Type = GameActionType.MilestoneAchievement, ActionId = id + ut, MilestoneId = id, UT = ut, RecordingId = flight };
            GameAction later = reach("Mun/Landing", 900, "a"), withoutParsek = reach("Mun/Flyby", 15, null), gone = reach("Mun/Orbit", 700, "a");
            later.Effective = false;
            withoutParsek.TakeoverId = "takeover";
            Ledger.AddActions(new[] { later, reach("Mun/Landing", 300, "b"), withoutParsek, gone, reach("RecordsSpeed", 11, "a"),
                new GameAction { Type = GameActionType.FundsEarning, ActionId = "f", UT = 12, RecordingId = "a" } });
            ParsekScenario scenario = Scenario(null);
            scenario.LedgerTombstones.Add(new LedgerTombstone { TombstoneId = "x", ActionId = gone.ActionId });
            scenario.BumpTombstoneStateVersion();
            Assert.Equal(new[] { "Mun/Flyby 15  True", "Mun/Landing 300 b False", "Mun/Landing 900 a False" },
                Snapshot().Milestones.Select(m => m.MilestoneId + " " + m.UT + " " + m.RecordingId + " " + m.NeverShown).OrderBy(x => x, StringComparer.Ordinal));
        }

        /// <summary>
        /// A discarded flight's milestone stays in the ledger, because KSP paid it, and names no flight. The
        /// flight that was under way at that date did not reach it, so it may not prove it.
        /// </summary>
        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void AMilestoneOfADiscardedFlight_IsNotTheOneOfAFlightThatCoversIt(bool race, bool retired)
        {
            FactCapture.ArmForLoadedSave(race, "test");
            AddTree("t1", Rec("x", 10, 800));
            if (retired)
            {
                Ledger.AddAction(new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = "Mun/Landing", UT = 300, RecordingId = "y" });
                Ledger.ClearRecordingTagForRecording("y");
            }
            else
            {
                var landing = new GameStateEvent { ut = 300, eventType = GameStateEventType.MilestoneAchieved, key = "Mun/Landing",
                    detail = GameStateRecorder.BuildMilestoneDetail(1, 1, 1), recordingId = "y" };
                GameStateStore.AddEvent(ref landing);
                LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard(new HashSet<string> { "y" }, "test");
            }
            var saved = new ConfigNode();
            Ledger.Actions.Single().SerializeInto(saved);
            Assert.Equal(race ? "True" : null, saved.GetNode("GAME_ACTION").GetValue("flightGone"));
            StandingMilestone date = Assert.Single(MilestoneTable.Build(Snapshot(), new List<StandingMilestone>(), new Dictionary<string, int>(), 1).Rows);
            Assert.Equal(race ? "" : "x", date.RecordingId);
        }

        /// <summary>A kind of a newer Parsek is kept by its number, so it marks the flight there and here.</summary>
        [Fact]
        public void TheToolsOfAFlight_AreSharedByTheirNames()
        {
            Recording flown = Rec("a");
            flown.ToolUses = new List<ToolUse> { new ToolUse { Kind = ToolKind.CheatOption, Detail = "InfinitePropellant", FirstUT = 12.5 },
                new ToolUse { Kind = (ToolKind)77, Detail = "", FirstUT = 13 } };
            AddTree("t1", flown, Rec("b"));
            Assert.Equal(new[] { "a: CheatOption InfinitePropellant 12.5, 77 - 13", "b: " }, Snapshot().Recordings.Select(
                r => r.Id + ": " + string.Join(", ", r.Tools.Select(t => t.MarkKind + " " + (t.Detail ?? "-") + " " + t.UT.ToString(CultureInfo.InvariantCulture)))));
        }

        [Fact]
        public void AnOpenReFly_HoldsEverything()
        {
            AddTree("t1", Rec("a"));
            Scenario(new ReFlySessionMarker { SessionId = "s", TreeId = "t1", ActiveReFlyRecordingId = "x", OriginChildRecordingId = "a" });
            PublicStateResult result = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false).Snapshot(null);
            Assert.Null(result.Shared);
            Assert.Equal("re-fly", result.NotReadyReason);
        }

        [Fact]
        public void AFlightThatIsNotSettled_HoldsItsOwnMissionOnly()
        {
            AddTree("good", Rec("g", 1, 2));
            Recording dirty = Rec("d2", 50, 90), noHash = Rec("n"), badTime = Rec("b", 1, double.PositiveInfinity);
            dirty.FilesDirty = true;
            noHash.PrecHash = null;
            AddTree("dirty", Rec("d1"), dirty);
            AddTree("no-hash", noHash);
            AddTree("bad-time", badTime);
            AddTree("bad.id", Rec("x"));
            AddTree("bad-rec", Rec("NUL"));
            PublicState state = Snapshot();
            Assert.Equal("g", Assert.Single(state.Recordings).Id);
            Assert.Equal("good", Assert.Single(state.Trees).Id);
            Assert.Equal(2, state.FrontierUT);
            Assert.Equal("bad-rec:unsafe-id bad-time:bad-time bad.id:unsafe-id dirty:files-dirty no-hash:no-trajectory",
                string.Join(" ", Held(state).Split(' ').OrderBy(t => t, StringComparer.Ordinal)));

            // Its number not yet moved on is no reason to wait: the shared file has none.
            dirty.FilesDirty = false;
            dirty.SidecarEpochAdvancePending = true;
            Assert.Contains("d2", Snapshot().Recordings.Select(r => r.Id));
        }

        [Fact]
        public void AMissionThisBuildCannotRead_IsNamed()
        {
            var node = new ConfigNode("RECORDING_TREE");
            AddTree("later-build", Rec("a")).Save(node);
            node.SetValue("treeFormatVersion", "99");
            var scenario = new ConfigNode("SCENARIO");
            scenario.AddNode(node);
            GameScenes before = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            try
            {
                RecordingStore.ResetForTesting();
                ParsekScenario.LoadRecordingTrees(scenario, RecordingStore.CommittedRecordings);
            }
            finally
            {
                HighLogic.LoadedScene = before;
            }
            PublicState state = Snapshot();
            Assert.Empty(state.Trees);
            Assert.Equal("later-build:inert", Held(state));
        }

        /// <summary>Flown on and not merged yet: its committed flights are away and not gone.</summary>
        [Fact]
        public void AMissionThatWaitsForItsMerge_IsNamed()
        {
            AddTree("t1", Rec("a"));
            PendingTreeSlot.StashPendingTree(new RecordingTree { Id = "t2", TreeName = "Trip", RootRecordingId = "b" });
            Assert.Equal("t2:not-merged", Held(Snapshot()));
            PendingTreeSlot.PopPendingTree();
            PendingTreeSlot.StashPendingTree(new RecordingTree { Id = "t1", TreeName = "Trip", RootRecordingId = "a" });
            Assert.Empty(Snapshot().NotReadyTrees);
        }

        [Fact]
        public void BranchPoints_OnlyBetweenSharedFlights()
        {
            RecordingTree tree = AddTree("t1", Rec("a"), Rec("b"), Rec("c"), Rec("old"));
            Action<string, double, string, string> point = (id, ut, parent, child) => tree.BranchPoints.Add(new BranchPoint
            {
                Id = id, UT = ut, Type = BranchPointType.Undock, SplitCause = "private", RewindPointId = "rp",
                ParentRecordingIds = new List<string> { parent }, ChildRecordingIds = child.Split(' ').ToList(),
            });
            point("late", 15, "a", "b");
            point("hidden", 12, "a", "b old");
            point("early", 11, "a", "c");
            Scenario(null, "old");
            ConfigNode[] nodes = TreeNode(Snapshot().Trees[0]).GetNodes("BRANCH_POINT");
            Assert.Equal(new[] { "early", "late" }, nodes.Select(n => n.GetValue("id")));
            Assert.Equal("id=early ut=11 type=" + (int)BranchPointType.Undock + " parentId=a childId=c",
                string.Join(" ", nodes[0].values.Cast<ConfigNode.Value>().Select(v => v.name + "=" + v.value)));
            Assert.DoesNotContain(logLines, l => l.Contains("SaveBranchPoint"));
        }

        // ------------------------------------------------------------------ the shared files

        [Fact]
        public void AFlightWithoutALook_HoldsItsMission_AndEitherSnapshotIsOne()
        {
            Recording none = Rec("none"), alias = Rec("alias"), own = Rec("own"), vesselOnly = Rec("vessel-only");
            none.GhostSnapshotHash = null;
            alias.GhostSnapshotMode = GhostSnapshotMode.AliasVessel;
            alias.VesselSnapshotHash = vesselOnly.VesselSnapshotHash = own.VesselSnapshotHash = "aa00aa00aa00aa00";
            vesselOnly.GhostSnapshotHash = null;
            AddTree("bad", none);
            AddTree("good", alias, own, vesselOnly);
            PublicState state = Snapshot();
            Assert.Equal("bad:no-ghost", Held(state));
            Assert.Equal("alias aa00aa00aa00aa00 True|own " + Hash + " False|vessel-only aa00aa00aa00aa00 True",
                string.Join("|", state.Recordings.Select(r => r.Id + " " + r.GhostHash + " " + r.GhostFromVessel)));
        }

        /// <summary>
        /// A probe let go on the pad ends SubOrbital with a semi-major axis of 0 (lane RCI-4, 2026-12-24_0217).
        /// Its mission was never shared.
        /// </summary>
        [Theory]
        [InlineData(0, 1)]
        [InlineData(-700000, 0.5)]
        [InlineData(double.NaN, 0)]
        public void AnEndOrbitNobodyCanSolve_IsLeftOut_AndItsMissionIsShared(double sma, double ecc)
        {
            Recording ship = Rec("ship"), probe = Rec("probe");
            foreach (Recording rec in new[] { ship, probe })
            {
                rec.TerminalStateValue = TerminalState.SubOrbital;
                rec.TerminalOrbitBody = "Kerbin";
                rec.TerminalOrbitSemiMajorAxis = 700000;
                rec.TerminalOrbitInclination = 90.097;
            }
            probe.TerminalOrbitSemiMajorAxis = sma;
            probe.TerminalOrbitEccentricity = ecc;
            AddTree("t1", ship, probe);
            PublicState state = Snapshot();
            Assert.Empty(state.NotReadyTrees);
            ConfigNode[] nodes = TreeNode(state.Trees[0]).GetNodes("RECORDING");
            Assert.Equal(new[] { "ship 700000 Kerbin", "probe  " }, nodes.OrderByDescending(n => n.GetValue("recordingId"))
                .Select(n => n.GetValue("recordingId") + " " + n.GetValue("tOrbSma") + " " + n.GetValue("tOrbBody")));
            Assert.All(nodes, n => Assert.Equal(((int)TerminalState.SubOrbital).ToString(), n.GetValue("terminalState")));
            Assert.Equal("Kerbin", probe.TerminalOrbitBody);
        }

        /// <summary>
        /// A cold load works out the end orbit of a predicted crash from its last segment (lane RCI-5,
        /// 2026-12-24_0258): the same flight was shared a second time.
        /// </summary>
        [Theory]
        [InlineData(TerminalState.Destroyed, false)]
        [InlineData(TerminalState.Recovered, false)]
        [InlineData(TerminalState.Docked, false)]
        [InlineData(TerminalState.Landed, false)]
        [InlineData(TerminalState.Orbiting, true)]
        [InlineData(null, true)]
        public void TheEndOrbit_IsSharedWhereAShipMayStayInSpace(TerminalState? ending, bool isShared)
        {
            Recording ship = Rec("ship");
            ship.TerminalStateValue = ending;
            AddTree("t1", ship);
            string before = Snapshot().Trees[0].Proof;
            ship.TerminalOrbitBody = "Kerbin";
            ship.TerminalOrbitSemiMajorAxis = 700000;
            EffectiveState.ResetCachesForTesting();
            PublicTree after = Snapshot().Trees[0];
            Assert.Equal(isShared ? "Kerbin" : null, TreeNode(after).GetNode("RECORDING").GetValue("tOrbBody"));
            Assert.Equal(isShared, before != after.Proof);
        }

        /// <summary>
        /// A piece without an ending that its mission flies on, by its chain or by a child of the same vessel, leaves
        /// no ship. A load gives it an end orbit all the same (lane RCA-1, 2026-12-24_0324).
        /// </summary>
        [Theory]
        [InlineData("chain", false)]
        [InlineData("child", false)]
        [InlineData("last piece", true)]
        [InlineData("other chain", true)]
        [InlineData("debris child", true)]
        public void TheEndOrbitOfAPieceWithoutAnEnding_IsSharedOnlyWhenItIsTheLast(string mission, bool isShared)
        {
            Recording piece = Rec("piece"), other = Rec("other");
            piece.TerminalStateValue = null;
            piece.VesselPersistentId = 5;
            other.VesselPersistentId = mission == "child" ? 5u : 6u;
            piece.ChainId = "c1";
            piece.ChainIndex = 1;
            var branch = new BranchPoint { Id = "bp1", Type = BranchPointType.Breakup, UT = 100 };
            if (mission == "chain" || mission == "last piece" || mission == "other chain")
            {
                other.ChainId = mission == "other chain" ? "c2" : "c1";
                other.ChainIndex = mission == "last piece" ? 0 : 2;
            }
            else
            {
                piece.ChildBranchPointId = other.ParentBranchPointId = branch.Id;
                branch.ParentRecordingIds.Add("piece");
                branch.ChildRecordingIds.Add("other");
            }
            RecordingTree tree = AddTree("t1", piece, other);
            if (piece.ChildBranchPointId != null)
                tree.BranchPoints.Add(branch);
            piece.TerminalOrbitBody = "Kerbin";
            piece.TerminalOrbitSemiMajorAxis = 700000;
            EffectiveState.ResetCachesForTesting();
            ConfigNode node = TreeNode(Snapshot().Trees[0]).GetNodes("RECORDING").Single(n => n.GetValue("recordingId") == "piece");
            Assert.Equal(isShared ? "Kerbin" : null, node.GetValue("tOrbBody"));
        }

        /// <summary>A flight with its two files.</summary>
        private static Recording SavedFlight(string folder, string id)
        {
            Recording rec = Rec(id);
            rec.Points.Add(new TrajectoryPoint { ut = 10, altitude = 5, bodyName = "Kerbin", funds = 7 });
            TrajectorySidecarV2.Write(Path.Combine(folder, id + ".prec"), rec, 1);
            SnapshotSidecarCodec.Write(Path.Combine(folder, id + "_ghost.craft"), VesselSnapshotBuilder.ProbeShip("Ship", 7).Build());
            rec.PrecHash = SidecarContentHash.ComputeFile(Path.Combine(folder, id + ".prec"));
            rec.GhostSnapshotHash = SidecarContentHash.ComputeFile(Path.Combine(folder, id + "_ghost.craft"));
            return rec;
        }

        /// <summary>One scene of a race save: a session of its own, as the race scenario opens it.</summary>
        private static RaceSession Scene(ParsekRaceBoot boot, RaceFolder race, bool inFlight = false, bool loadedSave = false)
        {
            RaceSession session = RaceSession.Open(RaceSessionTests.Link(), race);
            boot.StartSync(session, "save", inFlight, loadedSave);
            while (session.Sync.Step()) { }
            return session;
        }

        private static Standing NewestOwn(IRaceFolder race)
        {
            OwnMirrorState mirror = OwnMirror.Scan(race, RaceSessionTests.Link().PlayerId);
            Assert.Null(mirror.ListReason);
            Assert.Equal(0, mirror.ChainBrokenAt);
            Assert.Empty(mirror.Refused);
            return mirror.Latest;
        }

        private static byte[] Shared(IRaceFolder race, string path, string proof = null)
        {
            byte[] bytes;
            string reason;
            Assert.True(race.TryRead(path, StandingCodec.MaxBytes * 4, out bytes, out reason), path + ": " + reason);
            if (proof != null)
                Assert.Equal(proof, RaceHash.Proof256(bytes));
            return bytes;
        }

        /// <summary>From the save's real files to the race's, through the host, over real folders.</summary>
        [Fact]
        public void ASave_IsSharedThroughTheHost_AndTheNextSceneKnowsWhatWasMade()
        {
            string save = Path.Combine(Path.GetTempPath(), "parsek-share-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(save, "Parsek", "Recordings");
            Directory.CreateDirectory(folder);
            RecordingPaths.SaveRootOverrideForTesting = save;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            try
            {
                AddTree("t-a", SavedFlight(folder, "a"));
                Recording gone = SavedFlight(folder, "b");
                AddTree("t-b", gone);
                File.Delete(Path.Combine(folder, "b.prec"));
                RaceFolder race = RaceFolder.ForSave(save);
                string reason;
                Assert.True(race.SafeWriteNew("race.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(
                    InMemoryRaceFolder.RaceCfg(RaceSessionTests.Link().RaceId))), out reason), reason);
                Assert.True(race.SafeWriteNew("local.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.LocalCfg())), out reason), reason);
                var boot = new ParsekRaceBoot();
                Scene(boot, race);
                Standing s = NewestOwn(race);
                Assert.Equal("a", Assert.Single(s.Recordings).Id);
                Assert.Equal("Vera", s.Look.DisplayName);
                StandingTree tree = Assert.Single(s.Trees);
                ConfigNode proofs = TreeFile(new PublicTree(tree.Id, "", Shared(race, "own/payload/trees/"
                    + RaceFileNames.Payload(tree.Id, tree.Hash, ".cfg"), tree.Proof))).GetNode("PROOFS").GetNode("P");
                Shared(race, "own/payload/" + RaceFileNames.Payload("a", s.Recordings[0].Prec, ".prec"), proofs.GetValue("prec"));
                Shared(race, "own/payload/" + RaceFileNames.Payload("a", s.Recordings[0].Ghost, "_ghost.craft"), proofs.GetValue("ghost"));

                // One host, one memory: the file that is missing is asked for again and said once.
                AddTree("t-c", SavedFlight(folder, "c"));
                Scene(boot, race);
                Assert.Equal(new[] { "a", "c" }, NewestOwn(race).Recordings.Select(r => r.Id));
                Assert.Equal(5, logLines.Count(l => l.Contains("payload derived: ")));
                Assert.Single(logLines, l => l.Contains("[WARN]") && l.Contains("rec=b"));
                string[] before = Directory.GetFiles(save, "*", SearchOption.AllDirectories);
                Scene(boot, race);
                Assert.Equal(before, Directory.GetFiles(save, "*", SearchOption.AllDirectories));
                Assert.DoesNotContain(before, p => p.EndsWith(".tmp"));

                // Until a flight has run the exchange itself it shows the board of the scene before it, of
                // the same save only.
                RaceBoard board = Scene(boot, race).Runtime.Board;
                Assert.NotNull(board);
                foreach (string entered in new[] { "save", "other" })
                {
                    RaceSession flight = RaceSession.Open(RaceSessionTests.Link(), race);
                    boot.StartSync(flight, entered, true, false);
                    Assert.Same(entered == "save" ? board : null, flight.Runtime.Board);
                }
            }
            finally
            {
                RaceGate.Clear(out _);
                RaceFreeze.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                Directory.Delete(save, true);
            }
        }

        private static ConfigNode Saved(params RecordingTree[] trees)
        {
            var node = new ConfigNode("SCENARIO");
            foreach (RecordingTree tree in trees)
                tree.Save(node.AddNode("RECORDING_TREE"));
            return node;
        }

        /// <summary>The save is loaded in a game just started.</summary>
        private static void Start(ConfigNode save)
        {
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            if (save.HasNode("GAME_STATE"))
                ParsekScenario.LoadGameStateFromNodeOrFiles(save);
            SidecarVersionResolution.BeginColdLoad(save);
            try
            {
                ParsekScenario.LoadRecordingTrees(save, RecordingStore.CommittedRecordings);
                ParsekScenario.TryRestoreActiveTreeNode(save, EarlyLoadKind.Cold, false);
            }
            finally
            {
                SidecarVersionResolution.End("test-cold-load");
            }
        }

        /// <summary>Its Space Center is entered.</summary>
        private static Standing Share(RaceFolder race, bool inFlight = false, bool loadedSave = false)
        {
            Scene(new ParsekRaceBoot(), race, inFlight, loadedSave);
            return NewestOwn(race);
        }

        private static Standing StartAndShare(ConfigNode save, RaceFolder race)
        {
            Start(save);
            return Share(race, loadedSave: true);
        }

        /// <summary>A save made while a mission is flown on: it holds the mission as it was and as it is flown.</summary>
        private static ConfigNode SavedWhileFlownOn(RecordingTree committed, RecordingTree flown)
        {
            ConfigNode save = Saved(committed, flown);
            save.GetNodes("RECORDING_TREE")[1].AddValue("isActive", "True");
            ConfigNode attempt = save.AddNode("GAME_STATE").AddNode(GameStateStore.AttemptEventsNodeName);
            attempt.AddValue(GameStateStore.AttemptTreeIdKey, committed.Id);
            attempt.AddValue(GameStateStore.AttemptArmReasonKey, "test");
            return save;
        }

        /// <summary>
        /// One older file cannot be read while such a save is loaded. The load takes that flight out of the
        /// committed copy alone, and the merge reads it again: it is never withdrawn in between.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlightLostFromTheCommittedCopyAlone_StaysShared_UntilTheMerge(bool readableAtTheMerge)
        {
            string save = Path.Combine(Path.GetTempPath(), "parsek-kept-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(save, "Parsek", "Recordings");
            Directory.CreateDirectory(folder);
            RecordingPaths.SaveRootOverrideForTesting = save;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            GameScenes scene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            try
            {
                Recording b = SavedFlight(folder, "b"), b2 = SavedFlight(folder, "b2"), b3 = SavedFlight(folder, "b3");
                // The number the file has, by which it is read outside a load.
                b2.SidecarEpoch = 1;
                RecordingTree ta = AddTree("t-a", SavedFlight(folder, "a")), tb = AddTree("t-b", b, b2);
                RaceFolder race = RaceFolder.ForSave(save);
                string reason;
                Assert.True(race.SafeWriteNew("race.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(
                    InMemoryRaceFolder.RaceCfg(RaceSessionTests.Link().RaceId))), out reason), reason);
                Assert.True(race.SafeWriteNew("local.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.LocalCfg())), out reason), reason);
                Standing first = StartAndShare(Saved(tb), race);
                Assert.Equal(new[] { "b", "b2" }, first.Recordings.Select(r => r.Id));

                var flown = new RecordingTree { Id = "t-b", TreeName = tb.TreeName, RootRecordingId = "b", ActiveRecordingId = "b3" };
                foreach (Recording rec in new[] { b, b2, b3 })
                {
                    rec.TreeId = "t-b";
                    flown.AddOrReplaceRecording(rec);
                }
                ConfigNode flownOn = SavedWhileFlownOn(tb, flown);

                // With healthy files the mission is shared as it was before it was flown on.
                Assert.Equal(1, StartAndShare(flownOn, race).Seq);
                Assert.Equal("t-b", PendingTreeSlot.PendingTree.Id);
                Assert.DoesNotContain(logLines, l => l.Contains("carried"));

                string prec = Path.Combine(folder, "b2.prec");
                byte[] good = File.ReadAllBytes(prec);
                File.WriteAllBytes(prec, new byte[] { 1, 2, 3 });
                Start(flownOn);
                Assert.Equal(new[] { "b" }, Assert.Single(RecordingStore.CommittedTrees).Recordings.Keys);
                Assert.True(PendingTreeSlot.PendingTree.Recordings["b2"].SidecarUnreadableKept);
                Assert.Equal(1, Share(race).Seq);
                Assert.Contains(logLines, l => l.EndsWith("[INFO][RaceSync] carried trees=1 reasons=not-merged"));

                // Another flight is shared meanwhile, and this mission stays in that standing as it was.
                AddTree("t-a", ta.Recordings["a"]);
                Standing second = Share(race);
                Assert.Equal(2, second.Seq);
                Assert.Equal(new[] { "a", "b", "b2" }, second.Recordings.Select(r => r.Id));
                Assert.Equal(first.Trees[0].Proof, second.Trees[1].Proof);

                if (readableAtTheMerge)
                    File.WriteAllBytes(prec, good);
                TreeCommitService.CommitPendingTree();
                RecordingStore.FlushDirtyCommittedFiles();
                EffectiveState.ResetCachesForTesting();
                Standing third = Share(race);
                Assert.Equal(3, third.Seq);
                Assert.Equal(readableAtTheMerge ? new[] { "a", "b", "b2", "b3" } : new[] { "a", "b", "b3" },
                    third.Recordings.Select(r => r.Id));
            }
            finally
            {
                HighLogic.LoadedScene = scene;
                SidecarVersionResolution.ResetForTesting();
                RaceGate.Clear(out _);
                RaceFreeze.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                Directory.Delete(save, true);
            }
        }

        /// <summary>
        /// Flight b was landed and shared after a quicksave in it. The player loads that and discards the flight: the
        /// flights and the ledger are what was loaded, and yet b is gone.
        /// </summary>
        [Fact]
        public void AFlightDiscardedInItsQuicksave_LeavesTheRace()
        {
            string save = Path.Combine(Path.GetTempPath(), "parsek-back-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(save, "Parsek", "Recordings");
            Directory.CreateDirectory(folder);
            RecordingPaths.SaveRootOverrideForTesting = save;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            GameScenes scene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            try
            {
                Recording b = SavedFlight(folder, "b");
                RecordingTree ta = AddTree("t-a", SavedFlight(folder, "a")), tb = AddTree("t-b", b);
                RaceFolder race = RaceFolder.ForSave(save);
                string reason;
                Assert.True(race.SafeWriteNew("race.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(
                    InMemoryRaceFolder.RaceCfg(RaceSessionTests.Link().RaceId))), out reason), reason);
                Assert.True(race.SafeWriteNew("local.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.LocalCfg())), out reason), reason);
                Assert.Equal(2, StartAndShare(Saved(ta, tb), race).Recordings.Count);

                var flown = new RecordingTree { Id = "t-b", TreeName = "Trip", RootRecordingId = "b", ActiveRecordingId = "b" };
                flown.AddOrReplaceRecording(b);
                ConfigNode quicksave = Saved(ta, flown);
                quicksave.GetNodes("RECORDING_TREE")[1].AddValue("isActive", "True");
                Start(quicksave);
                var boot = new ParsekRaceBoot();
                Scene(boot, race, inFlight: true, loadedSave: true);
                Assert.Equal("t-b", PendingTreeSlot.PendingTree.Id);
                Scene(boot, race);
                Assert.Equal(1, NewestOwn(race).Seq);
                ulong loaded = Source().ChangeToken();

                MergeDialog.MergeDiscard(PendingTreeSlot.PendingTree);
                Assert.False(PendingTreeSlot.HasPendingTree);
                EffectiveState.ResetCachesForTesting();
                Assert.Equal(loaded, Source().ChangeToken());
                Scene(boot, race);
                Assert.Equal(2, NewestOwn(race).Seq);
                Assert.Equal("a", Assert.Single(NewestOwn(race).Recordings).Id);
            }
            finally
            {
                HighLogic.LoadedScene = scene;
                SidecarVersionResolution.ResetForTesting();
                RaceGate.Clear(out _);
                RaceFreeze.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                Directory.Delete(save, true);
            }
        }

        /// <summary>
        /// Flight b was shared after the quicksave of another mission. The player loads that to look, and the mission
        /// ends in the way that is named, by the code that ends it in the game: b leaves the race only when he
        /// chose that end, and stays when Parsek dropped the mission because nothing had changed in it.
        /// </summary>
        [Theory]
        [InlineData("merge dialog", true)]
        [InlineData("merge dialog, after a switch", true)]
        [InlineData("merge dialog, in a Re-Fly", true)]
        [InlineData("end of a Re-Fly", true)]
        [InlineData("revert", true)]
        [InlineData("revert, idle on the pad", true)]
        [InlineData("leaves an unchanged vessel", false)]
        [InlineData("leaves an unchanged vessel of a mission", false)]
        [InlineData("leaves an unchanged mission", false)]
        [InlineData("leaves the pad", false)]
        [InlineData("leaves the pad, found at the load", false)]
        [InlineData("a new craft is rolled out", false)]
        public void OnlyAnEndThatThePlayerChose_IsPlayingOn(string end, bool chosen)
        {
            string save = Path.Combine(Path.GetTempPath(), "parsek-end-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(save, "Parsek", "Recordings");
            Directory.CreateDirectory(folder);
            RecordingPaths.SaveRootOverrideForTesting = save;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            PropertyInfo flight = typeof(ParsekFlight).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic);
            GameScenes scene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            try
            {
                RecordingTree ta = AddTree("t-a", SavedFlight(folder, "a")), tb = AddTree("t-b", SavedFlight(folder, "b"));
                RaceFolder race = RaceFolder.ForSave(save);
                string reason;
                Assert.True(race.SafeWriteNew("race.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(
                    InMemoryRaceFolder.RaceCfg(RaceSessionTests.Link().RaceId))), out reason), reason);
                Assert.True(race.SafeWriteNew("local.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.LocalCfg())), out reason), reason);
                Assert.Equal(2, StartAndShare(Saved(ta, tb), race).Recordings.Count);

                Start(Saved(ta));
                RecordingTree committed = Assert.Single(RecordingStore.CommittedTrees);
                ParsekScenario scenario = Scenario(null);
                bool isCopy = end.EndsWith("mission") || end.StartsWith("a new craft"), isSwitch = end.Contains("vessel") || end.Contains("switch");
                RecordingTree flown = isCopy ? RecordingTree.DeepClone(committed) : new RecordingTree { Id = "t-v", TreeName = "Visit", RootRecordingId = "v" };
                if (!isCopy || isSwitch)
                {
                    Recording visit = Rec("v", 30, 31);
                    visit.TreeId = flown.Id;
                    visit.LaunchSiteName = "LaunchPad";
                    visit.MaxDistanceFromLaunch = 1;
                    foreach (double ut in new[] { 30.0, 31.0 })
                        visit.Points.Add(new TrajectoryPoint { ut = ut, altitude = 5, bodyName = "Kerbin" });
                    flown.AddOrReplaceRecording(visit);
                    flown.ActiveRecordingId = "v";
                }
                else
                    flown.ActiveRecordingId = "a";
                if (isCopy)
                    CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(committed, "test");
                if (isSwitch)
                    scenario.ArmSwitchSegmentSession(new SwitchSegmentSession
                    {
                        SessionId = Guid.NewGuid(), IntentId = Guid.NewGuid(), EntryReason = SwitchSegmentEntryReason.TrackingStationFly, TreeId = flown.Id,
                        ActiveSegmentRecordingId = "v", SwitchUT = 30, PreSessionBranchPointIds = new List<string>(),
                    });
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                // The scene exit asks Unity whether it is there.
                typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(host, new IntPtr(1));
                host.dockingInProgress = new HashSet<uint>();
                host.lastBranchVesselPids = new HashSet<uint>();
                host.activeTree = flown;
                host.liveResumeSessionStartUT = 30;
                flight.SetValue(null, host);

                EffectiveState.ResetCachesForTesting();
                var boot = new ParsekRaceBoot();
                Scene(boot, race, inFlight: true, loadedSave: true);
                Assert.True(Source().HasPendingFlight());
                Assert.Equal(1, NewestOwn(race).Seq);
                ulong loaded = Source().ChangeToken();

                if (!end.StartsWith("leaves") && !end.Contains("idle") || end.Contains("found"))
                {
                    host.activeTree = null;
                    PendingTreeSlot.StashPendingTree(flown);
                }
                End(end, scenario, host);
                flight.SetValue(null, null);
                Assert.False(Source().HasPendingFlight());
                EffectiveState.ResetCachesForTesting();
                Assert.Equal(loaded, Source().ChangeToken());
                Scene(boot, race);
                Scene(boot, race);
                Assert.Equal(chosen ? "a" : "a b", string.Join(" ", NewestOwn(race).Recordings.Select(r => r.Id)));
            }
            finally
            {
                flight.SetValue(null, null);
                HighLogic.LoadedScene = scene;
                SidecarVersionResolution.ResetForTesting();
                RaceGate.Clear(out _);
                RaceFreeze.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                Directory.Delete(save, true);
            }
        }

        private static void End(string how, ParsekScenario scenario, ParsekFlight host)
        {
            const GameScenes To = GameScenes.SPACECENTER;
            switch (how)
            {
                case "merge dialog":
                case "merge dialog, after a switch":
                    MergeDialog.MergeDiscard(PendingTreeSlot.PendingTree);
                    Assert.Null(scenario.ActiveSwitchSegmentSession);
                    // Of a mission begun with the switch an empty rest stays, which the next load commits.
                    if (PendingTreeSlot.HasPendingTree)
                        Assert.True(TreeCommitService.CommitPendingTree());
                    break;
                case "merge dialog, in a Re-Fly":
                    scenario.ActiveReFlySessionMarker = new ReFlySessionMarker { SessionId = "s", TreeId = "t-v", ActiveReFlyRecordingId = "v" };
                    MergeDialog.MergeDiscard(PendingTreeSlot.PendingTree);
                    Assert.Null(scenario.ActiveReFlySessionMarker);
                    break;
                case "end of a Re-Fly":
                    scenario.ActiveReFlySessionMarker = new ReFlySessionMarker { SessionId = "s", TreeId = "t-v", ActiveReFlyRecordingId = "v" };
                    TreeDiscardService.DiscardPendingTree();
                    MergeDialog.EndDiscardedReFlySession(scenario, "s", "test");
                    break;
                case "revert":
                    PendingTreeSlot.UnstashPendingTreeOnRevert();
                    break;
                case "revert, idle on the pad":
                    Assert.True(SceneExitInterceptor.TryAutoDiscardIdleActiveTree(To, host));
                    PendingTreeSlot.UnstashPendingTreeOnRevert();
                    break;
                case "leaves an unchanged vessel":
                case "leaves an unchanged vessel of a mission":
                    Assert.True(SceneExitInterceptor.TryAutoDiscardNoOpSwitchSegment(To, host));
                    break;
                case "leaves an unchanged mission":
                    Assert.True(SceneExitInterceptor.TryAutoDiscardNoOpNoSessionCommittedResume(To, host));
                    break;
                case "leaves the pad":
                    Assert.True(SceneExitInterceptor.TryAutoDiscardIdleActiveTree(To, host));
                    break;
                case "leaves the pad, found at the load":
                    ParsekScenario.DiscardPendingTreeAndRecalculate("scene-exit idle-on-pad auto-discard");
                    break;
                case "a new craft is rolled out":
                    Assert.Equal(ParsekFlight.FreshRolloutRefusedTreeDisposition.DiscardResumedCommittedCopy,
                        ParsekFlight.DisposeFreshRolloutRefusedPendingTree("test", PendingTreeSlot.PendingTree, 7));
                    break;
                default:
                    throw new ArgumentException(how);
            }
        }

        /// <summary>
        /// Where the player's choice is counted, and in which method. One more place, above all one that an
        /// automatic discard comes through as well, has to say here why the player chose it.
        /// </summary>
        [Fact]
        public void ThePlayersDiscards_AreCountedWhereHeChooses_AndNowhereElse()
        {
            const string Call = "NoteDiscardByPlayer(";
            string root = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            var found = new List<string>();
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                int count = SourceTextCache.ReadAllText(file).Split(new[] { Call }, StringSplitOptions.None).Length - 1;
                if (count > 0)
                    found.Add(Path.GetFileName(file) + " " + count);
            }
            // The slot's own two are the method itself and the revert.
            Assert.Equal(new[] { "MergeDialog.ReFlyDiscard.cs 3", "MergeDialog.cs 1", "PendingTreeSlot.cs 2" }, found.OrderBy(f => f, StringComparer.Ordinal));
            // The Discard button beside a switch, whose action the switch runs by itself too.
            Assert.Matches(@"NoteDiscardByPlayer\(\);\s*try\s*\{\s*discardAction\.Invoke\(\);", SourceTextCache.ReadAllText(Path.Combine(root, "Rewind", "MergeDialog.cs")));
        }

        /// <summary>Wherever the copy that is flown on is held, and only while the committed one lacks a flight it keeps.</summary>
        [Theory]
        [InlineData("pending")]
        [InlineData("parked")]
        [InlineData("active")]
        public void AMissionWhoseOtherCopyKeepsAFlight_WaitsForItsMerge(string where)
        {
            PropertyInfo flight = typeof(ParsekFlight).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic);
            Recording kept = Rec("kept"), damaged = Rec("damaged");
            RecordingTree committed = AddTree("t1", Rec("a"));
            AddTree("t2", Rec("c"));
            var flown = new RecordingTree { Id = "t1", TreeName = "Trip", RootRecordingId = "a" };
            foreach (Recording rec in new[] { Rec("a"), kept, Rec("new") })
                flown.AddOrReplaceRecording(rec);
            ParsekScenario scenario = Scenario(null);
            try
            {
                if (where == "pending")
                    PendingTreeSlot.StashPendingTree(flown);
                else if (where == "parked")
                    PendingTreeSlot.PreservePendingTreeFromSaveDuringActiveRestore(flown);
                else
                {
                    var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                    host.activeTree = flown;
                    flight.SetValue(null, host);
                }
                Assert.Empty(Snapshot().NotReadyTrees);

                kept.SidecarUnreadableKept = true;
                PublicState state = Snapshot();
                Assert.Equal("t1:not-merged", Held(state));
                Assert.Null(state.NotReadyTrees[0].FlightIds);
                Assert.Equal("t2", Assert.Single(state.Trees).Id);

                // A second fault in the mission does not name the flights that are left.
                damaged.SidecarLoadFailed = true;
                committed.AddOrReplaceRecording(damaged);
                damaged.TreeId = "t1";
                RecordingStore.AddCommittedInternal(damaged);
                EffectiveState.ResetCachesForTesting();
                Assert.Equal("t1:not-merged", Held(Snapshot()));
                damaged.SidecarLoadFailed = false;

                // A save in flight takes the mark off once something was flown into the kept flight, and the
                // committed copy still lacks it: it was shared, so it is not gone.
                kept.SidecarUnreadableKept = false;
                Assert.Empty(Snapshot().NotReadyTrees);
                Assert.Empty(Snapshot("a").NotReadyTrees);
                Assert.Equal("t1:not-merged", Held(Snapshot("a", "kept")));

                // The kept flight was taken back by a rewind.
                scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = "kept" });
                scenario.BumpSupersedeStateVersion();
                EffectiveState.ResetCachesForTesting();
                Assert.Empty(Snapshot("a", "kept").NotReadyTrees);
                scenario.RecordingRewindRetirements.Clear();
                scenario.BumpSupersedeStateVersion();
                EffectiveState.ResetCachesForTesting();
                Assert.Equal("t1:not-merged", Held(Snapshot("a", "kept")));
                kept.SidecarUnreadableKept = true;

                // Another mission's copy says nothing of this one.
                flown.Id = "t3";
                Assert.Equal("t3:not-merged", Held(Snapshot()));
                flown.Id = "t1";
                committed.AddOrReplaceRecording(Rec("kept"));
                Assert.Empty(Snapshot().NotReadyTrees);
            }
            finally
            {
                flight.SetValue(null, null);
            }
        }

        /// <summary>
        /// A trajectory file that is locked, damaged or missing while the save is loaded (multiplayer R3E-27),
        /// from the load through the host to the race's files.
        /// </summary>
        [Fact]
        public void AFlightWhoseFileCannotBeRead_StaysShared_UntilItIsDiscarded()
        {
            string save = Path.Combine(Path.GetTempPath(), "parsek-carry-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(save, "Parsek", "Recordings");
            Directory.CreateDirectory(folder);
            RecordingPaths.SaveRootOverrideForTesting = save;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            GameScenes scene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            try
            {
                RecordingTree ta = AddTree("t-a", SavedFlight(folder, "a")), tb = AddTree("t-b", SavedFlight(folder, "b")),
                    tc = AddTree("t-c", SavedFlight(folder, "c"));
                RaceFolder race = RaceFolder.ForSave(save);
                string reason;
                Assert.True(race.SafeWriteNew("race.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(
                    InMemoryRaceFolder.RaceCfg(RaceSessionTests.Link().RaceId))), out reason), reason);
                Assert.True(race.SafeWriteNew("local.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.LocalCfg())), out reason), reason);
                Standing first = StartAndShare(Saved(ta, tb), race);
                Assert.Equal(new[] { "a", "b" }, first.Recordings.Select(r => r.Id));
                string digest = StandingCodec.Digest(first), bRow = first.Recordings[1].Prec + first.Trees[1].Proof;

                // Another program holds it: nothing new is shared, at this start and the next.
                string prec = Path.Combine(folder, "b.prec");
                byte[] good = File.ReadAllBytes(prec);
                for (int start = 0; start < 2; start++)
                {
                    logLines.Clear();
                    Standing locked;
                    using (new FileStream(prec, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        locked = StartAndShare(Saved(ta, tb), race);
                    Assert.Equal("t-b", Assert.Single(InertRecordingTrees.Entries).TreeId);
                    Assert.Equal(1, locked.Seq);
                    Assert.Contains(logLines, l => l.EndsWith("[INFO][RaceSync] carried trees=1 reasons=inert"));
                    Assert.Contains(logLines, l => l.Contains("[RaceSync] nothing new: digest=" + digest));
                }

                // Damaged for good: the other flight is shared, and this one as it was.
                File.WriteAllBytes(prec, good.Take(good.Length / 2).ToArray());
                Standing second = StartAndShare(Saved(ta, tb, tc), race);
                Assert.Equal(2, second.Seq);
                Assert.Equal(new[] { "a", "b", "c" }, second.Recordings.Select(r => r.Id));
                Assert.Equal(bRow, second.Recordings[1].Prec + second.Trees[1].Proof);
                Assert.Equal("Ship", second.VesselNames["b"]);

                // Not there at all: the load keeps the mission, with an empty flight.
                logLines.Clear();
                File.Delete(prec);
                Assert.Equal(2, StartAndShare(Saved(ta, tb, tc), race).Seq);
                Assert.Empty(InertRecordingTrees.Entries);
                Assert.Contains(logLines, l => l.EndsWith("carried trees=1 reasons=no-trajectory"));

                logLines.Clear();
                File.WriteAllBytes(prec, good);
                Assert.Equal(2, StartAndShare(Saved(ta, tb, tc), race).Seq);
                Assert.DoesNotContain(logLines, l => l.Contains("carried"));

                File.WriteAllBytes(prec, new byte[good.Length]);
                Assert.Equal(2, StartAndShare(Saved(ta, tc), race).Seq); // an older save is looked at
                Standing third = StartAndShare(Saved(ta, tc, AddTree("t-d", SavedFlight(folder, "d"))), race);
                Assert.Equal(3, third.Seq);
                Assert.Equal(new[] { "a", "c", "d" }, third.Recordings.Select(r => r.Id));
            }
            finally
            {
                HighLogic.LoadedScene = scene;
                SidecarVersionResolution.ResetForTesting();
                RaceGate.Clear(out _);
                RaceFreeze.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                Directory.Delete(save, true);
            }
        }

        /// <summary>What a held mission says of its flights: only those that are still the player's.</summary>
        [Fact]
        public void AHeldMission_NamesTheFlightsThatAreLeft()
        {
            Func<PublicState, string> ids = s => string.Join(" ", Assert.Single(s.NotReadyTrees).FlightIds ?? new[] { "unknown" });
            Recording dirty = Rec("a");
            dirty.FilesDirty = true;
            RecordingTree tree = AddTree("t1", dirty, Rec("old"), Rec("retired"), Rec("new"), Rec("open", state: MergeState.NotCommitted));
            ParsekScenario scenario = Scenario(null, "old");
            scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = "retired" });
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            Assert.Equal("a new", ids(Snapshot()));

            // Set aside at the load, its flights are known by their ids alone.
            var node = Saved(tree);
            node.GetNode("RECORDING_TREE").SetValue("treeFormatVersion", "99");
            GameScenes before = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            try
            {
                RecordingStore.ResetForTesting();
                ParsekScenario.LoadRecordingTrees(node, RecordingStore.CommittedRecordings);
            }
            finally
            {
                HighLogic.LoadedScene = before;
            }
            EffectiveState.ResetCachesForTesting();
            Assert.Equal("a new open", ids(Snapshot()));
            ParsekScenario.ResetInstanceForTesting();
            Assert.Equal("a new old open retired", string.Join(" ", ids(Snapshot()).Split(' ').OrderBy(i => i, StringComparer.Ordinal)));

            RecordingStore.ResetForTesting();
            PendingTreeSlot.StashPendingTree(new RecordingTree { Id = "t1", TreeName = "Trip", RootRecordingId = "a" });
            Assert.Equal("unknown", ids(Snapshot()));
        }

        /// <summary>
        /// From the save to another player's sync program, through the host and the real transport. No
        /// folder that is not named, or that is not there, is ever made.
        /// </summary>
        [Fact]
        public void ASave_GoesOutToTheSharedFolder_ThroughTheHost()
        {
            string top = Path.Combine(Path.GetTempPath(), "parsek-out-" + Guid.NewGuid().ToString("N"));
            string save = Path.Combine(top, "save"), shared = Path.Combine(top, "shared");
            string folder = Path.Combine(save, "Parsek", "Recordings");
            Directory.CreateDirectory(folder);
            RecordingPaths.SaveRootOverrideForTesting = save;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            try
            {
                string me = RaceSessionTests.Link().PlayerId, reason;
                AddTree("t-a", SavedFlight(folder, "a"));
                RaceFolder race = RaceFolder.ForSave(save);
                byte[] raceFile = Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.RaceCfg(RaceSessionTests.Link().RaceId)));
                Action<string> joins = path => Assert.True(race.Replace("local.cfg",
                    Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.LocalCfg(sharedFolder: path))), out reason), reason);
                Assert.True(race.SafeWriteNew("race.cfg", raceFile, out reason), reason);
                var boot = new ParsekRaceBoot();
                joins(null);
                Scene(boot, race);
                Assert.Equal(1, NewestOwn(race).Seq);
                Assert.DoesNotContain(logLines, l => l.Contains("shared folder:"));

                joins(shared);
                Scene(boot, race);
                Assert.False(Directory.Exists(shared));
                Assert.Single(logLines, l => l.Contains("[WARN][RaceSync] shared folder: state=Offline reason=offline left=1"));

                Directory.CreateDirectory(shared);
                File.WriteAllBytes(Path.Combine(shared, "race.cfg"), raceFile);
                Directory.CreateDirectory(Path.Combine(shared, "players", me));
                File.WriteAllText(Path.Combine(shared, "players", me, "player.cfg"), "x");
                Scene(boot, race);
                Assert.Contains(logLines, l => l.Contains("[RaceSync] shared folder: state=UpToDate left=0"));
                string own = Path.Combine(save, "Parsek", "Race", "own"), theirs = Path.Combine(shared, "players", me);
                Func<string, string[]> under = root => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                    .Select(p => p.Substring(root.Length + 1).Replace('\\', '/')).Where(p => p.Contains("/")).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                Assert.Equal(4, under(own).Length);
                Assert.Equal(under(own), under(theirs));
                Assert.All(under(own), p => Assert.Equal(File.ReadAllBytes(Path.Combine(own, p)), File.ReadAllBytes(Path.Combine(theirs, p))));

                // An older save, looked at: its withdrawal stays here.
                RecordingStore.ResetForTesting();
                logLines.Clear();
                Scene(boot, race, loadedSave: true);
                Assert.Contains(logLines, l => l.Contains("shared folder: state=Held reason=withdrawal"));
                Assert.Equal(4, under(theirs).Length);
            }
            finally
            {
                RaceGate.Clear(out _);
                RaceFreeze.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                Directory.Delete(top, true);
            }
        }

        /// <summary>The next scene may be a flight, and the player may pull the drive out.</summary>
        [Fact]
        public void TheHost_StopsTheExchange_BeforeItLeavesAScene()
        {
            // Stock destroys the scenario modules in a handler of the same event, and the newest handler runs
            // first: one that is added once the module is there is always in time.
            string scenario = SourceTextCache.ReadAllText(Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Controllers", "ParsekRaceScenario.cs"));
            int start = scenario.IndexOf("public void Start()", StringComparison.Ordinal);
            int added = scenario.IndexOf("GameEvents.onGameSceneLoadRequested.Add(EndSync);", StringComparison.Ordinal);
            Assert.True(start > 0);
            Assert.InRange(added, start, scenario.IndexOf("private void EndSync(", StringComparison.Ordinal));
        }

        [Fact]
        public void ThePass_NamesEveryFile_Once_AndTriesAFailedOneAgain()
        {
            string save = Path.Combine(Path.GetTempPath(), "parsek-pass-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(save, "Parsek", "Recordings");
            Directory.CreateDirectory(folder);
            RecordingPaths.SaveRootOverrideForTesting = save;
            try
            {
                AddTree("t-a", SavedFlight(folder, "a"));
                AddTree("t-b", SavedFlight(folder, "b"));
                string hidden = Path.Combine(folder, "b_ghost.craft");
                File.Move(hidden, hidden + ".away");

                var index = new OwnMirrorIndex();
                var source = new RaceExportSource(index, PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false);
                Assert.All(source.Snapshot(null).Shared.Recordings, r => Assert.Null(r.PrecName ?? r.GhostName));
                Assert.All(source.Snapshot(null).Shared.Trees, t => Assert.DoesNotContain("PROOFS", Text(t)));
                var files = new List<string>();
                string full = null;
                Func<PublicFile, string> keep = file =>
                {
                    Assert.Equal(RaceHash.Name64(file.Bytes), file.Hash);
                    files.Add(RaceFileNames.Payload(file.Id, file.Hash, file.Suffix));
                    if (full == null)
                        index.Add(files.Last(), RaceHash.Proof256(file.Bytes), file.From);
                    return full;
                };
                Func<int> derive = () =>
                {
                    files.Clear();
                    Func<bool> step = source.Derive(source.Snapshot(null).Shared, keep);
                    int steps = 0;
                    while (step())
                        steps++;
                    Assert.False(step());
                    return steps;
                };
                int first = derive();
                Assert.True(first > 20, first + " steps");
                PublicState state = source.Snapshot(null).Shared;
                PublicRecording a = Assert.Single(state.Recordings);
                Assert.Equal("t-b:file-missing", Held(state));
                Assert.False(state.NotReadyTrees[0].CanPass);
                Assert.Equal("b", Assert.Single(state.NotReadyTrees[0].Recordings).Id);
                Assert.Equal(3, files.Count);
                Assert.Equal(new[] { "a." + a.PrecName + ".prec", "a." + a.GhostName + "_ghost.craft" }, files.Take(2));
                Assert.Single(logLines, l => l.Contains("[INFO][RaceExport] payloads derived: files=3 failed=1 "));
                Assert.All(files, f => { RaceFileName parsed; string why; Assert.True(RaceFileNames.TryParse(f, out parsed, out why), f); });

                // The tree file proves both files, for a rival who has no other proof of them.
                PublicTree tree = Assert.Single(state.Trees);
                ConfigNode proof = Assert.Single(TreeFile(tree).GetNode("PROOFS").GetNodes("P"));
                string hash, prec, ghost;
                Assert.True(index.TryFind("a", "Prec:" + a.PrecHash, out hash, out prec));
                Assert.True(index.TryFind("a", "Ghost:" + a.GhostHash, out hash, out ghost));
                Assert.Equal("a " + prec + " " + ghost, proof.GetValue("id") + " " + proof.GetValue("prec") + " " + proof.GetValue("ghost"));

                // Said once, and not tried again until asked to.
                Assert.Equal(0, derive());
                source.RetryFailed();
                Assert.Empty(source.Snapshot(null).Shared.NotReadyTrees);
                derive();
                Assert.Empty(files);
                Assert.Equal("t-b:file-missing", Held(source.Snapshot(null).Shared));
                Assert.Single(logLines, l => l.Contains("[WARN]") && l.Contains("rec=b") && l.Contains("reason=file-missing"));
                Assert.Single(logLines, l => l.Contains("[VERBOSE]") && l.Contains("reason=file-missing") && l.EndsWith(" again"));

                // There now, but it cannot be kept: the flight has no name, and that can pass too.
                File.Move(hidden + ".away", hidden);
                source.RetryFailed();
                full = "write:io:IOException";
                derive();
                Assert.Equal("b", Assert.Single(files).Substring(0, 1));
                Assert.Equal("t-b:write:io:IOException", Held(source.Snapshot(null).Shared));
                Assert.True(source.Snapshot(null).Shared.NotReadyTrees[0].CanPass);
                full = null;
                source.RetryFailed();
                derive();
                state = source.Snapshot(null).Shared;
                Assert.Empty(state.NotReadyTrees);
                Assert.Equal(2, state.Recordings.Count(r => r.PrecName != null && r.GhostName != null));
                Assert.Equal(0, derive());

                // Saved again with nothing new flown: other bytes at home, the same file and tree outside.
                Recording again = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "a");
                TrajectorySidecarV2.Write(Path.Combine(folder, "a.prec"), again, 2);
                again.PrecHash = SidecarContentHash.ComputeFile(Path.Combine(folder, "a.prec"));
                derive();
                PublicState saved = source.Snapshot(null).Shared;
                Assert.Equal(a.PrecName, saved.Recordings[0].PrecName);
                Assert.NotEqual(a.PrecHash, saved.Recordings[0].PrecHash);
                Assert.Equal(state.Trees.Select(t => t.Proof), saved.Trees.Select(t => t.Proof));

                // A file that is read and not understood stays so: the same bytes are not tried twice.
                File.WriteAllBytes(Path.Combine(folder, "a.prec"), new byte[] { 1, 2, 3 });
                again.PrecHash = SidecarContentHash.ComputeFile(Path.Combine(folder, "a.prec"));
                derive();
                source.RetryFailed();
                Assert.Equal(0, derive());
                Assert.Equal("t-a:trajectory-unreadable", Held(source.Snapshot(null).Shared));
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
                Directory.Delete(save, true);
            }
        }

        // ------------------------------------------------------------------ names

        [Fact]
        public void AKerbalsName_IsNeverShared()
        {
            Recording walk = Rec("walk", name: "Bill Kerman"), ship = Rec("ship"), capsule = Rec("capsule", name: "Bob Kerman");
            walk.EvaCrewName = "Bill Kerman";
            ship.CrewEndStates = new Dictionary<string, KerbalEndState> { { "Bob Kerman", KerbalEndState.Aboard } };
            ship.RecoveredCrewNames = new List<string> { "Val Kerman" };
            RecordingTree tree = AddTree("t1", ship, walk, capsule);
            tree.TreeName = "Val Kerman";
            PublicState state = Snapshot();
            Assert.Equal(new[] { "Kerbal on EVA", "Ship", "Kerbal on EVA" }, state.Recordings.Select(r => r.VesselName));
            Assert.Equal("Kerbal on EVA", state.Trees[0].Name);
            Assert.DoesNotContain("Kerman", Text(state.Trees[0]));
        }

        private static ConfigNode Walk(string kerbal)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", kerbal);
            snapshot.AddValue("type", "EVA");
            ConfigNode part = snapshot.AddNode("PART");
            part.AddValue("name", "kerbalEVA");
            part.AddValue("crew", kerbal);
            return snapshot;
        }

        /// <summary>A kerbal who left a ship that was not recorded: only the snapshot says it is one.</summary>
        private static RecordingTree CommitWalk(string id, string kerbal, double start)
        {
            Recording rec = Rec("walk-" + id, start, start + 5, kerbal);
            rec.GhostVisualSnapshot = Walk(kerbal);
            rec.VesselSnapshot = Walk(kerbal);
            var tree = new RecordingTree { Id = id, TreeName = kerbal, RootRecordingId = rec.RecordingId };
            rec.TreeId = id;
            tree.AddOrReplaceRecording(rec);
            KerbalsModule.PopulateCrewEndStates(rec, tree);
            RecordingGroupStore.AutoGroupTreeRecordings(tree, RecordingStore.CommittedRecordings.ToList());
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeInternal(tree);
            MissionStore.EnsureDefaultForCommittedTree(tree, "test");
            return tree;
        }

        private static string AllNames(PublicState state)
        {
            return string.Join("|", state.Trees.Select(t => t.Name).Concat(state.Recordings.Select(r => r.VesselName))
                .Concat(state.Trees.Select(Text)));
        }

        [Fact]
        public void TheSecondWalkOfAKerbal_KeepsItsNumberButNotTheName()
        {
            CommitWalk("t1", "Jebediah Kerman", 10);
            CommitWalk("t2", "Jebediah Kerman", 30);
            PublicState state = Snapshot();
            Assert.Equal(new[] { "Kerbal on EVA", "Kerbal on EVA #2" }, state.Trees.Select(t => t.Name).OrderBy(n => n));
            Assert.All(state.Recordings, r => Assert.Equal("Kerbal on EVA", r.VesselName));
            Assert.DoesNotContain("Jebediah", AllNames(state));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStandInOnAWalk_IsNotNamed(bool snapshotsInMemory)
        {
            CrewReservationManager.SetReplacement("Jebediah Kerman", "Leia Kerman");
            try
            {
                Recording rec = CommitWalk("t1", "Leia Kerman", 10).Recordings["walk-t1"];
                if (snapshotsInMemory)
                    CrewReservationManager.ResetReplacementsForTesting();
                else
                {
                    rec.GhostVisualSnapshot = rec.VesselSnapshot = null;
                    rec.StartSituation = "EVA";
                }
                Assert.DoesNotContain("Kerman", AllNames(Snapshot()));
            }
            finally
            {
                CrewReservationManager.ResetReplacementsForTesting();
            }
        }

        [Fact]
        public void AVesselOrMissionNamedAfterSomebodySeatedInIt_IsNotNamed_AlsoWhenThatFlightIsNotShared()
        {
            Recording old = Rec("old"), rover = Rec("rover", name: "Leia Kerman");
            old.GhostVisualSnapshot = Walk("Leia Kerman");
            old.GhostVisualSnapshot.SetValue("type", "Rover");
            RecordingTree tree = AddTree("t1", old, rover);
            tree.TreeName = "Leia Kerman #2 #a1b2c3";
            Scenario(null, "old");
            PublicState state = Snapshot();
            Assert.Equal("Kerbal on EVA", Assert.Single(state.Recordings).VesselName);
            Assert.Equal("Kerbal on EVA #2 #a1b2c3", state.Trees[0].Name);
            Assert.DoesNotContain("Kerman", AllNames(state));
        }

        /// <summary>
        /// Stock's texts as RecoverAsset asks for them. In Portuguese and Russian every word carries a mark,
        /// which only a format with arguments takes off. The grammar is stock's own library; this one only
        /// answers a name that is marked as stock marks one.
        /// </summary>
        private static string StockText(string rescueShip, string mark, string tag, string[] arguments)
        {
            if (tag == "#autoLOC_6100052")
            {
                Assert.Matches(@"^\S+\^[MF]$", arguments[0]);
                return string.Format(rescueShip, arguments[0].Split('^')[0], arguments[1].Split('^')[0]);
            }
            return tag == "#autoLOC_6100040" ? "Shipwreck" + mark : tag == "#autoLOC_6100045" ? "Derelict" + mark : tag;
        }

        [Theory]
        [InlineData("{0}'s {1}", "{0} Debris", "")]
        [InlineData("{1} de {0}", "D\u00e9bris de {0}", "")]
        [InlineData("{1} de {0}", "Destro\u00e7os da {0}", "^pf")]
        [InlineData("{1} {0}", "\u041e\u0431\u043b\u043e\u043c\u043a\u0438 {0}", "^M")]
        public void ARescuedKerbalsShip_IsSharedWithoutTheKerbal_AndAPlayersOwnNameStays(
            string rescueShip, string debris, string mark)
        {
            Func<string, string, string> ship = (who, word) => string.Format(rescueShip, who, word);
            Recording pod = Rec("pod", name: ship("Rayvan", "Shipwreck")),
                part = Rec("part", name: string.Format(debris, ship("Rayvan", "Derelict"))),
                own = Rec("own", name: "Rayvan's Hope");
            pod.GhostVisualSnapshot = Walk("Rayvan Kerman");
            pod.GhostVisualSnapshot.SetValue("type", "Ship");
            // A name that is the start of the other's must not take its place.
            own.GhostVisualSnapshot = Walk("Ray Kerman");
            own.GhostVisualSnapshot.SetValue("type", "Ship");
            AddTree("t1", pod, part, own).TreeName = pod.VesselName + " #2";
            PublicState state = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false) { Localize = (tag, args) => StockText(rescueShip, mark, tag, args) }
                .Snapshot(null).Shared;
            Func<string, string> nameOf = id => state.Recordings.Single(r => r.Id == id).VesselName;
            Assert.Equal(ship("Kerbal", "Shipwreck"), nameOf("pod"));
            Assert.Equal(string.Format(debris, ship("Kerbal", "Derelict")), nameOf("part"));
            Assert.Equal("Rayvan's Hope", nameOf("own"));
            Assert.Equal(ship("Kerbal", "Shipwreck") + " #2", state.Trees[0].Name);
        }

        [Fact]
        public void AShipsOwnName_KeepsItsNumber()
        {
            AddTree("t1", Rec("a", name: "Kerbal X #2")).TreeName = "Kerbal X #3";
            PublicState state = Snapshot();
            Assert.Equal("Kerbal X #2", state.Recordings[0].VesselName);
            Assert.Equal("Kerbal X #3", state.Trees[0].Name);
        }

        [Fact]
        public void AFlightWhoseFilesCouldNotBeRead_HoldsItsMissionBack()
        {
            Recording rec = Rec("a");
            AddTree("t1", rec);
            RecordingSidecarStore.MarkSidecarLoadFailure(rec, "trajectory-missing");
            PublicState state = Snapshot();
            Assert.Empty(state.Recordings);
            Assert.Equal(RaceExportSource.ReasonNoTrajectory, Assert.Single(state.NotReadyTrees).Reason);
        }

        [Fact]
        public void ANameNoCfgCanHold_IsMadeFit_AndTheRecordedNameStaysInTheTree()
        {
            Recording rec = Rec("a", name: "Ship {1} // \u00e9");
            AddTree("t1", rec);
            rec.SetDisplayVesselName("Renamed");
            PublicState state = Snapshot();
            Assert.Equal("Renamed", state.Recordings[0].VesselName);
            Assert.Equal("Ship _1_ __ \u00e9", TreeNode(state.Trees[0]).GetNode("RECORDING").GetValue("vesselName"));
        }

        // ------------------------------------------------------------------ nothing private

        /// <summary>
        /// Every key and node a tree file may hold. A new one is a decision (design 4.3): written
        /// here a second time on purpose, so that naming it in the exporter alone is not enough.
        /// </summary>
        private static readonly Dictionary<string, string[]> MayBeShared = new Dictionary<string, string[]>
        {
            { "RECORDING_TREE", "id treeName rootRecordingId treeFormatVersion recordingSchemaGeneration RECORDING BRANCH_POINT".Split(' ') },
            { "RECORDING", ("recordingId vesselName treeId explicitStartUT explicitEndUT terminalState terminalPredicted quietEnd "
                + "endpointPhase endpointBodyName tOrbInc tOrbEcc tOrbSma tOrbLan tOrbArgPe tOrbMna tOrbEpoch tOrbBody "
                + "terrainHeightAtEnd recordingFormatVersion recordingSchemaGeneration chainId chainIndex chainBranch isDebris "
                + "parentAnchorRecordingId recordedVesselGuid splitRuleVersion parentBranchPointId childBranchPointId vesselPersistentId "
                + "switchSegmentSessionId TERMINAL_POSITION SURFACE_POSITION").Split(' ') },
            { "BRANCH_POINT", "id ut type parentId childId".Split(' ') },
            { "TERMINAL_POSITION", "body lat lon alt rotX rotY rotZ rotW rotationRecorded situation".Split(' ') },
            { "SURFACE_POSITION", "body lat lon alt rotX rotY rotZ rotW rotationRecorded situation".Split(' ') },
        };

        /// <summary>What the save's own writer gives a recording and the exporter cuts. A key in neither list reds.</summary>
        private const string KeptPrivate =
            "treeOrder terminalRemnantSurvives stockHeldUT mergedAwayUT "
            + "ghostSnapshotMode sidecarEpoch precHash vesselHash ghostHash "
            + "loopPlayback loopIntervalSeconds loopTimeUnit loopStartUT loopEndUT loopAnchorPid loopAnchorBodyName "
            + "playbackEnabled hidden parentRecordingId evaCrewName segmentPhase segmentBodyName "
            + "segmentRole splitPending splitCommitEnd startBodyName startBiome startSituation endBiome "
            + "launchSiteName preLaunchFunds preLaunchScience preLaunchRep rewindSave rewindResFunds rewindResSci "
            + "rewindResRep spawnedPid spawnDeathCount terminalSpawnSupersededBy spawnedDebrisGone "
            + "terminalSpawnCannotSpawnSafely terminalSpawnSafetyReasonCode vesselDestroyed vesselSituation "
            + "spawnSuppressedByRewind spawnSuppressedByRewindReason spawnSuppressedByRewindUT lastResIdx "
            + "pointCount autoAssignedStandaloneGroup folderMergeHold settingsHold maxDist generation "
            + "crewEndStatesResolved crewDeathRespawn crewDeathRespawnSec startInvSlots endInvSlots dockTargetPid "
            + "transferTargetPid transferKind runManifestVoided creatingSessionId provisionalForRpId "
            + "RECOVERED_CREW GROUND_SCIENCE_CLUSTER CONTROLLER CREW_END_STATES CREW_SEATS CREW_TAKEN_OUT FLIGHT_NOTES "
            + "RESOURCE_MANIFEST INVENTORY_MANIFEST CREW_MANIFEST ROUTE_ORIGIN_PROOF ROUTE_RUN_MANIFEST "
            + "ROUTE_HARVEST_WINDOWS ROUTE_CONNECTION_WINDOWS DELTAV SCIENCE_DATA FOREIGN_ANCHOR PRE_REFLY_ANCHOR "
            + "TOOL_USE groundScanEnd explodedEnd undockedHalf";

        private static void AssertOnlyShared(ConfigNode node)
        {
            foreach (string name in node.values.Cast<ConfigNode.Value>().Select(v => v.name).Concat(node.nodes.Cast<ConfigNode>().Select(n => n.name)))
                Assert.True(MayBeShared[node.name].Contains(name), node.name + "/" + name + " must not be shared");
            foreach (ConfigNode child in node.nodes)
                AssertOnlyShared(child);
        }

        [Theory]
        [InlineData(TerminalState.SubOrbital)]
        [InlineData(TerminalState.Destroyed)]
        public void OfAFullyFilledRecording_OnlyTheSharedKeysComeOut(TerminalState ending)
        {
            var rt = new FieldRoundTrip(RecordingMetadataSpecs.All());
            Recording rec = rt.Build<Recording>();
            rec.RecordingId = "full";
            rec.TreeId = "t1";
            rec.FilesDirty = false;
            rec.SidecarLoadFailed = false;
            rec.MergeState = MergeState.Immutable;
            rec.SupersedeTargetId = null;
            // An orbit there is and a ship that may stay in it, or the file names none.
            rec.TerminalStateValue = ending;
            bool crashed = ending == TerminalState.Destroyed;
            rec.TerminalOrbitEccentricity = 0.25;
            rec.TerminalOrbitSemiMajorAxis = 700123.5;
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);
            string[] written = node.values.Cast<ConfigNode.Value>().Select(v => v.name)
                .Concat(node.nodes.Cast<ConfigNode>().Select(n => n.name)).Distinct().ToArray();
            string[] undecided = written.Except(MayBeShared["RECORDING"]).Except(KeptPrivate.Split(' ')).ToArray();
            Assert.True(undecided.Length == 0,
                "the save writes keys nobody decided to share or keep private: " + string.Join(" ", undecided));
            Assert.Empty(MayBeShared["RECORDING"].Except(written));

            AddTree("t1", rec);
            PublicTree shared = Assert.Single(Snapshot().Trees);
            AssertOnlyShared(TreeNode(shared));
            // A filled text is "v<number>_<field>", so a private one that got out names itself.
            string[] fields = System.Text.RegularExpressions.Regex.Matches(Text(shared), @"v\d+_(\w+)")
                .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().OrderBy(f => f, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "ChainId", "ChildBranchPointId", "EndpointBodyName", "ParentAnchorRecordingId",
                "ParentBranchPointId", "RecordedVesselGuid", "SwitchSegmentSessionId", "TerminalOrbitBody", "body" }.Where(f => !crashed || f != "TerminalOrbitBody"), fields);

            // The ships the player's own one stood among are for its return, which a rival never has.
            Assert.NotEmpty(rec.TerminalPosition.Value.standingShips);
            Assert.NotEmpty(rec.SurfacePos.Value.standingShips);
            rec.TerminalPosition = WithoutStandingShips(rec.TerminalPosition.Value);
            rec.SurfacePos = WithoutStandingShips(rec.SurfacePos.Value);

            Recording back = RecordingTree.Load(TreeNode(shared)).Recordings["full"];
            foreach (string field in ("TerminalStateValue TerminalPredicted QuietDestroyedEnd EndpointPhase EndpointBodyName "
                + "TerminalOrbitInclination TerminalOrbitEccentricity TerminalOrbitSemiMajorAxis TerminalOrbitLAN "
                + "TerminalOrbitArgumentOfPeriapsis TerminalOrbitMeanAnomalyAtEpoch TerminalOrbitEpoch TerminalOrbitBody "
                + "TerminalPosition TerrainHeightAtEnd SurfacePos ChainId ChainIndex ChainBranch IsDebris ParentAnchorRecordingId "
                + "SplitRuleVersion ParentBranchPointId ChildBranchPointId VesselPersistentId RecordedVesselGuid SwitchSegmentSessionId").Split(' '))
            {
                if (crashed ? field.StartsWith("TerminalOrbit", StringComparison.Ordinal) : field == "QuietDestroyedEnd")
                    continue;
                FieldInfo f = typeof(Recording).GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.True(Equals(f.GetValue(rec), f.GetValue(back)), field + " did not survive");
            }
            Assert.Equal(rec.StartUT, back.StartUT);
            Assert.Equal(rec.EndUT, back.EndUT);
            Assert.Equal(0, back.SidecarEpoch);
        }

        private static SurfacePosition WithoutStandingShips(SurfacePosition place)
        {
            place.standingShips = null;
            return place;
        }

        // ------------------------------------------------------------------ a whole career

        private static List<RecordingTree> LoadCareer(bool reversed, string save = null)
        {
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            var trees = FixtureCorpus.ScenarioNode(save ?? LargestCareer).GetNodes("RECORDING_TREE")
                .Select(RecordingTree.Load).ToList();
            if (reversed)
                trees.Reverse();
            foreach (RecordingTree tree in trees)
            {
                RecordingStore.AddCommittedTreeInternal(tree);
                IEnumerable<Recording> recs = tree.Recordings.Values;
                foreach (Recording rec in reversed ? recs.Reverse() : recs)
                {
                    // Flights older than the content hashes; a race save has none.
                    if (rec.PrecHash == null)
                        rec.PrecHash = Hash;
                    if (rec.GhostSnapshotHash == null && rec.VesselSnapshotHash == null)
                        rec.GhostSnapshotHash = Hash;
                    RecordingStore.AddCommittedInternal(rec);
                }
            }
            return trees;
        }

        private const int SnapshotParts = 150;

        /// <summary>The career is read without its sidecar files: a big ship for each flight, no part of which counts.</summary>
        private static void GiveSnapshots()
        {
            int next = 0;
            foreach (Recording rec in RecordingStore.CommittedRecordings)
            {
                rec.GhostSnapshotMode = GhostSnapshotMode.Separate;
                rec.GhostSnapshotHash = (++next).ToString("x16", CultureInfo.InvariantCulture);
                rec.GhostVisualSnapshot = new ConfigNode("VESSEL");
                for (int i = 0; i < SnapshotParts; i++)
                {
                    ConfigNode part = rec.GhostVisualSnapshot.AddNode("PART");
                    part.AddValue("name", "made.up" + i.ToString(CultureInfo.InvariantCulture));
                    part.AddValue("persistentId", (i + 1).ToString(CultureInfo.InvariantCulture));
                    for (int m = 0; m < 5; m++)
                        part.AddNode("MODULE").AddValue("name", "ModuleMadeUp");
                }
            }
        }

        [Theory]
        [InlineData(null, 100)]
        [InlineData("cs-career-mun4", 34)]
        public void ACareer_SharesNothingPrivate_AndLoadsWithTheReaderTheSaveHas(string harnessSave, int flights)
        {
            string save = harnessSave != null ? Path.Combine(FixtureCorpus.HarnessSavesRoot(), harnessSave) : LargestCareer;
            LoadCareer(false, save);
            PublicState state = Snapshot();
            Assert.Empty(state.NotReadyTrees);
            Assert.True(state.Recordings.Count >= flights, state.Recordings.Count.ToString());
            ConfigNode game = FixtureCorpus.LoadTextNode(Path.Combine(save, "persistent.sfs"));
            string[] kerbals = (game.GetNode("GAME") ?? game).GetNode("ROSTER").GetNodes("KERBAL").Select(k => k.GetValue("name")).ToArray();
            Assert.NotEmpty(kerbals);
            int loaded = 0;
            foreach (PublicTree tree in state.Trees)
            {
                AssertOnlyShared(TreeNode(tree));
                string text = Text(tree) + tree.Name;
                Assert.DoesNotContain(kerbals, k => text.Contains(k));
                loaded += RecordingTree.Load(TreeNode(tree)).Recordings.Count;
            }
            Assert.Equal(state.Recordings.Count, loaded);
            Assert.DoesNotContain(kerbals, k => state.Recordings.Any(r => r.VesselName.Contains(k)));
        }

        [Fact]
        public void ACareer_GivesTheSameBytes_WhateverTheOrderAndTheCulture()
        {
            LoadCareer(false);
            PublicState first = Snapshot();
            LoadCareer(true);
            PublicState second = null;
            StandingDigestTests.UnderOddCulture(() => second = Snapshot());
            Assert.Equal(first.Trees.Select(t => t.Id + t.Proof), second.Trees.Select(t => t.Id + t.Proof));
            Func<PublicState, IEnumerable<string>> flights = state => state.Recordings.Select(r => string.Join(" ", r.Id, r.TreeId,
                r.StartUT.ToString("R", CultureInfo.InvariantCulture), r.EndUT.ToString("R", CultureInfo.InvariantCulture), r.VesselName));
            Assert.Equal(flights(first), flights(second));
        }

        [Fact]
        public void TheModel_IsAsItWas()
        {
            List<RecordingTree> trees = LoadCareer(false);
            trees[0].AutoGeneratedRootGroupName = "A folder no save has written yet";
            trees[0].Recordings.Values.First().TreeOrder = -1;
            Func<string[]> model = () => trees.Cast<object>().Concat(trees.SelectMany(t => t.Recordings.Values)).Concat(trees.SelectMany(t => t.BranchPoints))
                .SelectMany(o => o.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    // Filled by the first read of a start or end date; no state of the recording.
                    .Where(f => f.FieldType != typeof(TrajectoryBoundsMemo))
                    .Select(f => f.Name + "=" + Show(f.GetValue(o))))
                .Concat(new[] { "version=" + RecordingStore.StateVersion, "folders=" + GroupHierarchyStore.folderIdsByName.Count })
                .ToArray();
            string[] before = model();
            Snapshot();
            Assert.Equal(before, model());
            Assert.Contains("folders=0", before);
            Assert.Contains("TreeOrder=-1", before);
        }

        private static string Show(object value)
        {
            var many = value as System.Collections.ICollection;
            return many != null ? "count " + many.Count
                : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static RaceExportSource Source(RaceContentTable content = null)
        {
            return new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false, content);
        }

        /// <summary>What tells playing on from a look (design 7.5).</summary>
        [Fact]
        public void TheToken_FollowsWhatThePlayerDid_AndNoSceneChange()
        {
            RaceExportSource source = Source();
            AddTree("t1", Rec("a"), Rec("b"));
            Ledger.AddAction(new GameAction { Type = GameActionType.ScienceSpending, UT = 5 });
            EffectiveState.ResetCachesForTesting();
            ulong before = source.ChangeToken();

            // A scene change renews both lists.
            IReadOnlyList<Recording> list = EffectiveState.ComputeERS();
            EffectiveState.ResetCachesForTesting();
            Assert.NotSame(list, EffectiveState.ComputeERS());
            Assert.Equal(before, source.ChangeToken());
            var turned = new List<Recording>(EffectiveState.ComputeERS());
            turned.Reverse();
            Assert.Equal(before, EffectiveState.ContentToken(turned, EffectiveState.ComputeELS()));

            // A crash that another ship called off.
            Recording caught = RecordingStore.CommittedRecordings[0];
            caught.MergedAwayUT = 15;
            Assert.Equal(before, source.ChangeToken());
            TerminalState? ending = caught.TerminalStateValue;
            caught.TerminalStateValue = TerminalState.Destroyed;
            caught.TerminalPredicted = true;
            ulong called = EffectiveState.ContentToken(EffectiveState.ComputeERS(), EffectiveState.ComputeELS());
            caught.MergedAwayUT = double.NaN;
            Assert.NotEqual(called, EffectiveState.ContentToken(EffectiveState.ComputeERS(), EffectiveState.ComputeELS()));
            caught.TerminalStateValue = ending;
            caught.TerminalPredicted = false;
            Assert.Equal(before, source.ChangeToken());

            // Rows a load books by itself.
            foreach (GameActionType type in new[] { GameActionType.FundsInitial, GameActionType.ScienceInitial, GameActionType.ReputationInitial,
                GameActionType.StockPoolAdjustment, GameActionType.KerbalAssignment, GameActionType.KerbalStandIn })
                Ledger.AddAction(new GameAction { Type = type, UT = 5 });
            Assert.Equal(before, source.ChangeToken());

            Ledger.AddAction(new GameAction { Type = GameActionType.KerbalHire, UT = 5 });
            ulong hired = source.ChangeToken();
            Assert.NotEqual(before, hired);
            AddTree("t2", Rec("c"));
            EffectiveState.ResetCachesForTesting();
            ulong flown = source.ChangeToken();
            Assert.NotEqual(hired, flown);
            RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "c").ExplicitEndUT = 30;
            EffectiveState.ResetCachesForTesting();
            Assert.NotEqual(flown, source.ChangeToken());
        }

        /// <summary>The kept marks and the ledger's: money that a rewind brings back later brings its mark back with it.</summary>
        [Fact]
        public void TheMarksOfTheSave_AreTheKeptOnes_AndTheFirstCheatOfEachCurrency()
        {
            RaceExportSource source = Source();
            AddTree("t1", Rec("a"));
            Action<GameActionType, double, string> row = (type, ut, reason) =>
                Ledger.AddAction(new GameAction { Type = type, UT = ut, IncomeReason = reason });
            try
            {
                FactCapture.ArmForLoadedSave(true, "race");
                ulong before = source.ChangeToken();
                FactCapture.NoteSaveMark(FactCapture.DebugProgression, "max-tech", 40);
                Assert.NotEqual(before, source.ChangeToken());
                ulong marked = source.ChangeToken();
                Assert.True(FactCapture.NoteDebugCompletion("Mun/Orbit", 40));
                Assert.NotEqual(marked, source.ChangeToken());
                row(GameActionType.FundsEarning, 60, LiveOnlyIncome.CheatReason);
                row(GameActionType.FundsSpending, 50.5, LiveOnlyIncome.CheatReason);
                row(GameActionType.ScienceLabEarning, 45, LiveOnlyIncome.CheatReason);
                row(GameActionType.ContractComplete, 41, LiveOnlyIncome.CheatReason);
                row(GameActionType.KerbalHire, 1, LiveOnlyIncome.CheatReason);
                row(GameActionType.ReputationEarning, 2, "Mission");
                row(GameActionType.ReputationEarning, 3, null);
                EffectiveState.ResetCachesForTesting();
                PublicState state = source.Snapshot(null).Shared;
                Assert.Equal(new[] { "max-tech@40", "contract@41", "science@45", "funds@50.5" },
                    state.SaveMarks.Select(m => m.Detail + "@" + m.UT.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                Assert.All(state.SaveMarks, m => Assert.Equal(FactCapture.DebugProgression, m.MarkKind));
                Assert.Equal(new[] { new StandingDebugCompletion { MilestoneId = "Mun/Orbit", UT = 40 } }, state.DebugCompletions);
            }
            finally
            {
                FactCapture.ArmForLoadedSave(false, "test");
                FactCapture.ResetForTesting();
            }
        }

        /// <summary>Right after a Rewind to Launch the ledger dates a Space Center row at the launch, seconds after the clock.</summary>
        [Fact]
        public void ACheatRightAfterARewindToLaunch_CountsFromWhenItWasDone()
        {
            Ledger.AddAction(new GameAction { Type = GameActionType.FundsEarning, UT = 100, CapturedUT = 85, IncomeReason = LiveOnlyIncome.CheatReason });
            Assert.Equal(85, Assert.Single(RaceExportSource.SaveMarks(Ledger.Actions)).UT);
        }

        /// <summary>Asked beside the token, which must not move when a look at an older save is saved.</summary>
        [Fact]
        public void AFlightWhoseFilesAreNotSaved_IsSaidAnew_AndMovesNoToken()
        {
            RaceExportSource source = Source();
            AddTree("t1", Rec("a"), Rec("b"));
            EffectiveState.ResetCachesForTesting();
            Recording rec = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "b");
            RecordingStore.CommittedRecordings.ToList().ForEach(r => r.FilesDirty = false);
            Assert.False(source.HasUnsavedFlight());
            ulong saved = source.ChangeToken();
            rec.FilesDirty = true;
            Assert.True(source.HasUnsavedFlight());
            EffectiveState.ResetCachesForTesting();
            Assert.Equal(saved, source.ChangeToken());
        }

        [Fact]
        public void APendingFlight_IsAnyMissionThatIsNotSettled()
        {
            RaceExportSource source = Source();
            AddTree("t1", Rec("a"));
            Assert.False(source.HasPendingFlight());
            PendingTreeSlot.StashPendingTree(new RecordingTree { Id = "t2", TreeName = "Trip", RootRecordingId = "x" });
            Assert.True(source.HasPendingFlight());
        }

        /// <summary>Only a reason that passes keeps a rival's result waiting.</summary>
        [Fact]
        public void AHeldMission_SaysWhetherItWillBeShared()
        {
            Recording dirty = Rec("a"), damaged = Rec("b");
            dirty.FilesDirty = true;
            damaged.SidecarLoadFailed = true;
            AddTree("t1", dirty);
            AddTree("t2", damaged);
            PendingTreeSlot.StashPendingTree(new RecordingTree { Id = "t3", TreeName = "Trip", RootRecordingId = "x" });
            Assert.Equal("t1 True t2 False t3 True", string.Join(" ", Snapshot().NotReadyTrees.Select(t => t.TreeId + " " + t.CanPass)));
        }

        /// <summary>In a flight the tree files are made one a frame, and the snapshot takes them as they are.</summary>
        [Fact]
        public void APreparedSnapshot_IsTheSame_AndMakesNoTreeFileItself()
        {
            LoadCareer(false);
            GiveSnapshots();
            PublicState unprepared = Source(SyntheticRaceContent.Table()).Snapshot(null).Shared;
            string whole = string.Join("|", unprepared.Trees.Select(Text));
            int trees = unprepared.Trees.Count;
            // One that has not looked at a ship yet.
            RaceExportSource source = Source(SyntheticRaceContent.Table());
            var watch = new Stopwatch();
            double longest = 0;
            int steps = 0;
            bool more = true;
            while (more)
            {
                watch.Restart();
                more = source.Prepare();
                longest = Math.Max(longest, watch.Elapsed.TotalMilliseconds);
                steps++;
            }
            Assert.InRange(steps, trees, trees + 5);
            watch.Restart();
            Assert.Equal(whole, string.Join("|", source.Snapshot(null).Shared.Trees.Select(Text)));
            Console.WriteLine("prepared snapshot: " + watch.Elapsed.TotalMilliseconds.ToString("F1") + " ms, longest step "
                + longest.ToString("F1") + " ms");

            // What was prepared is of its moment: another name, and it is made anew.
            while (source.Prepare()) { }
            RecordingTree tree = RecordingStore.CommittedTrees[0];
            tree.TreeName = "Another name";
            DisplayNames.NoteChanged("test", "renamed");
            Assert.Contains("Another name", string.Join("|", source.Snapshot(null).Shared.Trees.Select(t => t.Name + Text(t))));
        }

        [Fact]
        public void TheLargestCareer_CostsLittle()
        {
            LoadCareer(false);
            GiveSnapshots();
            RaceExportSource source = Source(SyntheticRaceContent.Table());
            PublicState state = source.Snapshot(null).Shared;
            Assert.All(state.Recordings, r => Assert.Equal(UncountedPathWalk.MostListed, r.Uncounted.Count));
            var watch = Stopwatch.StartNew();
            const int Rounds = 5;
            for (int i = 0; i < Rounds; i++)
                source.Snapshot(null);
            double snapshot = watch.Elapsed.TotalMilliseconds / Rounds;
            Console.WriteLine("public state of " + state.Recordings.Count + " recordings in " + state.Trees.Count + " trees, "
                + state.Trees.Sum(t => t.Bytes.Length) + " bytes: " + snapshot.ToString("F1") + " ms");
            Assert.True(snapshot < 1000, snapshot.ToString("F1") + " ms");
        }

        // ------------------------------------------------------------------ which flights begin at a launch (R7-07)

        private static Recording FromPad(string id, double start, string guid = null, string site = "LaunchPad")
        {
            Recording rec = Rec(id, start, start + 10);
            rec.LaunchSiteName = site;
            rec.StartSituation = "Prelaunch";
            rec.RecordedVesselGuid = guid;
            return rec;
        }

        private static string Launches()
        {
            EffectiveState.ResetCachesForTesting();
            return string.Join(" ", Snapshot().Recordings.Where(r => r.LaunchSite != null).Select(r => r.Id + ":" + r.LaunchSite).OrderBy(t => t, StringComparer.Ordinal));
        }

        [Fact]
        public void AFlightFromALaunchSite_SaysWhichOne_AndItsLaterPartsDoNot()
        {
            Recording debris = FromPad("d", 10), child = FromPad("c", 10), kerbal = FromPad("e", 10);
            debris.IsDebris = true;
            child.ParentBranchPointId = "bp";
            kerbal.EvaCrewName = "Val";
            AddTree("t-a", FromPad("a", 10), FromPad("a2", 20), debris, child, kerbal);
            AddTree("t-b", FromPad("b", 30, site: null));
            AddTree("t-air", Rec("air", 40, 50));
            Assert.Equal("a:LaunchPad b:" + RaceExportSource.UnnamedSite, Launches());
        }

        /// <summary>R9-02: worked out from the rows that are shared, with every snapshot.</summary>
        [Fact]
        public void TheNumbersOfTheTabs_ComeWithTheState()
        {
            AddTree("t-a", FromPad("a", 10), FromPad("a2", 20));
            AddTree("t-b", FromPad("b", 30));
            PublicState state = Snapshot();
            Assert.Equal("launches=2 flags=0 anomalies=0 routes=0", string.Join(" ", state.Stats.Rows.Select(r => r.Id + "=" + r.Value)));
            Assert.Equal(StatTable.Entries.Where(e => e.ReadsShips).Select(e => e.Id), state.Stats.NotAsked);
        }

        [Fact]
        public void AReFlyCopiesItsLaunchSite_AndIsNoLaunch()
        {
            // The fork starts at the rewind point of the flight it was cut from.
            AddTree("t-a", FromPad("a", 10), FromPad("fork", 14));
            Assert.Equal("a:LaunchPad", Launches());
        }

        [Fact]
        public void AShipFlownOnFromThePadLater_IsTheSameLaunch()
        {
            AddTree("t-a", FromPad("a", 10, "0f8fad5bd9cb469fa16570867728950e"));
            AddTree("t-b", FromPad("b", 30, "0F8FAD5BD9CB469FA16570867728950E"));
            AddTree("t-c", FromPad("c", 40, "7c9e6679742540de944be07fc1f90ae7"));
            Assert.Equal("a:LaunchPad c:LaunchPad", Launches());
        }
    }
}
