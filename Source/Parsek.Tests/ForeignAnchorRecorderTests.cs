using System;
using System.Collections.Generic;
using System.IO;
using Parsek;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // Looped station dock step 4 (todo LOOPED-DOCK-LIVE-STATION): the active recorder records the
    // final approach to a loaded real vessel outside the recording's tree (another mission's
    // station) as a pid-anchored Relative section, and the recording carries the vessel's launch
    // identity on an optional FOREIGN_ANCHOR node. These cells pin the pure selection, the
    // recorder's section stamp, the codec and the optimizer.
    [Collection("Sequential")]
    public class ForeignAnchorRecorderTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        internal const uint StationPid = 3620499050u;
        internal const string StationGuid = "0f1e2d3c4b5a69788796a5b4c3d2e1f0";
        internal const string OtherGuid = "11112222333344445555666677778888";

        public ForeignAnchorRecorderTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        internal static RecordingAnchorCandidate Foreign(uint pid, Vector3d pos, string guid = StationGuid, string name = "Station")
        {
            return new RecordingAnchorCandidate(
                null, pos, Quaternion.identity, AnchorCandidateSource.ForeignLive, pid,
                foreignGuid: guid, foreignName: name);
        }

        private static (RecordingAnchorCandidate candidate, double distance, bool found, string rule) PickAt(
            bool inTreeFound, List<RecordingAnchorCandidate> candidates, uint target, uint current, double range)
        {
            return ForeignAnchorSelection.Pick(
                inTreeFound, candidates, Vector3d.zero, target, current, range);
        }

        // --- Selection ---

        [Fact]
        public void InTreeCandidateWins()
        {
            var candidates = new List<RecordingAnchorCandidate> { Foreign(StationPid, new Vector3d(100, 0, 0)) };

            var pick = PickAt(true, candidates, StationPid, 0u, AnchorDetector.RelativeEntryDistance);

            Assert.False(pick.found);
            Assert.Equal("in-tree-wins", pick.rule);
            // Without an in-tree anchor the same station is picked.
            Assert.True(PickAt(false, candidates, 0u, 0u, AnchorDetector.RelativeEntryDistance).found);
        }

        [Fact]
        public void ForeignPicked_TargetThenNearest()
        {
            var near = Foreign(10u, new Vector3d(300, 0, 0), name: "Near");
            var targeted = Foreign(20u, new Vector3d(1500, 0, 0), name: "Targeted");
            var far = Foreign(30u, new Vector3d(5000, 0, 0), name: "Far");
            var candidates = new List<RecordingAnchorCandidate> { far, targeted, near };
            double range = AnchorDetector.RelativeEntryDistance;

            var byTarget = PickAt(false, candidates, 20u, 0u, range);
            Assert.True(byTarget.found);
            Assert.Equal(20u, byTarget.candidate.DiagnosticPid);
            Assert.Equal("stock-target", byTarget.rule);

            // The stock target outside the range does not win; the nearest does.
            var targetOutOfRange = PickAt(false, candidates, 30u, 0u, range);
            Assert.Equal(10u, targetOutOfRange.candidate.DiagnosticPid);
            Assert.Equal("nearest", targetOutOfRange.rule);
            Assert.Equal(300.0, targetOutOfRange.distance, 6);

            // The current foreign anchor holds while in range (no flap to a nearer station).
            var held = PickAt(false, candidates, 0u, 20u, AnchorDetector.RelativeExitDistance);
            Assert.Equal(20u, held.candidate.DiagnosticPid);
            Assert.Equal("current", held.rule);

            // Nothing in range: no pick.
            var none = PickAt(false, new List<RecordingAnchorCandidate> { far }, 0u, 0u, range);
            Assert.False(none.found);
            Assert.Equal("out-of-range", none.rule);

            // Equal distance: the lower pid wins, whatever the order.
            var tieA = Foreign(41u, new Vector3d(0, 500, 0));
            var tieB = Foreign(40u, new Vector3d(500, 0, 0));
            Assert.Equal(40u, PickAt(false, new List<RecordingAnchorCandidate> { tieA, tieB }, 0u, 0u, range).candidate.DiagnosticPid);
            Assert.Equal(40u, PickAt(false, new List<RecordingAnchorCandidate> { tieB, tieA }, 0u, 0u, range).candidate.DiagnosticPid);
        }

        [Fact]
        public void LandedForeign_Refused()
        {
            Assert.False(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                true, false, false, VesselType.Base, Vessel.Situations.LANDED));
            Assert.False(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                true, false, false, VesselType.Ship, Vessel.Situations.SPLASHED));
            Assert.False(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                true, false, false, VesselType.Ship, Vessel.Situations.PRELAUNCH));
            Assert.True(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                true, false, false, VesselType.Station, Vessel.Situations.ORBITING));
            Assert.True(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                true, false, false, VesselType.Ship, Vessel.Situations.SUB_ORBITAL));
        }

        [Fact]
        public void GhostOrDrone_Refused()
        {
            Assert.False(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                true, false, true, VesselType.Station, Vessel.Situations.ORBITING));
            Assert.False(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                false, false, false, VesselType.Station, Vessel.Situations.ORBITING));
            Assert.False(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                true, true, false, VesselType.Station, Vessel.Situations.ORBITING));
            foreach (VesselType t in new[] { VesselType.Debris, VesselType.EVA, VesselType.SpaceObject, VesselType.Flag })
                Assert.False(ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                    true, false, false, t, Vessel.Situations.ORBITING));
        }

        [Fact]
        public void ClassifyLiveVessel_OnlyAVesselOutsideTheTreeIsForeign()
        {
            var treeRecordings = new Dictionary<string, Recording>
            {
                ["own"] = new Recording { RecordingId = "own", VesselPersistentId = 500u, RecordedVesselGuid = OtherGuid },
            };
            var background = new HashSet<uint> { 600u };

            Assert.Null(ForeignAnchorSelection.ClassifyLiveVessel(StationPid, StationGuid, 1u, background, treeRecordings));
            Assert.Equal(ForeignAnchorSelection.ReasonNoPid,
                ForeignAnchorSelection.ClassifyLiveVessel(0u, StationGuid, 1u, background, treeRecordings));
            Assert.Equal(ForeignAnchorSelection.ReasonFocus,
                ForeignAnchorSelection.ClassifyLiveVessel(1u, StationGuid, 1u, background, treeRecordings));
            Assert.Equal(ForeignAnchorSelection.ReasonBackgroundMember,
                ForeignAnchorSelection.ClassifyLiveVessel(600u, StationGuid, 1u, background, treeRecordings));
            // Same pid, same (or unknown) launch: the tree's own vessel.
            Assert.Equal(ForeignAnchorSelection.ReasonTreeRecording,
                ForeignAnchorSelection.ClassifyLiveVessel(500u, OtherGuid, 1u, background, treeRecordings));
            Assert.Equal(ForeignAnchorSelection.ReasonTreeRecording,
                ForeignAnchorSelection.ClassifyLiveVessel(500u, null, 1u, background, treeRecordings));
            // Same baked pid, a different launch: another mission's vessel (persistentId is craft-baked).
            Assert.Null(ForeignAnchorSelection.ClassifyLiveVessel(500u, StationGuid, 1u, background, treeRecordings));
        }

        // --- Own split products are never foreign (review finding 1) ---

        private const uint ChaserPid = 111u;
        private const string ChaserGuid = "aaaabbbbccccddddeeeeffff00001111";
        private const string StageGuid = "22223333444455556666777788889999";

        /// <summary>A recorder-side evidence the way a scan fills it: the chaser's parts
        /// (pids 1..6) observed, nothing pending.</summary>
        private static OwnSplitEvidence ChaserEvidence()
        {
            var evidence = new OwnSplitEvidence
            {
                RecordedVesselPid = ChaserPid,
                RecordedVesselGuid = ChaserGuid,
            };
            evidence.ObserveRecordedVesselParts(ChaserPid, new List<uint> { 1u, 2u, 3u, 4u, 5u, 6u });
            return evidence;
        }

        private static Dictionary<string, Recording> ChaserTree()
        {
            return new Dictionary<string, Recording>
            {
                ["chaser"] = new Recording { RecordingId = "chaser", VesselPersistentId = ChaserPid, RecordedVesselGuid = ChaserGuid },
            };
        }

        // catches: a stage with a probe core that just decoupled in orbit (fresh pid, fresh
        // guid, in neither the background map nor the tree until CreateSplitBranch runs) being
        // taken as a foreign anchor, in whichever order Update and the physics scan run.
        [Fact]
        public void DecoupleInOrbit_TheNewStageIsNeverForeign()
        {
            OwnSplitEvidence evidence = ChaserEvidence();
            // The split already happened: the chaser now has parts 1..3, the stage 4..6.
            Assert.True(evidence.NeedsPartRefresh(ChaserPid, 3));
            Assert.Equal(0, evidence.ObserveRecordedVesselParts(ChaserPid, new List<uint> { 1u, 2u, 3u }));
            var background = new HashSet<uint>();
            var stageParts = new List<uint> { 4u, 5u, 6u };

            // Part lineage alone (no decouple callback seen, no joint break pending).
            Assert.Equal(ForeignAnchorSelection.ReasonOwnSplitParts,
                ForeignAnchorSelection.ClassifyLiveVessel(900u, StageGuid, ChaserPid, background, ChaserTree(),
                    stageParts, evidence));

            // The decouple callback alone (a lineage that never saw the parts, e.g. a recorder
            // that started after the split): the origin chain reaches the recorded vessel.
            var freshEvidence = new OwnSplitEvidence
            {
                RecordedVesselPid = ChaserPid,
                RecordedVesselGuid = ChaserGuid,
                DecoupleOriginByNewPid = new Dictionary<uint, uint> { [900u] = ChaserPid },
            };
            Assert.Equal(ForeignAnchorSelection.ReasonDecoupleCreated,
                ForeignAnchorSelection.ClassifyLiveVessel(900u, StageGuid, ChaserPid, background, ChaserTree(),
                    stageParts, freshEvidence));

            // A pending split check alone refuses every newcomer.
            var pendingOnly = new OwnSplitEvidence { RecordedVesselPid = ChaserPid, SplitCheckPending = true };
            Assert.Equal(ForeignAnchorSelection.ReasonSplitPending,
                ForeignAnchorSelection.ClassifyLiveVessel(900u, StageGuid, ChaserPid, background, ChaserTree(),
                    stageParts, pendingOnly));

            // After CreateSplitBranch the stage is a background member, which wins.
            background.Add(900u);
            Assert.Equal(ForeignAnchorSelection.ReasonBackgroundMember,
                ForeignAnchorSelection.ClassifyLiveVessel(900u, StageGuid, ChaserPid, background, ChaserTree(),
                    stageParts, evidence));
        }

        // catches: a piece undocking from the recorded vessel (the tree's own dock earlier in
        // the flight) read as foreign: KSP gives it a fresh guid, and it may restore a pid a
        // tree recording carries, so neither the pid rule nor the guid rule alone holds it.
        [Fact]
        public void UndockFromOwnTree_TheUndockedPieceIsNeverForeign()
        {
            OwnSplitEvidence evidence = ChaserEvidence();
            // The tree docked the module (parts 7, 8) earlier: the lineage grew.
            Assert.True(evidence.NeedsPartRefresh(ChaserPid, 8));
            Assert.Equal(2, evidence.ObserveRecordedVesselParts(ChaserPid, new List<uint> { 1u, 2u, 3u, 4u, 5u, 6u, 7u, 8u }));
            // Undock: the module leaves with its own parts, a restored pid and a fresh guid.
            evidence.ObserveRecordedVesselParts(ChaserPid, new List<uint> { 1u, 2u, 3u, 4u, 5u, 6u });
            var tree = ChaserTree();
            tree["module"] = new Recording { RecordingId = "module", VesselPersistentId = 777u, RecordedVesselGuid = OtherGuid };

            Assert.Equal(ForeignAnchorSelection.ReasonOwnSplitParts,
                ForeignAnchorSelection.ClassifyLiveVessel(777u, StageGuid, ChaserPid, new HashSet<uint>(), tree,
                    new List<uint> { 7u, 8u }, evidence));

            // Without the lineage the pid + fresh guid alone would have passed (the old rule).
            Assert.Null(ForeignAnchorSelection.ClassifyLiveVessel(777u, StageGuid, ChaserPid, new HashSet<uint>(), tree));

            // The same launch identity (an undock re-keys the ship; a link row or an equal
            // guid) refuses too, even with no part overlap.
            Assert.Equal(ForeignAnchorSelection.ReasonSameLaunch,
                ForeignAnchorSelection.ClassifyLiveVessel(778u, OtherGuid, ChaserPid, new HashSet<uint>(), tree,
                    new List<uint> { 99u }, evidence));
            Assert.Equal(ForeignAnchorSelection.ReasonSameLaunch,
                ForeignAnchorSelection.ClassifyLiveVessel(779u, ChaserGuid.ToUpperInvariant(), ChaserPid,
                    new HashSet<uint>(), new Dictionary<string, Recording>(), new List<uint> { 99u }, evidence));
        }

        // catches: the split refusals swallowing a real station: no shared part, its own
        // launch, a decouple of ITS OWN pieces, and the current foreign anchor during a
        // pending split check all stay foreign.
        [Fact]
        public void ForeignStation_StaysForeignThroughOwnSplitEvidence()
        {
            OwnSplitEvidence evidence = ChaserEvidence();
            evidence.DecoupleOriginByNewPid = new Dictionary<uint, uint>
            {
                [StationPid] = 4242u,   // the station itself came off another vessel once
                [4242u] = 4241u,
            };
            var stationParts = new List<uint> { 1001u, 1002u, 1003u };

            Assert.Null(ForeignAnchorSelection.ClassifyLiveVessel(StationPid, StationGuid, ChaserPid,
                new HashSet<uint>(), ChaserTree(), stationParts, evidence));

            evidence.SplitCheckPending = true;
            evidence.CurrentForeignPid = StationPid;
            Assert.Null(ForeignAnchorSelection.ClassifyLiveVessel(StationPid, StationGuid, ChaserPid,
                new HashSet<uint>(), ChaserTree(), stationParts, evidence));
            evidence.CurrentForeignPid = 0u;
            Assert.Equal(ForeignAnchorSelection.ReasonSplitPending,
                ForeignAnchorSelection.ClassifyLiveVessel(StationPid, StationGuid, ChaserPid,
                    new HashSet<uint>(), ChaserTree(), stationParts, evidence));
        }

        [Fact]
        public void CameOffOwnDecouple_WalksTheOriginChain()
        {
            var origins = new Dictionary<uint, uint> { [3u] = 2u, [2u] = ChaserPid, [20u] = 30u, [30u] = 20u, [40u] = 600u };
            var background = new HashSet<uint> { 600u };
            Assert.True(ForeignAnchorSelection.CameOffOwnDecouple(3u, ChaserPid, background, origins));
            Assert.True(ForeignAnchorSelection.CameOffOwnDecouple(2u, ChaserPid, background, origins));
            Assert.True(ForeignAnchorSelection.CameOffOwnDecouple(40u, ChaserPid, background, origins)); // off a background member
            Assert.False(ForeignAnchorSelection.CameOffOwnDecouple(20u, ChaserPid, background, origins)); // a cycle, never ours
            Assert.False(ForeignAnchorSelection.CameOffOwnDecouple(5u, ChaserPid, background, origins));  // no origin recorded
            Assert.False(ForeignAnchorSelection.CameOffOwnDecouple(3u, ChaserPid, background, null));
        }

        [Fact]
        public void OwnSplitEvidence_LineageOnlyGrows_RefreshOnCountOrVesselChange()
        {
            var evidence = new OwnSplitEvidence();
            Assert.True(evidence.NeedsPartRefresh(ChaserPid, 0));
            Assert.Equal(3, evidence.ObserveRecordedVesselParts(ChaserPid, new List<uint> { 1u, 0u, 2u, 3u }));
            Assert.Equal(3, evidence.RecordedVesselPartCount);
            Assert.False(evidence.NeedsPartRefresh(ChaserPid, 4));
            Assert.True(evidence.NeedsPartRefresh(ChaserPid, 2));
            Assert.True(evidence.NeedsPartRefresh(222u, 4));
            Assert.Equal(0, evidence.ObserveRecordedVesselParts(ChaserPid, new List<uint> { 1u }));
            Assert.True(evidence.WasRecordedVesselPart(3u));
            Assert.False(evidence.WasRecordedVesselPart(0u));
        }

        [Fact]
        public void ForeignRefusalKey_IsComposedOncePerReason()
        {
            string a = FlightRecorder.ForeignRefusalKey(ForeignAnchorSelection.ReasonOwnSplitParts);
            Assert.Same(a, FlightRecorder.ForeignRefusalKey(ForeignAnchorSelection.ReasonOwnSplitParts));
            Assert.Equal("Anchor|foreign-anchor-refused|own-split-parts", a);
            Assert.NotEqual(a, FlightRecorder.ForeignRefusalKey(ForeignAnchorSelection.ReasonSplitPending));
        }

        [Fact]
        public void IsSameAnchor_ForeignByPidAndGuid_RecordingById()
        {
            Assert.True(ForeignAnchorSelection.IsSameAnchor(
                Foreign(StationPid, Vector3d.zero), Foreign(StationPid, new Vector3d(5, 0, 0))));
            Assert.True(ForeignAnchorSelection.IsSameAnchor(
                Foreign(StationPid, Vector3d.zero), Foreign(StationPid, Vector3d.zero, guid: null)));
            Assert.False(ForeignAnchorSelection.IsSameAnchor(
                Foreign(StationPid, Vector3d.zero), Foreign(StationPid, Vector3d.zero, guid: OtherGuid)));
            Assert.False(ForeignAnchorSelection.IsSameAnchor(
                Foreign(StationPid, Vector3d.zero), Foreign(7u, Vector3d.zero)));
            var recAnchor = new RecordingAnchorCandidate("rec-a", Vector3d.zero, Quaternion.identity,
                AnchorCandidateSource.Live, StationPid);
            Assert.False(ForeignAnchorSelection.IsSameAnchor(recAnchor, Foreign(StationPid, Vector3d.zero)));
            Assert.True(ForeignAnchorSelection.IsSameAnchor(recAnchor, new RecordingAnchorCandidate(
                "rec-a", Vector3d.zero, Quaternion.identity, AnchorCandidateSource.Ghost, 0u)));
        }

        // --- The recorder's section stamp ---

        private static FlightRecorder RecorderWithActiveRecording(out Recording active)
        {
            active = new Recording { RecordingId = "chaser", VesselPersistentId = 111u, TreeId = "tree-1" };
            var tree = new RecordingTree { Id = "tree-1", RootRecordingId = "chaser", ActiveRecordingId = "chaser" };
            tree.AddOrReplaceRecording(active);
            return new FlightRecorder { ActiveTree = tree };
        }

        private static void AddFrames(FlightRecorder r, double ut0, double ut1)
        {
            TrackSection open = r.CurrentTrackSectionForTesting;
            open.frames.Add(new TrajectoryPoint { ut = ut0, latitude = 10, longitude = 0, altitude = 0, bodyName = "Kerbin" });
            open.frames.Add(new TrajectoryPoint { ut = ut1, latitude = 9, longitude = 0, altitude = 0, bodyName = "Kerbin" });
            open.bodyFixedFrames.Add(new TrajectoryPoint { ut = ut0, latitude = -0.04, longitude = -74.5, altitude = 80000, bodyName = "Kerbin" });
            open.bodyFixedFrames.Add(new TrajectoryPoint { ut = ut1, latitude = -0.04, longitude = -74.4, altitude = 80000, bodyName = "Kerbin" });
        }

        [Fact]
        public void SectionCarriesPidAndBothSurfaces_EntryNotedWhenTheSectionPersists()
        {
            FlightRecorder r = RecorderWithActiveRecording(out Recording active);
            r.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, 8900.0);
            r.SetCurrentRecordingAnchorForTesting(Foreign(StationPid, new Vector3d(80, 0, 0)), 80.0);

            r.ApplyCurrentRecordingAnchorToCurrentTrackSectionForTesting();

            TrackSection section = r.CurrentTrackSectionForTesting;
            Assert.Equal(ReferenceFrame.Relative, section.referenceFrame);
            Assert.Equal(StationPid, section.anchorVesselId);
            Assert.Null(section.anchorRecordingId);
            Assert.NotNull(section.frames);
            Assert.NotNull(section.bodyFixedFrames);
            Assert.True(ForeignAnchorSection.IsForeignAnchored(section, active.LoopAnchorVesselId));
            // Stamped, not yet persisted: no entry.
            Assert.Null(active.ForeignAnchors);

            AddFrames(r, 8900.0, 8902.0);
            r.ApplyCurrentRecordingAnchorToCurrentTrackSectionForTesting();
            r.CloseCurrentTrackSection(8902.0);

            Assert.Single(r.TrackSections);
            Assert.NotNull(active.ForeignAnchors);
            ForeignAnchorRecord entry = Assert.Single(active.ForeignAnchors);
            Assert.Equal(StationPid, entry.Pid);
            Assert.Equal(StationGuid, entry.Guid);
            Assert.Equal("Station", entry.Name);
            Assert.Equal(8900.0, entry.FirstUT);
            Assert.Contains(logLines, l => l.Contains("[Anchor]") && l.Contains("Foreign anchor noted: recordingId=chaser")
                && l.Contains("pid=" + StationPid) && l.Contains("firstUT=8900.00"));

            // An environment split copies the pid onto the next section; when that one
            // persists the entry is neither duplicated nor logged again.
            int noted = logLines.FindAll(l => l.Contains("Foreign anchor noted")).Count;
            r.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, 8902.0);
            r.ApplyCurrentRecordingAnchorToCurrentTrackSectionForTesting();
            AddFrames(r, 8902.0, 8904.0);
            r.CloseCurrentTrackSection(8904.0);
            Assert.Equal(2, r.TrackSections.Count);
            Assert.Single(active.ForeignAnchors);
            Assert.Equal(noted, logLines.FindAll(l => l.Contains("Foreign anchor noted")).Count);
        }

        // catches (review): the FOREIGN_ANCHOR entry was noted when the section was stamped,
        // before any frame, so a section dropped at close as payload-free left an entry that no
        // section names.
        [Fact]
        public void DroppedForeignSection_LeavesNoEntry()
        {
            FlightRecorder r = RecorderWithActiveRecording(out Recording active);
            r.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, 8900.0);
            r.SetCurrentRecordingAnchorForTesting(Foreign(StationPid, new Vector3d(80, 0, 0)), 80.0);
            r.ApplyCurrentRecordingAnchorToCurrentTrackSectionForTesting();

            r.CloseCurrentTrackSection(8900.2);

            Assert.Empty(r.TrackSections);
            Assert.Null(active.ForeignAnchors);
            Assert.Contains(logLines, l => l.Contains("[Anchor]") && l.Contains("Foreign anchor not noted: section dropped")
                && l.Contains("pid=" + StationPid));
        }

        [Fact]
        public void ResolveForeignAnchorCandidateForSection_PrefersTheStampedIdentity()
        {
            RecordingAnchorCandidate stamped = Foreign(StationPid, Vector3d.zero);
            RecordingAnchorCandidate current = Foreign(42u, Vector3d.zero, guid: OtherGuid, name: "Other");

            RecordingAnchorCandidate a = FlightRecorder.ResolveForeignAnchorCandidateForSection(StationPid, stamped, current, true);
            Assert.Equal(StationGuid, a.ForeignGuid);
            RecordingAnchorCandidate b = FlightRecorder.ResolveForeignAnchorCandidateForSection(42u, stamped, current, true);
            Assert.Equal(OtherGuid, b.ForeignGuid);
            RecordingAnchorCandidate c = FlightRecorder.ResolveForeignAnchorCandidateForSection(77u, stamped, current, true);
            Assert.True(c.IsForeign);
            Assert.Equal(77u, c.DiagnosticPid);
            Assert.Null(c.ForeignGuid);
        }

        [Fact]
        public void RecordingAnchor_StampsIdAndClearsPid()
        {
            FlightRecorder r = RecorderWithActiveRecording(out Recording active);
            r.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, 100.0);
            r.SetCurrentRecordingAnchorForTesting(new RecordingAnchorCandidate(
                "peer-rec", Vector3d.zero, Quaternion.identity, AnchorCandidateSource.Live, 222u), 50.0);

            r.ApplyCurrentRecordingAnchorToCurrentTrackSectionForTesting();

            TrackSection section = r.CurrentTrackSectionForTesting;
            Assert.Equal("peer-rec", section.anchorRecordingId);
            Assert.Equal(0u, section.anchorVesselId);
            Assert.Null(active.ForeignAnchors);
        }

        // --- Codec ---

        private static string Describe(ConfigNode node)
        {
            var parts = new List<string>();
            for (int i = 0; i < node.values.Count; i++)
                parts.Add(node.values[i].name + "=" + node.values[i].value);
            for (int i = 0; i < node.nodes.Count; i++)
                parts.Add("{" + node.nodes[i].name + ":" + Describe(node.nodes[i]) + "}");
            return string.Join("|", parts);
        }

        [Fact]
        public void ForeignAnchorNode_RoundTrips()
        {
            var rec = new Recording { RecordingId = "fa-roundtrip", VesselName = "Kerbal X" };
            ForeignAnchorList.AddOrKeep(ref rec.ForeignAnchors, StationPid, StationGuid, "Kerbin Station", 8836.123456789);
            ForeignAnchorList.AddOrKeep(ref rec.ForeignAnchors, 42u, null, null, 9000.5);
            var node = new ConfigNode("RECORDING");

            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);

            ConfigNode[] faNodes = node.GetNodes(ForeignAnchorList.NodeName);
            Assert.Equal(2, faNodes.Length);
            Assert.Equal("3620499050", faNodes[0].GetValue("pid"));
            Assert.Equal(StationGuid, faNodes[0].GetValue("guid"));
            Assert.Equal("Kerbin Station", faNodes[0].GetValue("name"));
            Assert.Null(faNodes[1].GetValue("guid"));
            Assert.Null(faNodes[1].GetValue("name"));

            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, loaded);

            Assert.Equal(2, loaded.ForeignAnchors.Count);
            Assert.Equal(StationPid, loaded.ForeignAnchors[0].Pid);
            Assert.Equal(StationGuid, loaded.ForeignAnchors[0].Guid);
            Assert.Equal("Kerbin Station", loaded.ForeignAnchors[0].Name);
            Assert.Equal(8836.123456789, loaded.ForeignAnchors[0].FirstUT);
            Assert.Equal(42u, loaded.ForeignAnchors[1].Pid);
            Assert.Null(loaded.ForeignAnchors[1].Guid);
            Assert.Null(loaded.ForeignAnchors[1].Name);
            Assert.Equal(9000.5, loaded.ForeignAnchors[1].FirstUT);
        }

        [Fact]
        public void ForeignAnchorNode_FirstUTIsCultureInvariant()
        {
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                var node = new ConfigNode("RECORDING");
                ForeignAnchorList.Serialize(node, new List<ForeignAnchorRecord>
                {
                    new ForeignAnchorRecord { Pid = 5u, FirstUT = 1234.5 },
                });
                Assert.Equal("1234.5", node.GetNode(ForeignAnchorList.NodeName).GetValue("firstUT"));
                List<ForeignAnchorRecord> back = ForeignAnchorList.Deserialize(node, "x");
                Assert.Equal(1234.5, back[0].FirstUT);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void ForeignAnchorNode_UnreadablePidSkippedWithOneWarn()
        {
            var node = new ConfigNode("RECORDING");
            node.AddNode(ForeignAnchorList.NodeName).AddValue("pid", "not-a-number");
            node.AddNode(ForeignAnchorList.NodeName).AddValue("pid", "0");
            ConfigNode good = node.AddNode(ForeignAnchorList.NodeName);
            good.AddValue("pid", "77");

            List<ForeignAnchorRecord> back = ForeignAnchorList.Deserialize(node, "rec-bad");

            ForeignAnchorRecord only = Assert.Single(back);
            Assert.Equal(77u, only.Pid);
            Assert.Equal(0.0, only.FirstUT);
            Assert.Single(logLines.FindAll(l => l.Contains("[WARN]") && l.Contains("rec-bad")
                && l.Contains("2 unreadable FOREIGN_ANCHOR")));
        }

        [Fact]
        public void NoNode_WhenNoForeignAnchor_ByteIdentical()
        {
            var withNull = new Recording { RecordingId = "same-id", VesselName = "Kerbal X" };
            var withEmpty = new Recording
            {
                RecordingId = "same-id", VesselName = "Kerbal X",
                ForeignAnchors = new List<ForeignAnchorRecord>(),
            };
            var nullNode = new ConfigNode("RECORDING");
            var emptyNode = new ConfigNode("RECORDING");

            RecordingTreeRecordCodec.SaveRecordingInto(nullNode, withNull);
            RecordingTreeRecordCodec.SaveRecordingInto(emptyNode, withEmpty);

            Assert.Null(nullNode.GetNode(ForeignAnchorList.NodeName));
            Assert.Null(emptyNode.GetNode(ForeignAnchorList.NodeName));
            Assert.Equal(Describe(nullNode), Describe(emptyNode));
            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(nullNode, loaded);
            Assert.Null(loaded.ForeignAnchors);
        }

        [Fact]
        public void RecordingBuilder_WritesForeignAnchorsThroughTheProductionCodec()
        {
            ConfigNode node = new RecordingBuilder("Kerbal X")
                .WithForeignAnchor(StationPid, StationGuid, "Station", 8836.25)
                .BuildV3Metadata();

            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, loaded);

            ForeignAnchorRecord entry = Assert.Single(loaded.ForeignAnchors);
            Assert.Equal(StationPid, entry.Pid);
            Assert.Equal(StationGuid, entry.Guid);
        }

        [Fact]
        public void DeepClone_CopiesForeignAnchorsIndependently()
        {
            var rec = new Recording { RecordingId = "clone-src" };
            ForeignAnchorList.AddOrKeep(ref rec.ForeignAnchors, StationPid, StationGuid, "Station", 1.0);

            Recording clone = Recording.DeepClone(rec);
            clone.ForeignAnchors.Clear();

            Assert.Single(rec.ForeignAnchors);
        }

        [Fact]
        public void PidOnlySection_RoundTripsThroughTheBinarySidecar()
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-foreign-anchor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var rel = new TrajectoryPoint { ut = 100.0, latitude = 1, longitude = 2, altitude = 3, bodyName = "Kerbin", rotation = Quaternion.identity };
                var rel2 = rel; rel2.ut = 101.0;
                var abs = new TrajectoryPoint { ut = 100.0, latitude = -0.04, longitude = -74.5, altitude = 80000, bodyName = "Kerbin", rotation = Quaternion.identity };
                var abs2 = abs; abs2.ut = 101.0;
                var rec = new Recording
                {
                    RecordingId = "foreign-sidecar",
                    RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                    VesselName = "Chaser",
                };
                rec.Points.Add(rel);
                rec.Points.Add(rel2);
                rec.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.ExoBallistic,
                    referenceFrame = ReferenceFrame.Relative,
                    source = TrackSectionSource.Active,
                    startUT = 100.0,
                    endUT = 101.0,
                    anchorVesselId = StationPid,
                    anchorRecordingId = null,
                    frames = new List<TrajectoryPoint> { rel, rel2 },
                    bodyFixedFrames = new List<TrajectoryPoint> { abs, abs2 },
                    checkpoints = new List<OrbitSegment>(),
                });
                string path = Path.Combine(dir, "foreign.prec");

                TrajectorySidecarBinary.Write(path, rec, sidecarEpoch: 1);
                Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
                var restored = new Recording();
                TrajectorySidecarBinary.Read(path, restored, probe);

                TrackSection section = Assert.Single(restored.TrackSections);
                Assert.Equal(StationPid, section.anchorVesselId);
                Assert.True(string.IsNullOrEmpty(section.anchorRecordingId));
                Assert.Equal(2, section.bodyFixedFrames.Count);
                Assert.True(ForeignAnchorSection.IsForeignAnchored(section, restored.LoopAnchorVesselId));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }

        // --- List helpers ---

        [Fact]
        public void AddOrKeep_FillsAnUnknownGuidAndKeepsADifferentLaunchApart()
        {
            List<ForeignAnchorRecord> list = null;
            Assert.True(ForeignAnchorList.AddOrKeep(ref list, StationPid, null, "Station", 10.0));
            Assert.True(ForeignAnchorList.AddOrKeep(ref list, StationPid, StationGuid, "Station", 20.0));
            Assert.Single(list);
            Assert.Equal(StationGuid, list[0].Guid);
            Assert.Equal(10.0, list[0].FirstUT);
            Assert.False(ForeignAnchorList.AddOrKeep(ref list, StationPid, StationGuid, "Station", 30.0));
            Assert.True(ForeignAnchorList.AddOrKeep(ref list, StationPid, OtherGuid, "Other launch", 40.0));
            Assert.Equal(2, list.Count);
            Assert.False(ForeignAnchorList.AddOrKeep(ref list, 0u, StationGuid, "none", 0.0));

            // A section names its entry by first use.
            Assert.True(ForeignAnchorList.TryFind(list, StationPid, 35.0, out ForeignAnchorRecord early));
            Assert.Equal(StationGuid, early.Guid);
            Assert.True(ForeignAnchorList.TryFind(list, StationPid, 45.0, out ForeignAnchorRecord late));
            Assert.Equal(OtherGuid, late.Guid);
            Assert.True(ForeignAnchorList.TryFind(list, StationPid, 5.0, out ForeignAnchorRecord before));
            Assert.Equal(StationGuid, before.Guid);
            Assert.False(ForeignAnchorList.TryFind(list, 9u, 5.0, out _));
        }

        [Fact]
        public void SetsEqual_IgnoresOrderNameAndFirstUse()
        {
            var a = new List<ForeignAnchorRecord>
            {
                new ForeignAnchorRecord { Pid = 1u, Guid = StationGuid, Name = "A", FirstUT = 1 },
                new ForeignAnchorRecord { Pid = 2u, Guid = null, FirstUT = 2 },
            };
            var b = new List<ForeignAnchorRecord>
            {
                new ForeignAnchorRecord { Pid = 2u, Guid = null, FirstUT = 9 },
                new ForeignAnchorRecord { Pid = 1u, Guid = StationGuid.ToUpperInvariant(), Name = "B", FirstUT = 7 },
            };
            Assert.True(ForeignAnchorList.SetsEqual(a, b));
            Assert.True(ForeignAnchorList.SetsEqual(null, new List<ForeignAnchorRecord>()));
            Assert.False(ForeignAnchorList.SetsEqual(a, null));
            b[1] = new ForeignAnchorRecord { Pid = 1u, Guid = OtherGuid };
            Assert.False(ForeignAnchorList.SetsEqual(a, b));
        }

        // --- Optimizer ---

        private static Recording MergeableSegment(int chainIndex, double startUT, double endUT)
        {
            return new Recording
            {
                RecordingId = "seg-" + chainIndex,
                ChainId = "chain-fa",
                ChainIndex = chainIndex,
                ChainBranch = 0,
                SegmentPhase = "exo",
                SegmentBodyName = "Kerbin",
                LoopPlayback = false,
                PlaybackEnabled = true,
                Hidden = false,
                LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel,
                LoopAnchorVesselId = 0,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
            };
        }

        // The frozen merge conditions (CanAutoMerge, SplitRulePins/unversioned-members.txt)
        // know nothing of foreign anchors; the refusal sits in the merge pass.
        [Fact]
        public void MergePass_RefusesDifferentForeignAnchors_CanAutoMergeUntouched()
        {
            Recording a = MergeableSegment(0, 17000, 17060);
            Recording b = MergeableSegment(1, 17060, 17120);
            Assert.False(CommittedListOptimizer.ForeignAnchorsRefuseMerge(a, b));

            ForeignAnchorList.AddOrKeep(ref b.ForeignAnchors, StationPid, StationGuid, "Station", 17070);
            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
            Assert.True(CommittedListOptimizer.ForeignAnchorsRefuseMerge(a, b));

            var recs = new List<Recording> { a, b, MergeableSegment(2, 17120, 17180), MergeableSegment(3, 17180, 17240) };
            recs[2].RecordingId = "seg-2";
            recs[3].RecordingId = "seg-3";
            var candidates = new List<(int, int)> { (0, 1), (2, 3) };
            HashSet<string> heldForRoutes = null;
            HashSet<string> heldForForeign = null;
            Assert.Equal(1, CommittedListOptimizer.ChooseMergeCandidateIndex(
                candidates, recs, null, ref heldForRoutes, ref heldForForeign));
            Assert.Null(heldForRoutes);
            string held = Assert.Single(heldForForeign);
            Assert.Contains("seg-0", held);
            Assert.Contains(StationPid.ToString(), held);

            ForeignAnchorList.AddOrKeep(ref a.ForeignAnchors, StationPid, StationGuid, "Station", 17010);
            Assert.False(CommittedListOptimizer.ForeignAnchorsRefuseMerge(a, b));
            Assert.Equal(0, CommittedListOptimizer.ChooseMergeCandidateIndex(
                candidates, recs, null, ref heldForRoutes, ref heldForForeign));
        }

        private static TrackSection Section(double start, double end, ReferenceFrame frame, uint anchorPid = 0u)
        {
            return new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = frame,
                startUT = start,
                endUT = end,
                anchorVesselId = anchorPid,
                frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = start }, new TrajectoryPoint { ut = end } },
                bodyFixedFrames = frame == ReferenceFrame.Relative
                    ? new List<TrajectoryPoint> { new TrajectoryPoint { ut = start }, new TrajectoryPoint { ut = end } }
                    : null,
                checkpoints = new List<OrbitSegment>(),
            };
        }

        [Fact]
        public void SplitAtSection_EachHalfKeepsTheForeignAnchorsItsSectionsName()
        {
            var rec = new Recording { RecordingId = "split-fa", ExplicitStartUT = 0.0, ExplicitEndUT = 30.0, ChainId = "c" };
            rec.TrackSections.Add(Section(0.0, 15.0, ReferenceFrame.Absolute));
            rec.TrackSections.Add(Section(15.0, 30.0, ReferenceFrame.Relative, StationPid));
            rec.Points.Add(new TrajectoryPoint { ut = 0.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 15.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 30.0 });
            ForeignAnchorList.AddOrKeep(ref rec.ForeignAnchors, StationPid, StationGuid, "Station", 15.0);

            Recording second = RecordingOptimizer.SplitAtSection(rec, sectionIndex: 1);

            Assert.NotNull(second);
            Assert.Null(rec.ForeignAnchors);
            ForeignAnchorRecord kept = Assert.Single(second.ForeignAnchors);
            Assert.Equal(StationPid, kept.Pid);
        }

        [Fact]
        public void MergePassUnion_JoinsTheForeignAnchors_MergeIntoUntouched()
        {
            Recording target = MergeableSegment(0, 0, 10);
            Recording absorbed = MergeableSegment(1, 10, 20);
            ForeignAnchorList.AddOrKeep(ref target.ForeignAnchors, 7u, null, "A", 1.0);
            ForeignAnchorList.AddOrKeep(ref absorbed.ForeignAnchors, 7u, null, "A", 11.0);
            ForeignAnchorList.AddOrKeep(ref absorbed.ForeignAnchors, StationPid, StationGuid, "Station", 12.0);

            List<ForeignAnchorRecord> union = ForeignAnchorList.Union(target.ForeignAnchors, absorbed.ForeignAnchors);

            Assert.Equal(2, union.Count);
            Assert.Equal(1.0, union[0].FirstUT);
            Assert.Equal(StationPid, union[1].Pid);
            Assert.Single(target.ForeignAnchors); // inputs untouched

            // The frozen MergeInto leaves the list alone; the pass's own step unions it.
            RecordingOptimizer.MergeInto(target, absorbed);
            Assert.Single(target.ForeignAnchors);
            CommittedListOptimizer.UnionForeignAnchorsAfterOptimizationMerge(target, absorbed);
            Assert.True(ForeignAnchorList.SetsEqual(union, target.ForeignAnchors));
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]") && l.Contains("foreign anchors of 'seg-1' joined 'seg-0'"));

            // No entry on the absorbed row: nothing changes, nothing logged.
            int lines = logLines.Count;
            CommittedListOptimizer.UnionForeignAnchorsAfterOptimizationMerge(target, MergeableSegment(2, 20, 30));
            Assert.Equal(2, target.ForeignAnchors.Count);
            Assert.Equal(lines, logLines.Count);
        }
    }
}
