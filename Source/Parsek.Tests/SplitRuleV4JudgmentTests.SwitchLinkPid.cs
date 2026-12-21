using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SWITCH-LINK-LOST-AT-COMMIT with a ship Parsek put back: after a rewind the ship's end spawn
    /// gives it a new persistent id, the player flies that ship on, and the new recording carries
    /// the new id. The kept version-4 row holds the id it was recorded with, so the two recordings
    /// the link joins differ in pid although they are one ship.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private const uint SwRespawnPid = 9001u;
        private const string SwRespawnGuid = "9a7e11002b3c4d5e8f90a1b2c3d4e5f6";

        /// <summary>The ship of <see cref="SwRow"/> committed, put back under <see cref="SwRespawnPid"/>,
        /// flown on through the Tracking Station restore and committed. With <paramref name="lost"/>
        /// the spawn-death check cleared the row's claim first, as it does when the ship crashes.</summary>
        private static Recording SwRespawnedShipFlownOn(int version, bool lost, TerminalState first, TerminalState end,
            bool staged = false)
        {
            Recording row = SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000);
            row.TerminalStateValue = first;
            row.VesselSnapshot.SetValue("sit", first == TerminalState.Landed ? "LANDED" : "ORBITING");
            CommitThroughTheRealPath(SwTree("tsw", "ship", row));
            CommittedListOptimizer.RunOptimizationPass();
            Recording ship = Stored("tsw").Recordings["ship"];
            ship.SplitRuleVersion = version;
            if (staged)
            {
                ship.ChildBranchPointId = "bp-own";
                Stored("tsw").BranchPoints.Add(new BranchPoint { Id = "bp-own", UT = 400, Type = BranchPointType.JointBreak,
                    ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string>() });
            }
            ship.VesselSpawned = true;
            ship.SpawnedVesselPersistentId = SwRespawnPid;
            Assert.True(ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(SwRespawnPid, out RecordingTree live,
                out string target, out _, SwRespawnGuid, 1500));
            Assert.Equal("ship", target);
            var c = SwitchSegmentBuilder.CreateSwitchContinuationSegment(live, target, SwRespawnPid, "Ship", 1500,
                SwitchSegmentEntryReason.ResumedSpawnedVessel, Guid.Empty, Guid.NewGuid(), "ship-on", SwBp,
                u => new TrajectoryPoint { ut = u, altitude = 80000, bodyName = "Kerbin" });
            Assert.True(c.Created, c.FailureReason);
            Recording seg = live.Recordings["ship-on"];
            FlyOn(seg, Build("x", 1500, Lko(500)));
            seg.RecordedVesselGuid = SwRespawnGuid;
            seg.TerminalStateValue = end;
            if (lost) ParsekPlaybackPolicy.ApplySpawnDeathDisposition(ship, out _);
            Assert.True(TreeCommitService.CommitTree(live));
            CommittedTreeRestoreAttempt.ClearCommittedTreeRestoreAttempt("test");
            CommittedListOptimizer.RunOptimizationPass();
            EffectiveState.ResetCachesForTesting();
            RecordingTree t = Stored("tsw");
            Assert.Equal(SwBp, t.Recordings["ship"].ChildBranchPointId);
            Assert.Equal(SwRespawnPid, t.Recordings["ship-on"].VesselPersistentId);
            // The commit of versions 1 to 3 puts the live copy, with the new pid, in place of the row.
            Assert.Equal(version == 4 ? SwTransportPid : SwRespawnPid, t.Recordings["ship"].VesselPersistentId);
            return t.Recordings["ship"];
        }

        // The player crashes the ship Parsek put back. Its first recording ends with the ship whole,
        // and the crash cleared that recording's spawn claim.
        // catches: the link alone making the first recording read as its ship's last one when the pids
        // differ, so the lost ship comes back, at the Space Center, in flight and after a rewind.
        [Theory]
        [InlineData(4, true, TerminalState.Landed)]
        [InlineData(4, true, TerminalState.Orbiting)]
        [InlineData(4, false, TerminalState.Landed)]
        [InlineData(3, true, TerminalState.Landed)]
        public void SwitchLink_RespawnedShipFlownOnAndLost_DoesNotComeBack(int version, bool lost, TerminalState first)
        {
            Recording r = SwRespawnedShipFlownOn(version, lost, first, TerminalState.Destroyed);
            RecordingTree t = Stored("tsw");
            r.ClearTransientSpawnState();
            r.TerminalSpawnSupersededByRecordingId = null;   // the link alone must carry it
            var kept = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(r, false, t);
            var ksc = GhostPlaybackLogic.ShouldSpawnAtKscEnd(r, 5000.0, null);
            output.WriteLine($"end={kept} ksc={ksc}");
            Assert.False(kept.needsSpawn, "in flight");
            Assert.False(ksc.needsSpawn, "at the Space Center");
            Assert.False(GhostPlaybackLogic.IsFinalSpawnSegment(r, t));
            Assert.True(RewindSpawnScope.IsEndSpawnRefusedRegardless(r, RecordingStore.CommittedRecordings, out string why));
            Assert.Equal("non-leaf", why);
        }

        // Version 1.0.5 left a ship that had staged with the link to its staging, and the crash had
        // cleared the claim the commit's superseded mark needs: nothing refused the old end there.
        // catches: the commit leaving the staging link, which brings the lost ship back.
        [Fact]
        public void SwitchLink_RespawnedStagedShipLost_OnlyTheLinkRefusesTheOldEnd()
        {
            Recording r = SwRespawnedShipFlownOn(4, true, TerminalState.Landed, TerminalState.Destroyed, staged: true);
            Assert.Null(r.TerminalSpawnSupersededByRecordingId);
            Assert.False(r.VesselSpawned);
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(r, false, Stored("tsw")).needsSpawn);
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtKscEnd(r, 5000.0, null).needsSpawn);
            SwSet(Stored("tsw"), "ship", "bp-own");
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(r, false, Stored("tsw")).needsSpawn);
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtKscEnd(r, 5000.0, null).needsSpawn);
        }

        // A flight that ends whole still comes back, once, from its last recording, and a link whose
        // flight is not in the tree says nothing about where the ship went.
        // catches: the refusal reaching the last recording of the ship, or a dangling link.
        [Fact]
        public void SwitchLink_RespawnedShipFlownOn_TheLastRecordingStillSpawns()
        {
            Recording r = SwRespawnedShipFlownOn(4, true, TerminalState.Landed, TerminalState.Landed);
            RecordingTree t = Stored("tsw");
            Recording on = t.Recordings["ship-on"];
            on.VesselSnapshot = SwSnapshot(SwRespawnPid);
            on.VesselSnapshot.SetValue("sit", "LANDED");
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(on, false, t).needsSpawn);
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtKscEnd(on, 5000.0, null).needsSpawn);
            Assert.True(GhostPlaybackLogic.IsFinalSpawnSegment(on, t));
            Assert.False(GhostPlaybackLogic.IsEffectiveLeafForVessel(r, t));
            t.Recordings.Remove("ship-on");
            Assert.True(GhostPlaybackLogic.IsEffectiveLeafForVessel(r, t));
        }

        // The watch and the relay hold a ship's ghost from its recorded end to its next flight.
        // catches: the coast lost for a ship Parsek put back, which kept it while the link was lost.
        [Fact]
        public void SwitchLink_RespawnedShip_TheGhostStillCoastsToTheNextFlight()
        {
            Recording ship = SwRespawnedShipFlownOn(4, true, TerminalState.Orbiting, TerminalState.Orbiting);
            Assert.True(GhostPlaybackLogic.IsContinuationOwnershipLeaf(ship, Stored("tsw")));
            ship.ChildBranchPointId = null;
            Assert.True(GhostPlaybackLogic.IsContinuationOwnershipLeaf(ship, Stored("tsw")));
        }

        // Rows of versions 1 to 3 have the same mismatch once their ship was put back twice: the second
        // commit gives the middle recording the newest pid, and the first keeps the one before it.
        // catches: the refusal tied to version 4.
        [Fact]
        public void SwitchLink_Version3ShipPutBackTwice_TheFirstEndDoesNotSpawn()
        {
            Recording r = SwRespawnedShipFlownOn(3, true, TerminalState.Landed, TerminalState.Landed);
            Stored("tsw").Recordings["ship-on"].VesselPersistentId = 9002u;
            r.ClearTransientSpawnState();
            r.TerminalSpawnSupersededByRecordingId = null;
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(r, false, Stored("tsw")).needsSpawn);
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtKscEnd(r, 5000.0, null).needsSpawn);
        }

        // A recording a Re-Fly replaced is flown on from its leftover ship.
        // catches: the commit writing the link there, which leads the Re-Fly slot past the recording
        // that replaced it, closes the slot and deletes its rewind point with the next reap.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SwitchLink_RowReplacedByAReFly_TakesNoLink(bool otherRow)
        {
            RsRun(() =>
            {
                rsScenario.RecordingSupersedes.Add(new RecordingSupersedeRelation {
                    RelationId = "r1", OldRecordingId = otherRow ? RsShip : RsProbe, NewRecordingId = "fork", UT = 100 });
                Assert.Equal(RsProbe, RsFlyProbe("probe-on"));
                Assert.Equal(otherRow ? "bp-probe-on" : null, RsLink(RsProbeTree, RsProbe));
                Assert.Equal(otherRow ? 0 : 1, logLines.Count(l => l.Contains("does not take its live copy's child link")));
            });
        }

        // Every reader of the link that compares pids, with the ship flown on under a new pid: a kept
        // version-4 row must answer as the version-3 row does, whose commit took the new pid over.
        // catches: a reader left on the pid comparison alone.
        [Fact]
        public void SwitchLink_RespawnedShip_ReadersAnswerAsForARowBeforeVersion4()
        {
            string v4 = SwPidReaders(4), v3;
            RecordingStore.ResetForTesting();
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            v3 = SwPidReaders(3);
            output.WriteLine(v4);
            Assert.Equal(v3, v4);
        }

        private static string SwPidReaders(int version)
        {
            Recording ship = SwRespawnedShipFlownOn(version, true, TerminalState.Orbiting, TerminalState.Orbiting);
            RecordingTree t = Stored("tsw");
            SwFlyOnAndCommit("tsw", "ship-on", "ship-on2", "bp-switch2", 3000, 500, TerminalState.Orbiting);
            t = Stored("tsw");
            ship = t.Recordings["ship"];
            IReadOnlyList<Recording> all = RecordingStore.CommittedRecordings;
            Func<int, string> name = i => i < 0 ? "none" : all[i].RecordingId;
            Func<string, int> index = id => all.ToList().FindIndex(r => r.RecordingId == id);
            var lines = new List<string>();
            lines.Add("leaf " + GhostPlaybackLogic.IsEffectiveLeafForVessel(ship, t) + " final " + GhostPlaybackLogic.IsFinalSpawnSegment(ship, t));
            lines.Add("restore target " + ParsekFlight.IsCommittedSpawnedRecordingRestorable(
                new RecordingTree { Id = "c", Recordings = t.Recordings, BranchPoints = t.BranchPoints }, ship));
            lines.Add("takes the ship's recovery " + ParsekScenario.IsTerminalEventTarget(ship, t));
            lines.Add("timeline goes on " + TimelineBuilder.HasSamePidTreeContinuation(ship, all));
            lines.Add("rewind refuses its spawn " + RewindSpawnScope.IsEndSpawnRefusedRegardless(
                new Recording { RecordingId = "ship", ChildBranchPointId = ship.ChildBranchPointId,
                    VesselPersistentId = ship.VesselPersistentId, TerminalStateValue = ship.TerminalStateValue }, all, out string why) + " " + why);
            lines.Add("watch, next ghost live " + name(GhostPlaybackLogic.FindNextWatchTarget(ship, all, RecordingStore.CommittedTrees, _ => true)));
            lines.Add("watch, only the third ghost live " + name(GhostPlaybackLogic.FindNextWatchTarget(
                ship, all, RecordingStore.CommittedTrees, i => i == index("ship-on2"))));
            lines.Add("watch waits for a ghost " + GhostPlaybackLogic.TryGetPendingWatchActivationUT(
                ship, all, RecordingStore.CommittedTrees, i => i == index("ship-on2"), out double ut) + " " + ut.ToString("F0", Ic));
            var marker = new ReFlySessionMarker { SessionId = "x", TreeId = t.Id, OriginChildRecordingId = "ship",
                SupersedeTargetId = "ship", InvokedUT = 400, RewindPointUT = 400 };
            lines.Add("re-fly merge set " + string.Join(",", EffectiveState.BuildSubtreeClosureUncached(marker, "ship").OrderBy(x => x)));
            lines.Add("slot tip " + EffectiveState.EffectiveTipRecordingId("ship", new List<RecordingSupersedeRelation>(), t.Recordings, t));
            lines.Add("switch parent " + SwitchSegmentBuilder.ResolveSwitchContinuationParent(t, SwRespawnPid).TerminalLeafRecordingId);
            lines.Add("missions rows " + string.Join(" | ", RsRows("tsw")));
            foreach (SplitRuleV4.LineInput l in SplitRuleV4.BuildLines(t, null).OrderBy(x => x.Key))
                lines.Add("line " + string.Join(">", l.Pieces.Select(p => p.Rec.RecordingId)));
            return string.Join("\n", lines);
        }
    }
}
