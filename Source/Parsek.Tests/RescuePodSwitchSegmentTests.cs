using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// RSQ-5 2026-11-30_2335: stock completes the usual rescue at the map Switch-To onto the
    /// stranded pod, and that switch makes the pod a standalone switch segment of the live tree
    /// (`parentRecId=&lt;standalone&gt;`), whose tip the in-flight commit adoption-stamps with the
    /// pod's own pid. The plain rewind then stripped the pod from its save as a vessel the
    /// tree's replay re-produces (`strip spawned pid=2740906688 of 'Rayvan's Shipwreck' ... via
    /// holder-replays`, `held=0`, `rescueClaims=0`), so nothing held it and the rescued kerbal
    /// was promoted aboard no vessel. The pod existed before the tree, like a vessel adopted by
    /// inventory transfer or a board: it stays in the rewind save, the hold holds it for the
    /// segment that flies it, and the segment's ghost and tip spawn bring it back.
    /// </summary>
    [Collection("Sequential")]
    public class RescuePodSwitchSegmentTests : IDisposable
    {
        private const uint FleaPid = 2905720181u;
        private const string FleaGuid = "11111111111111111111111111111111";
        private const uint PodPid = 2740906688u;
        private const string PodGuid = "22222222222222222222222222222222";
        private const double RewindTargetUT = 100.0;
        private const double SwitchUT = 115.0;
        private const double EvaUT = 120.0;
        private const double AdjustedUT = RewindTargetUT - RecordingStore.RewindToLaunchLeadTimeSeconds;

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RescuePodSwitchSegmentTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            RewindVesselHold.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rpss_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            RewindVesselHold.ResetForTesting();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        private static Recording Rec(string id, string name, double startUT, double endUT, uint pid, string guid)
        {
            return new Recording
            {
                RecordingId = id, VesselName = name, TreeId = "treeF",
                ExplicitStartUT = startUT, ExplicitEndUT = endUT,
                VesselPersistentId = pid, RecordedVesselGuid = guid,
            };
        }

        /// <summary>
        /// RSQ-5's tree: the Flea's root, the pod's standalone switch segment (the switch, then
        /// Rayvan's EVA split), and the pod's tip after the split, which ends in orbit and carries
        /// the commit's adoption stamp.
        /// </summary>
        private (RecordingTree tree, Recording flea, Recording segment, Recording podTip) BuildShape(
            string sessionId = "9fcaff40-0000-0000-0000-000000000000", bool podFlownEarlier = false,
            bool commit = true)
        {
            var flea = Rec("f111", "Jumping Flea", RewindTargetUT, 190.0, FleaPid, FleaGuid);
            var segment = Rec("14454bd7-fbf5-4405-841f-bb4cf9095264", "Rayvan's Shipwreck",
                SwitchUT, EvaUT, PodPid, PodGuid);
            segment.SwitchSegmentSessionId = sessionId;
            segment.ChildBranchPointId = "bpEva";
            var podTip = Rec("p333", "Rayvan's Shipwreck", EvaUT, 190.0, PodPid, PodGuid);
            podTip.ParentBranchPointId = "bpEva";
            podTip.SpawnedVesselPersistentId = PodPid;
            podTip.VesselSpawned = true;

            var tree = new RecordingTree { Id = "treeF", TreeName = "Jumping Flea", RootRecordingId = flea.RecordingId };
            tree.AddOrReplaceRecording(flea);
            tree.AddOrReplaceRecording(segment);
            tree.AddOrReplaceRecording(podTip);
            if (podFlownEarlier)
                tree.AddOrReplaceRecording(Rec("e444", "Rayvan's Shipwreck", RewindTargetUT, SwitchUT - 5, PodPid, PodGuid));
            var bp = new BranchPoint { Id = "bpEva", UT = EvaUT, Type = BranchPointType.EVA };
            bp.ParentRecordingIds.Add(segment.RecordingId);
            bp.ChildRecordingIds.Add(podTip.RecordingId);
            tree.BranchPoints.Add(bp);
            if (commit)
            {
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (var r in tree.Recordings.Values)
                    RecordingStore.AddRecordingWithTreeForTesting(r);
            }
            return (tree, flea, segment, podTip);
        }

        private static HashSet<string> MemberIds()
        {
            return ForeignInventoryTransfer.CollectForeignAdoptedVesselMemberRecordingIds(RecordingStore.CommittedTrees);
        }

        // ---- the predicate ----

        [Fact]
        public void Predicate_TheStandaloneSegmentOfAVesselTheTreeNeverFlew()
        {
            var shape = BuildShape(commit: false);
            Assert.True(ForeignInventoryTransfer.IsForeignSwitchSegment(shape.tree, shape.segment));
            // The tip after the EVA split has a parent branch point; the root is no switch segment.
            Assert.False(ForeignInventoryTransfer.IsForeignSwitchSegment(shape.tree, shape.podTip));
            Assert.False(ForeignInventoryTransfer.IsForeignSwitchSegment(shape.tree, shape.flea));
        }

        [Fact]
        public void Predicate_NoSessionStamp_IsNoSwitchSegment()
        {
            var shape = BuildShape(sessionId: null, commit: false);
            Assert.False(ForeignInventoryTransfer.IsForeignSwitchSegment(shape.tree, shape.segment));
        }

        [Fact]
        public void Predicate_AVesselTheTreeFlewBefore_IsNotForeign()
        {
            var shape = BuildShape(podFlownEarlier: true, commit: false);
            Assert.False(ForeignInventoryTransfer.IsForeignSwitchSegment(shape.tree, shape.segment));
        }

        [Fact]
        public void Members_IncludeTheForeignSwitchSegment_AndLogIt()
        {
            var shape = BuildShape();
            HashSet<string> ids = MemberIds();
            Assert.Contains(shape.segment.RecordingId, ids);
            Assert.DoesNotContain(shape.podTip.RecordingId, ids);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Foreign adoption members:") && l.Contains("foreignSwitchSegments=1"));
        }

        // ---- the strip scope ----

        [Fact]
        public void Scope_LeavesThePodInTheRewindSave()
        {
            var shape = BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, MemberIds());

            Assert.DoesNotContain(PodPid, scope.StripPids);
            Assert.DoesNotContain(PodPid, scope.KeptPids);
            Assert.Contains(PodPid, scope.ForeignAdoptedPids);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("leave spawned pid=" + PodPid)
                && l.Contains("a board / dock or a switch (member=" + shape.segment.RecordingId + ")"));
            Assert.DoesNotContain(logLines, l => l.Contains("strip spawned pid=" + PodPid));
        }

        [Fact]
        public void Control_WithoutTheSwitchSegmentMember_StripsThePod()
        {
            // The flown shape before the fix: the pod's tip replays, so its adopted pid is stripped.
            BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT,
                new HashSet<string>(StringComparer.Ordinal));
            Assert.Contains(PodPid, scope.StripPids);
            Assert.Contains(logLines, l => l.Contains("strip spawned pid=" + PodPid) && l.Contains("via holder-replays"));
        }

        [Fact]
        public void RewindToLaunch_ThePreLoadStripKeepsThePodInTheSave()
        {
            var shape = BuildShape();
            string sfs = Path.Combine(tempDir, "parsek_rw_rsq5.sfs");
            File.WriteAllText(sfs,
                "FLIGHTSTATE\n{\n  UT = " + RewindTargetUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
                "  VESSEL\n  {\n    name = Jumping Flea\n    persistentId = " + FleaPid + "\n  }\n" +
                "  VESSEL\n  {\n    name = Rayvan's Shipwreck\n    persistentId = " + PodPid + "\n  }\n}\n");

            RewindLauncher.PreProcessRewindSave(
                sfs, RewindSpawnScope.RewindOwnerStrip.FromNames(new HashSet<string> { "Jumping Flea" }),
                RewindSpawnScope.ResolveRewindStripSpawnedPids,
                RecordingStore.RewindToLaunchLeadTimeSeconds,
                ut => new HashSet<uint>());

            var pids = new List<string>();
            foreach (var v in ConfigNode.Load(sfs).GetNode("FLIGHTSTATE").GetNodes("VESSEL"))
                pids.Add(v.GetValue("persistentId"));
            Assert.Contains(PodPid.ToString(), pids);
            Assert.DoesNotContain(FleaPid.ToString(), pids);

            // The OnLoad launch-identity strip runs after the playback reset has zeroed the tip's
            // stamp, so it does not match the pod there; the pod survives that strip through the
            // rewind-quicksave whitelist, as for transfers and docks. The exclusion below only
            // pins that the switch segment and its tip are foreign-adoption members.
            var candidates = ForeignInventoryTransfer.ExcludeForeignAdoptions(
                RecordingStore.CollectAllCommittedRecordings(), MemberIds(), out int excluded);
            Assert.True(excluded >= 2);
            Assert.DoesNotContain(shape.segment, candidates);
            Assert.DoesNotContain(shape.podTip, candidates);
        }

        // ---- the hold ----

        private static ReFlyInvokeHold.ChangeClaim RescueClaim(double ut)
        {
            return new ReFlyInvokeHold.ChangeClaim
            {
                Pid = PodPid, LaunchGuid = PodGuid, UT = ut,
                RecordingId = "14454bd7-fbf5-4405-841f-bb4cf9095264", Kind = ReFlyInvokeHold.ClaimKindRescue,
            };
        }

        [Theory]
        [InlineData(SwitchUT)]        // the flown shape: the rescue at the switch itself
        [InlineData(SwitchUT - 3.0)]  // a rescue before the segment starts
        public void Classify_ThePodSegmentFliesIt_TheRescueClaimDoesNotTakeOver(double rescueUT)
        {
            var shape = BuildShape(commit: false);
            var survivors = new List<(uint pid, string guid)> { (PodPid, PodGuid) };
            var recordings = new List<Recording> { shape.flea, shape.segment, shape.podTip };

            List<ReFlyHoldEntry> held = ReFlyInvokeHold.Classify(
                survivors, null, recordings, new List<GameAction>(),
                new List<ReFlyInvokeHold.ChangeClaim> { RescueClaim(rescueUT) }, RewindTargetUT,
                null, out int matchedWithoutFuture, out _);

            ReFlyHoldEntry entry = Assert.Single(held);
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, entry.Evidence);
            Assert.Equal(SwitchUT, entry.FirstClaimUT);
            Assert.Contains(shape.segment.RecordingId, entry.FlyingRecordingIds);
            Assert.Contains(shape.podTip.RecordingId, entry.FlyingRecordingIds);
            Assert.Equal(0, matchedWithoutFuture);

            // The rescue release never spawns a second pod: the tip spawn brings it back.
            var hold = new RewindVesselHold.Hold { Entry = entry, VesselName = "Rayvan's Shipwreck", Snapshot = new ConfigNode("VESSEL") };
            Assert.False(RewindVesselHold.IsRescueHold(hold));
            Assert.False(RewindVesselHold.IsRescuePodDue(hold, 1000.0));
        }

        [Fact]
        public void Classify_NoRecordingFliesThePod_TheRescueClaimHoldsIt()
        {
            var survivors = new List<(uint pid, string guid)> { (PodPid, PodGuid) };
            List<ReFlyHoldEntry> held = ReFlyInvokeHold.Classify(
                survivors, null, new List<Recording>(), new List<GameAction>(),
                new List<ReFlyInvokeHold.ChangeClaim> { RescueClaim(SwitchUT) }, RewindTargetUT,
                null, out _, out _);
            ReFlyHoldEntry entry = Assert.Single(held);
            Assert.Equal(ReFlyInvokeHold.EvidenceRescue, entry.Evidence);
            Assert.Empty(entry.FlyingRecordingIds);
        }

        [Fact]
        public void TipSpawnClaim_IsResetByThePlaybackReset_BeforeTheHoldRuns()
        {
            // The plain rewind's OnLoad order: the playback reset (keeping only the holders the
            // strip scope kept as history) runs before ApplyRewindVesselHolds. The pod's tip is a
            // foreign-adopted holder, not kept history, so the reset frees its claim and the
            // hold's own release finds nothing to release ("kept", spawnedPid=0): one pod, the
            // tip's end spawn, with the real one held out of the world.
            var shape = BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, MemberIds());
            Assert.DoesNotContain(shape.podTip.RecordingId, scope.KeptHolderRecordingIds);

            RewindLauncher.ResetAllPlaybackState(scope.KeptHolderRecordingIds);
            Assert.Equal(0u, shape.podTip.SpawnedVesselPersistentId);
            Assert.False(shape.podTip.VesselSpawned);

            Assert.False(VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(shape.podTip, PodPid, "rewind-hold"));
            Assert.Contains(logLines, l => l.Contains("Chain tip spawn claim kept: rec=" + shape.podTip.RecordingId)
                && l.Contains("spawnedPid=0 ghostedPid=" + PodPid) && l.Contains("(rewind-hold)"));
        }
    }
}
