using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo TIMELINE-SEPARATION-ROW-AT-SWITCH: a plain "Separation:" row marks a real split
    /// (docs/parsek-timeline-design.md: "a separation entry at the staging split point"). A
    /// recording that starts at a vessel switch continuation, a dock or a board is a tree
    /// child too, but nothing came off anything there (save 46: 26 such rows).
    /// </summary>
    [Collection("Sequential")]
    public class TimelineSeparationRowKindTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TimelineSeparationRowKindTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekTimeFormat.ResetForTesting();
        }

        private static Recording Rec(string id, string vessel, double start, double end,
            string parentBp = null, string childBp = null, uint pid = 0)
            => new Recording
            {
                RecordingId = id,
                TreeId = "tree",
                VesselName = vessel,
                VesselPersistentId = pid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                TerminalStateValue = TerminalState.Orbiting,
                ParentBranchPointId = parentBp,
                ChildBranchPointId = childBp,
            };

        private static BranchPoint Bp(string id, BranchPointType type, double ut, string parent, params string[] children)
            => new BranchPoint
            {
                Id = id, Type = type, UT = ut,
                ParentRecordingIds = new List<string> { parent },
                ChildRecordingIds = children.ToList(),
            };

        // Save 46 shape: the carrier decouples a probe (JointBreak), then the player switches
        // to the carrier and back (two VesselSwitchContinuation segments of the same ship).
        private static (List<Recording> recs, RecordingTree tree) SwitchTree()
        {
            var carrier = Rec("carrier", "Jool 2 - Fly-By", 100, 200, childBp: "bp-decouple", pid: 1);
            var carrierOn = Rec("carrier-on", "Jool 2 - Fly-By", 200, 300, parentBp: "bp-decouple", childBp: "bp-switch", pid: 1);
            var probe = Rec("probe", "Laythe 1 - Fly-By Probe", 200, 400, parentBp: "bp-decouple", pid: 2);
            var carrierSwitch = Rec("carrier-switch", "Jool 2 - Fly-By", 300, 500, parentBp: "bp-switch", pid: 1);
            var tree = new RecordingTree { Id = "tree", RootRecordingId = "carrier" };
            foreach (Recording r in new[] { carrier, carrierOn, probe, carrierSwitch })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(Bp("bp-decouple", BranchPointType.JointBreak, 200, "carrier", "carrier-on", "probe"));
            tree.BranchPoints.Add(Bp("bp-switch", BranchPointType.VesselSwitchContinuation, 300, "carrier-on", "carrier-switch"));
            return (new List<Recording> { carrier, carrierOn, probe, carrierSwitch }, tree);
        }

        private static List<TimelineEntry> Build(List<Recording> recs, Func<string, BranchPointType?> types)
            => TimelineBuilder.Build(recs, new List<GameAction>(), new List<Milestone>(), null,
                Game.Modes.CAREER, null, null, types);

        private static List<TimelineEntry> Separations(List<TimelineEntry> entries)
            => entries.Where(e => e.Type == TimelineEntryType.Separation).ToList();

        [Fact]
        public void SwitchContinuation_DrawsNoSeparationRow_TheDecoupleStillDoes()
        {
            var (recs, tree) = SwitchTree();

            List<TimelineEntry> rows = Separations(Build(recs,
                TimelineBuilder.BuildBranchPointTypeResolver(new List<RecordingTree> { tree })));

            Assert.Equal(2, rows.Count);
            Assert.Contains(rows, r => r.RecordingId == "probe" && r.DisplayText == "Separation: Laythe 1 - Fly-By Probe");
            Assert.Contains(rows, r => r.RecordingId == "carrier-on");
            Assert.DoesNotContain(rows, r => r.RecordingId == "carrier-switch");
            Assert.Contains(logLines, l => l.Contains("[Timeline]") && l.Contains("Recording collector:")
                && l.Contains("notSplitSeparation=1"));
        }

        [Fact]
        public void SwitchContinuation_StillDrawsItsSpawnRowAndNoLaunchRow()
        {
            var (recs, tree) = SwitchTree();

            List<TimelineEntry> all = Build(recs,
                TimelineBuilder.BuildBranchPointTypeResolver(new List<RecordingTree> { tree }));

            Assert.DoesNotContain(all, e => e.Type == TimelineEntryType.RecordingStart && e.RecordingId == "carrier-switch");
            Assert.Contains(all, e => e.Type == TimelineEntryType.VesselSpawn && e.RecordingId == "carrier-switch");
            Assert.DoesNotContain(all, e => e.Type == TimelineEntryType.VesselSpawn && e.RecordingId == "carrier-on");
        }

        [Fact]
        public void NoResolver_KeepsTheRowForEveryTreeChild()
        {
            var (recs, _) = SwitchTree();

            Assert.Equal(3, Separations(Build(recs, null)).Count);
        }

        [Theory]
        [InlineData(BranchPointType.JointBreak, true)]
        [InlineData(BranchPointType.Undock, true)]
        [InlineData(BranchPointType.Breakup, true)]
        [InlineData(BranchPointType.VesselSwitchContinuation, false)]
        [InlineData(BranchPointType.Dock, false)]
        [InlineData(BranchPointType.Board, false)]
        [InlineData(BranchPointType.EVA, false)]
        [InlineData(BranchPointType.GroundPartPlaced, false)]
        [InlineData(BranchPointType.InventoryTransfer, false)]
        [InlineData(BranchPointType.Launch, false)]
        [InlineData(BranchPointType.Terminal, false)]
        public void SeparationTypes_AreTheSplitsWhereAPartCameOff(BranchPointType type, bool expected)
        {
            Assert.Equal(expected, TimelineBuilder.IsSeparationBranchPointType(type));
            Assert.Equal(expected, TimelineBuilder.IsSeparationParent(true, type));
            Assert.False(TimelineBuilder.IsSeparationParent(false, type));
        }

        [Fact]
        public void UnknownParentType_KeepsTheRow()
        {
            Assert.True(TimelineBuilder.IsSeparationParent(true, null));
            Func<string, BranchPointType?> resolver =
                TimelineBuilder.BuildBranchPointTypeResolver(new List<RecordingTree>());
            Assert.Null(resolver("missing"));
            Assert.Null(resolver(null));
        }
    }
}
