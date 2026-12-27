using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which recording a ship's row in the Missions tab asks for Fly and Seal (todo
    /// MISSIONS-ROW-OF-A-MAIN-SHIP-HAS-NO-FLY): the one a rewind point lists as the ship's slot,
    /// so the row shows what the Recordings tab shows for the same ship.
    /// </summary>
    [Collection("Sequential")]
    public class MissionInteractHeadTests : IDisposable
    {
        public MissionInteractHeadTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => { };
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            SessionSuppressionState.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        private static Recording Rec(string id, double start, double end,
            TerminalState? terminal = null, string eva = null, string chain = null, int chainIndex = 0)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                TreeId = "t",
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                TerminalStateValue = terminal,
                EvaCrewName = eva,
                ChainId = chain,
                ChainIndex = chainIndex,
                MergeState = terminal == TerminalState.Destroyed
                    ? MergeState.CommittedProvisional : MergeState.Immutable,
                Controllers = new List<ControllerInfo>
                {
                    new ControllerInfo { type = eva != null ? "KerbalEVA" : "CrewedPod" },
                },
            };
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
            return rec;
        }

        // A piece that came off through a decoupler is recorded against its parent.
        private static Recording CameOff(Recording rec, string parent)
        {
            rec.ParentAnchorRecordingId = parent;
            return rec;
        }

        private static RecordingTree Tree(params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "t", TreeName = "t", RootRecordingId = recs[0].RecordingId };
            foreach (Recording r in recs) tree.AddOrReplaceRecording(r);
            return tree;
        }

        private static BranchPoint Branch(RecordingTree tree, BranchPointType type, double ut,
            string parents, string children)
        {
            var bp = new BranchPoint
            {
                Id = "bp" + tree.BranchPoints.Count,
                Type = type,
                UT = ut,
                ParentRecordingIds = parents.Split(',').ToList(),
                ChildRecordingIds = children.Split(',').ToList(),
            };
            tree.BranchPoints.Add(bp);
            // A decouple keeps its parent recording, so it is no end of it.
            foreach (string p in bp.ParentRecordingIds)
                if (tree.Recordings[p].ExplicitEndUT <= ut)
                    tree.Recordings[p].ChildBranchPointId = bp.Id;
            foreach (string c in bp.ChildRecordingIds)
                tree.Recordings[c].ParentBranchPointId = bp.Id;
            return bp;
        }

        private static List<MissionVesselRow> Rows(RecordingTree tree)
        {
            MissionStructure s = MissionStructureBuilder.Build(tree);
            return MissionVesselRowBuilder.BuildForMission(
                MissionCompositionBuilder.Build(s), s, MissionThroughLineBuilder.Build(s), null, null);
        }

        private static MissionVesselRow Row(List<MissionVesselRow> rows, string head)
        {
            foreach (MissionVesselRow r in rows)
            {
                if (r.OwnerHeadId == head) return r;
                MissionVesselRow child = Row(r.Children, head);
                if (child != null) return child;
            }
            return null;
        }

        private static void Commit(RecordingTree tree, params (BranchPoint bp, string[] slots)[] points)
        {
            foreach (Recording r in tree.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(r, tree.Id);
            RecordingStore.AddCommittedTreeForTesting(tree);
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = points.Select(p => new RewindPoint
                {
                    RewindPointId = "rp_" + p.bp.Id,
                    BranchPointId = p.bp.Id,
                    UT = p.bp.UT,
                    ChildSlots = p.slots.Select((id, i) => new ChildSlot
                    {
                        SlotIndex = i, OriginChildRecordingId = id, Controllable = true,
                    }).ToList(),
                }).ToList(),
            };
            foreach (var p in points)
                p.bp.RewindPointId = "rp_" + p.bp.Id;
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
        }

        // catches: the mother ship of an undocked lander showing no Fly on the launch's row.
        // An undock ends the recording and gives each half a new one, and those are the slots.
        [Theory]
        [InlineData(TerminalState.Orbiting, "FlySealSafeEnding")]
        [InlineData(TerminalState.Landed, "FlySealSafeEnding")]
        [InlineData(TerminalState.Destroyed, "FlySeal")]
        public void Undock_TheMotherShipsRow_ShowsWhatTheRecordingsTabShows(
            TerminalState ending, string expected)
        {
            RecordingTree tree = Tree(Rec("launch", 0, 100), Rec("mother", 100, 300, ending),
                Rec("lander", 100, 250, TerminalState.Destroyed));
            BranchPoint undock = Branch(tree, BranchPointType.Undock, 100, "launch", "mother,lander");
            Commit(tree, (undock, new[] { "mother", "lander" }));

            List<MissionVesselRow> rows = Rows(tree);
            MissionVesselRow ship = Row(rows, "launch");
            Assert.Equal("mother", ship.InteractHeadId);
            Assert.Equal(expected, RecordingsTableUI.ResolveReFlyColumnAction(
                tree.Recordings[ship.InteractHeadId]).ToString());
            // What the row asked before.
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.None,
                RecordingsTableUI.ResolveReFlyColumnAction(tree.Recordings["launch"]));

            MissionVesselRow lander = Row(rows, "lander");
            Assert.Equal("lander", lander.InteractHeadId);
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal,
                RecordingsTableUI.ResolveReFlyColumnAction(tree.Recordings["lander"]));
        }

        // catches: a row that moves off the launch recording a decouple kept: the later cut
        // pieces, and the recordings an EVA and the boarding start, are not the slot's row.
        [Fact]
        public void Decouple_KeepsTheRecording_SoTheRowAsksForItsFirstPiece()
        {
            RecordingTree tree = Tree(
                Rec("launch", 0, 50, chain: "c"),
                Rec("launch2", 50, 100, chain: "c", chainIndex: 1),
                CameOff(Rec("booster", 60, 90, TerminalState.Destroyed), "launch2"),
                Rec("bill", 100, 120, eva: "Bill Kerman"),
                Rec("alone", 100, 120),
                Rec("boarded", 120, 300, TerminalState.Landed));
            Branch(tree, BranchPointType.JointBreak, 60, "launch2", "booster");
            Branch(tree, BranchPointType.EVA, 100, "launch2", "alone,bill");
            Branch(tree, BranchPointType.Board, 120, "alone,bill", "boarded");

            Assert.Equal("launch", Row(Rows(tree), "launch").InteractHeadId);
        }

        // catches: a decouple after an EVA, where the recording that runs through the decouple
        // is the one the EVA started, still asking for the launch recording.
        [Fact]
        public void DecoupleAfterAnEva_TheRowAsksForTheRecordingTheEvaStarted()
        {
            RecordingTree tree = Tree(
                Rec("launch", 0, 100),
                Rec("bill", 100, 120, eva: "Bill Kerman"),
                Rec("alone", 100, 120),
                Rec("boarded", 120, 300, TerminalState.Destroyed),
                CameOff(Rec("booster", 200, 250, TerminalState.Landed), "boarded"));
            Branch(tree, BranchPointType.EVA, 100, "launch", "alone,bill");
            Branch(tree, BranchPointType.Board, 120, "alone,bill", "boarded");
            BranchPoint decouple = Branch(tree, BranchPointType.JointBreak, 200, "boarded", "booster");
            Commit(tree, (decouple, new[] { "boarded", "booster" }));

            MissionVesselRow ship = Row(Rows(tree), "launch");
            Assert.Equal("boarded", ship.InteractHeadId);
            Assert.Equal(RecordingsTableUI.ReFlyColumnAction.FlySeal,
                RecordingsTableUI.ResolveReFlyColumnAction(tree.Recordings["boarded"]));
        }

        // Two ships of one mission docked and undocked again: the pair goes on under one of the
        // two rows, and the other row must not offer that ship's Fly.
        [Fact]
        public void TwoShipsOfOneMissionDock_TheRowThatEndsAtTheDock_DoesNotReadBeyondIt()
        {
            RecordingTree tree = Tree(
                Rec("launch", 0, 100),
                Rec("mother", 100, 200),
                Rec("lander", 100, 200),
                Rec("pair", 200, 300),
                Rec("motherHome", 300, 400, TerminalState.Landed),
                Rec("landerLeft", 300, 400, TerminalState.Orbiting));
            Branch(tree, BranchPointType.Undock, 100, "launch", "mother,lander");
            Branch(tree, BranchPointType.Dock, 200, "mother,lander", "pair");
            Branch(tree, BranchPointType.Undock, 300, "pair", "motherHome,landerLeft");

            List<MissionVesselRow> rows = Rows(tree);
            Assert.Equal("motherHome", Row(rows, "launch").InteractHeadId);
            Assert.Equal("lander", Row(rows, "lander").InteractHeadId);
            Assert.Equal("landerLeft", Row(rows, "landerLeft").InteractHeadId);
        }

        [Fact]
        public void Resolve_WithoutAStructureOrASeparation_IsTheRunsHead()
        {
            Assert.Equal("x", MissionVesselRowBuilder.ResolveInteractHeadId(null, "x", 10.0));
            MissionStructure s = MissionStructureBuilder.Build(Tree(Rec("launch", 0, 100)));
            Assert.Equal("launch", MissionVesselRowBuilder.ResolveInteractHeadId(s, "launch", 100.0));
            Assert.Null(MissionVesselRowBuilder.ResolveInteractHeadId(s, null, 100.0));
        }
    }
}
