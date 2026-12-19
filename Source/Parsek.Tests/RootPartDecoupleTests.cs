using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A joint break whose child is the vessel's root part is not a separation: the recorder skips
    /// it (<see cref="FlightRecorder.IsStructuralJointBreak"/>), and every reader of recordings
    /// written before that skips a Decoupled event on the ghost snapshot's root part
    /// (<see cref="RootPartDecouple"/>) instead of hiding the whole ghost.
    /// </summary>
    [Collection("Sequential")]
    public class RootPartDecoupleTests : System.IDisposable
    {
        // VesselSnapshotBuilder.AddPart pids: 100000 + index * 1111.
        private const uint RootPid = 100000u;
        private const uint TankPid = 101111u;
        private const uint DecouplerPid = 102222u;
        private const uint EnginePid = 103333u;

        private readonly List<string> logLines = new List<string>();

        public RootPartDecoupleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            MissionStructureBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
        }

        /// <summary>pod (root) - tank - decoupler - engine, a straight stack.</summary>
        private static ConfigNode StackSnapshot()
        {
            return new VesselSnapshotBuilder()
                .WithName("Stack")
                .AddPart("mk1pod.v2")
                .AddPart("fuelTank", parentIndex: 0)
                .AddPart("Decoupler.1", parentIndex: 1)
                .AddPart("liquidEngine", parentIndex: 2)
                .Build();
        }

        private static PartEvent Decoupled(double ut, uint pid, string name)
            => new PartEvent { ut = ut, eventType = PartEventType.Decoupled, partPersistentId = pid, partName = name };

        // ---------------------------------------------------------------- recorder predicate

        [Theory]
        // brokenIsAttach, hasAttach, childIsRoot -> structural
        [InlineData(true, true, false, true)]    // the attach joint broke: a real separation
        [InlineData(false, true, false, false)]  // another joint (wheel suspension) broke
        [InlineData(false, false, false, true)]  // a parented part with no attach joint (physicsless)
        [InlineData(false, false, true, false)]  // the root's autostrut / same-vessel dock joint
        [InlineData(true, true, true, false)]    // a root never separates from its own vessel
        [InlineData(false, true, true, false)]
        public void IsStructuralJointBreak_TruthTable(
            bool brokenIsAttach, bool hasAttach, bool childIsRoot, bool expected)
        {
            Assert.Equal(expected,
                FlightRecorder.IsStructuralJointBreak(brokenIsAttach, hasAttach, childIsRoot));
        }

        // ---------------------------------------------------------------- snapshot root

        [Fact]
        public void ReadSnapshotRootPartPid_ReadsThePartTheRootIndexNames()
        {
            ConfigNode snapshot = StackSnapshot();
            Assert.Equal(RootPid, RootPartDecouple.ReadSnapshotRootPartPid(snapshot));

            snapshot.SetValue("root", "2");
            Assert.Equal(DecouplerPid, RootPartDecouple.ReadSnapshotRootPartPid(snapshot));
        }

        [Fact]
        public void ReadSnapshotRootPartPid_MissingOrBadRootIndex_FallsBackToTheFirstPart()
        {
            ConfigNode snapshot = StackSnapshot();
            snapshot.RemoveValue("root");
            Assert.Equal(RootPid, RootPartDecouple.ReadSnapshotRootPartPid(snapshot));

            snapshot.AddValue("root", "17");
            Assert.Equal(RootPid, RootPartDecouple.ReadSnapshotRootPartPid(snapshot));

            snapshot.SetValue("root", "x");
            Assert.Equal(RootPid, RootPartDecouple.ReadSnapshotRootPartPid(snapshot));
        }

        [Fact]
        public void ReadSnapshotRootPartPid_NoSnapshotOrNoParts_IsZero()
        {
            Assert.Equal(0u, RootPartDecouple.ReadSnapshotRootPartPid(null));
            Assert.False(RootPartDecouple.TryReadSnapshotRootPartPid(new ConfigNode("VESSEL"), out _));
        }

        [Fact]
        public void IsRootPartDecoupled_OnlyADecoupledEventOnAKnownRoot()
        {
            Assert.True(RootPartDecouple.IsRootPartDecoupled(PartEventType.Decoupled, RootPid, RootPid));
            Assert.False(RootPartDecouple.IsRootPartDecoupled(PartEventType.Decoupled, DecouplerPid, RootPid));
            Assert.False(RootPartDecouple.IsRootPartDecoupled(PartEventType.Destroyed, RootPid, RootPid));
            Assert.False(RootPartDecouple.IsRootPartDecoupled(PartEventType.Decoupled, 0u, 0u));
            Assert.False(RootPartDecouple.IsRootPartDecoupled(PartEventType.Decoupled, RootPid, 0u));
        }

        [Fact]
        public void ReadRecordingRootPartPid_PrefersTheGhostSnapshot()
        {
            ConfigNode ghostSnapshot = StackSnapshot();
            ConfigNode vesselSnapshot = StackSnapshot();
            vesselSnapshot.SetValue("root", "1");
            var rec = new Recording { RecordingId = "r", VesselSnapshot = vesselSnapshot };
            Assert.Equal(TankPid, RootPartDecouple.ReadRecordingRootPartPid(rec));
            rec.GhostVisualSnapshot = ghostSnapshot;
            Assert.Equal(RootPid, RootPartDecouple.ReadRecordingRootPartPid(rec));
            Assert.Equal(0u, RootPartDecouple.ReadRecordingRootPartPid(null));
        }

        // ---------------------------------------------------------------- ghost playback

        [Fact]
        public void GhostState_SetDecoupleSnapshot_StoresTheRootPid_AndAClearDropsIt()
        {
            var state = new GhostPlaybackState();
            state.SetDecoupleSnapshot(StackSnapshot());
            Assert.Equal(RootPid, state.decoupleSnapshotRootPid);
            Assert.True(GhostPlaybackLogic.IsRootPartDecoupledOnGhost(state, Decoupled(1.4, RootPid, "mk1pod.v2")));
            Assert.False(GhostPlaybackLogic.IsRootPartDecoupledOnGhost(state, Decoupled(1.4, DecouplerPid, "Decoupler.1")));

            state.SetDecoupleSnapshot(null);
            Assert.Equal(0u, state.decoupleSnapshotRootPid);
            Assert.False(GhostPlaybackLogic.IsRootPartDecoupledOnGhost(state, Decoupled(1.4, RootPid, "mk1pod.v2")));
        }

        private static GhostPlaybackState StateFor(ConfigNode snapshot)
        {
            var state = new GhostPlaybackState { vesselName = "Stack" };
            state.partTree = GhostVisualBuilder.BuildPartSubtreeMap(snapshot);
            state.SetDecoupleSnapshot(snapshot);
            state.logicalPartIds = GhostVisualBuilder.BuildSnapshotPartIdSet(snapshot);
            return state;
        }

        [UnityEntryFact]
        public void ApplyOnePartEvent_RootDecoupledAtLiftoff_KeepsEveryPart()
        {
            GhostPlaybackState state = StateFor(StackSnapshot());
            var tally = new GhostPartEventApplyTally();
            bool visibilityChanged = false, needsReentryMeshRebuild = false, audioPowerTouched = false;
            HashSet<uint> placed = null;

            GhostPlaybackLogic.ApplyOnePartEvent(
                tally, state, null, state.logicalPartIds, state.partTree,
                Decoupled(1.4, RootPid, "mk1pod.v2"), 1.4, false,
                ref visibilityChanged, ref needsReentryMeshRebuild, ref audioPowerTouched, ref placed);

            Assert.Equal(new[] { RootPid, TankPid, DecouplerPid, EnginePid },
                state.logicalPartIds.OrderBy(p => p).ToArray());
            Assert.False(visibilityChanged);
            Assert.False(needsReentryMeshRebuild);
            Assert.Equal(new List<string>
            {
                "apply family=Decoupled surface=visibility rec=3 pid=100000 applied=0 skipped=1 reason=ignored-recorded-signal",
            }, tally.RenderLines(3));
            Assert.Contains(logLines, l => l.Contains("[GhostPartEvents]")
                && l.Contains("Decoupled event on the ghost's root part 'mk1pod.v2' pid=100000 ut=1.40")
                && l.Contains("reason=root-part"));
        }

        [UnityEntryFact]
        public void ApplyOnePartEvent_NonRootDecoupled_StillDropsItsSubtree()
        {
            GhostPlaybackState state = StateFor(StackSnapshot());
            var tally = new GhostPartEventApplyTally();
            bool visibilityChanged = false, needsReentryMeshRebuild = false, audioPowerTouched = false;
            HashSet<uint> placed = null;

            GhostPlaybackLogic.ApplyOnePartEvent(
                tally, state, null, state.logicalPartIds, state.partTree,
                Decoupled(60.0, DecouplerPid, "Decoupler.1"), 60.0, false,
                ref visibilityChanged, ref needsReentryMeshRebuild, ref audioPowerTouched, ref placed);

            Assert.Equal(new[] { RootPid, TankPid }, state.logicalPartIds.OrderBy(p => p).ToArray());
            Assert.True(visibilityChanged);
            Assert.True(needsReentryMeshRebuild);
            Assert.DoesNotContain(logLines, l => l.Contains("ghost's root part"));
        }

        // ---------------------------------------------------------------- mission log

        private static List<StructureStep> BuildLog(Recording rec)
        {
            var tree = new RecordingTree { Id = "tree-root", RootRecordingId = rec.RecordingId };
            tree.Recordings[rec.RecordingId] = rec;
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            return MissionStructureListBuilder.Build(tree, structure);
        }

        [Fact]
        public void MissionLog_RootDecoupled_IsNoStagingRow_ANonRootOneIs()
        {
            var rec = new Recording
            {
                RecordingId = "r1",
                VesselName = "Stack",
                ExplicitStartUT = 0,
                ExplicitEndUT = 300,
                TerminalStateValue = TerminalState.Orbiting,
                StartBodyName = "Kerbin",
                TerminalOrbitBody = "Kerbin",
                LaunchSiteName = "LaunchPad",
                GhostVisualSnapshot = StackSnapshot(),
            };
            rec.PartEvents.Add(Decoupled(1.4, RootPid, "mk1pod.v2"));
            rec.PartEvents.Add(Decoupled(60.0, DecouplerPid, "Decoupler.1"));
            rec.PartEvents.Add(Decoupled(120.0, RootPid, "mk1pod.v2"));

            List<StructureStep> steps = BuildLog(rec);

            Assert.DoesNotContain(steps, s => s.Kind == StructureStepKind.Staging && s.SortPid == RootPid);
            Assert.Contains(steps, s => s.Kind == StructureStepKind.Staging && s.SortPid == DecouplerPid);
            Assert.Contains(logLines, l => l.Contains("rootDecoupled=2"));
        }

        // ---------------------------------------------------------------- ghost CommNet

        [Fact]
        public void CommNetTimeline_RootDecoupled_RemovesNothing()
        {
            var spec = new GhostCommNetVesselSpec { VesselName = "Relay", RootPartPid = RootPid };
            spec.Parts.Add(new GhostPartNodeSpec { Pid = RootPid, ParentIndex = 0 });
            spec.Parts.Add(new GhostPartNodeSpec { Pid = DecouplerPid, ParentIndex = 0 });
            spec.Parts.Add(new GhostPartNodeSpec { Pid = TankPid, ParentIndex = 1 });
            spec.Antennas.Add(new GhostAntennaSpec
            {
                PartPid = TankPid, Power = 2e9, IsRelay = true, Combinable = true, Exponent = 0.75,
                SnapshotCanComm = true,
            });
            spec.Antennas.Add(new GhostAntennaSpec
            {
                PartPid = RootPid, Power = 5000, IsRelay = false, Combinable = false, Exponent = 0.75,
                SnapshotCanComm = true,
            });

            var rootOnly = new List<PartEvent> { Decoupled(1.4, RootPid, "probeCore") };
            GhostCommNetTimeline t = GhostCommNetMath.BuildTimeline(spec, rootOnly);
            Assert.Equal(1, t.Count);
            Assert.Equal(2, t.Sample(100).ActiveAntennas);
            Assert.Contains(logLines, l => l.Contains("[GhostCommNet]")
                && l.Contains("skipped 1 Decoupled event(s) on the root part pid=100000"));

            // Without a known root the old rule holds: the whole vessel goes.
            spec.RootPartPid = 0u;
            GhostCommNetTimeline unknownRoot = GhostCommNetMath.BuildTimeline(spec, rootOnly);
            Assert.Equal(0, unknownRoot.Sample(100).ActiveAntennas);
        }
    }
}
