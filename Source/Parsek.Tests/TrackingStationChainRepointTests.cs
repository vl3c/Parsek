using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Map icons step 9 (todo MAP-ICON-GROUND-ENDINGS): the Tracking Station chain re-point. A
    /// flight stored in two chain pieces keeps ONE map vessel across the seam in the Tracking
    /// Station too: the earlier member's removal waits for the create loop of the same tick, and
    /// the later member takes that vessel over in place (same Vessel, same pid, so the row
    /// selection, the map focus and the target survive) instead of a remove and a new build.
    /// </summary>
    [Collection("Sequential")]
    public class TrackingStationChainRepointTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TrackingStationChainRepointTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostMapPresence.ResetForTesting();
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Vessel MakeVessel(uint pid)
        {
            var v = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            // Unity's == reads an object with no native pointer as null.
            FieldInfo cachedPtr = typeof(UnityEngine.Object).GetField(
                "m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(cachedPtr);
            cachedPtr.SetValue(v, new IntPtr(1));
            v.persistentId = pid;
            v.vesselName = "Ghost: Kerbal X";
            v.vesselType = VesselType.Ship;
            return v;
        }

        private static Recording Member(string id, int chainIndex, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Kerbal X",
                ChainId = "chain-a",
                ChainIndex = chainIndex,
                ChainBranch = 0,
                TerminalStateValue = chainIndex == 0 ? (TerminalState?)null : TerminalState.Destroyed,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, bodyName = "Kerbin", altitude = 1000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, bodyName = "Kerbin", altitude = 2000.0 });
            return rec;
        }

        // HEAD [100, 200] and TIP [200, 300] of one chain, the HEAD's vessel live.
        private (Recording head, Recording tip, Vessel vessel) SplitFlight()
        {
            Recording head = Member("head", 0, 100.0, 200.0);
            Recording tip = Member("tip", 1, 200.0, 300.0);
            RecordingStore.AddCommittedInternal(head);
            RecordingStore.AddCommittedInternal(tip);
            Vessel vessel = MakeVessel(4242u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, vessel);
            return (head, tip, vessel);
        }

        [Theory]
        // chain, branch, loop, effUT, laterUntracked, expected
        [InlineData(true, 0, false, 250.0, true, true)]
        [InlineData(true, 0, false, 200.0, true, true)]    // at its end: the life is over
        [InlineData(true, 0, false, 150.0, true, false)]   // inside its life: removed at once
        [InlineData(true, 0, true, 250.0, true, false)]    // a loop replay keeps its vessel out of window (step 10)
        [InlineData(true, 0, false, 250.0, false, false)]  // no later member waiting for a vessel
        [InlineData(true, 1, false, 250.0, true, false)]   // a side branch is not the vessel's line
        [InlineData(false, 0, false, 250.0, true, false)]  // not a chain member
        public void ShouldDeferTrackingStationChainRemoval_TruthTable(
            bool chain, int branch, bool loop, double effUT, bool laterUntracked, bool expected)
        {
            Recording rec = Member("head", 0, 100.0, 200.0);
            rec.ChainBranch = branch;
            if (!chain) rec.ChainId = null;
            Assert.Equal(expected, GhostMapPresence.ShouldDeferTrackingStationChainRemoval(
                rec, effUT, loop, laterUntracked));
        }

        [Fact]
        public void TakeDeferred_HoldsThePastEndHeadOnly()
        {
            SplitFlight();
            var toRemove = new List<(int idx, string reason)> { (0, "chain-continued") };

            List<(int idx, string reason)> deferred = GhostMapPresence.TakeDeferredTrackingStationChainRemovals(
                toRemove, RecordingStore.CommittedRecordings, 250.0, GhostPlaybackLogic.LoopUnitSet.Empty);

            Assert.Empty(toRemove);
            Assert.NotNull(deferred);
            Assert.Single(deferred);
            Assert.Equal(0, deferred[0].idx);
            Assert.Equal("chain-continued", deferred[0].reason);
        }

        [Fact]
        public void TakeDeferred_InsideTheLifeOrToItsOwnTerminalOrbit_RemovedAtOnce()
        {
            SplitFlight();
            var inside = new List<(int idx, string reason)> { (0, "some-rebuild") };
            Assert.Null(GhostMapPresence.TakeDeferredTrackingStationChainRemovals(
                inside, RecordingStore.CommittedRecordings, 150.0, GhostPlaybackLogic.LoopUnitSet.Empty));
            Assert.Single(inside);

            // The member's own create loop rebuilds it on its terminal orbit this tick: holding it
            // would keep its index tracked and skip that rebuild.
            var toOrbit = new List<(int idx, string reason)> { (0, GhostMapPresence.PlacedToTerminalOrbitReason) };
            Assert.Null(GhostMapPresence.TakeDeferredTrackingStationChainRemovals(
                toOrbit, RecordingStore.CommittedRecordings, 250.0, GhostPlaybackLogic.LoopUnitSet.Empty));
            Assert.Single(toOrbit);
        }

        [Fact]
        public void TakeDeferred_LaterMemberAlreadyHasAVessel_RemovedAtOnce()
        {
            SplitFlight();
            GhostMapPresence.TrackRecordingGhostVesselForTesting(1, MakeVessel(5151u));
            var toRemove = new List<(int idx, string reason)> { (0, "chain-continued") };
            Assert.Null(GhostMapPresence.TakeDeferredTrackingStationChainRemovals(
                toRemove, RecordingStore.CommittedRecordings, 250.0, GhostPlaybackLogic.LoopUnitSet.Empty));
            Assert.Single(toRemove);
        }

        [Fact]
        public void Repoint_PlacedTip_TakesTheHeadVesselInPlace()
        {
            var (_, tip, vessel) = SplitFlight();
            var deferred = new List<(int idx, string reason)> { (0, "chain-continued") };

            GhostMapPresence.ChainRepointDecision repointed = GhostMapPresence.TryRepointTrackingStationChainGhost(
                1, tip, GhostMapPresence.TrackingStationGhostSource.Placed, default(OrbitSegment),
                tip.Points[0], 250.0, 250.0, GhostPlaybackLogic.LoopUnitSet.Empty, deferred);

            Assert.Equal(GhostMapPresence.ChainRepointDecision.Repoint, repointed);
            Assert.Empty(deferred);
            // The same vessel and pid, now keyed by the TIP; the HEAD has none.
            Assert.Equal(4242u, GhostMapPresence.GetGhostVesselPidForRecording(1));
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.True(GhostMapPresence.trackingStationPlacedTrajectories.ContainsKey(1));
            Assert.Equal(1, GhostMapPresence.FindRecordingIndexByVesselPid(4242u));
            Assert.Equal("Ghost: Kerbal X", vessel.vesselName);
            Assert.Contains(logLines, l => l.Contains("Chain map vessel re-pointed (tracking station): pid=4242 #0 head -> #1 tip")
                && l.Contains("source=Placed mode=placed from=chain-continued") && l.Contains("loop=False loopShift=0.0"));
        }

        [Fact]
        public void Repoint_Declined_NoSourceOrNoEarlierMember()
        {
            var (_, tip, _) = SplitFlight();
            var deferred = new List<(int idx, string reason)> { (0, "chain-continued") };

            // A source a create would not accept moves nothing.
            Assert.NotEqual(GhostMapPresence.ChainRepointDecision.Repoint,
                GhostMapPresence.TryRepointTrackingStationChainGhost(
                    1, tip, GhostMapPresence.TrackingStationGhostSource.None, default(OrbitSegment),
                    tip.Points[0], 250.0, 250.0, GhostPlaybackLogic.LoopUnitSet.Empty, deferred));
            Assert.Single(deferred);
            Assert.Equal(4242u, GhostMapPresence.GetGhostVesselPidForRecording(0));

            // Mirror direction: an EARLIER member never takes a LATER member's vessel.
            Recording head = RecordingStore.CommittedRecordings[0];
            var laterHeld = new List<(int idx, string reason)> { (1, "chain-continued") };
            Assert.NotEqual(GhostMapPresence.ChainRepointDecision.Repoint,
                GhostMapPresence.TryRepointTrackingStationChainGhost(
                    0, head, GhostMapPresence.TrackingStationGhostSource.Placed, default(OrbitSegment),
                    head.Points[0], 150.0, 150.0, GhostPlaybackLogic.LoopUnitSet.Empty, laterHeld));
            Assert.Single(laterHeld);
        }

        // ---------- map icons step 10: a loop replay keeps one vessel per chain ----------

        // HEAD [100, 200] and TIP [200, 300], each looping on its own clock every 1000 s
        // (cycle k: HEAD live [100 + 1000k, 200 + 1000k], TIP live [200 + 1000k, 300 + 1000k]),
        // the vessel live on <paramref name="owner"/>.
        private (Recording head, Recording tip, Vessel vessel, GhostPlaybackLogic.LoopUnitSet units)
            LoopedSplitFlight(int owner)
        {
            Recording head = Member("head", 0, 100.0, 200.0);
            Recording tip = Member("tip", 1, 200.0, 300.0);
            foreach (Recording r in new[] { head, tip })
            {
                r.TerminalStateValue = TerminalState.Orbiting;
                r.LoopPlayback = true;
                r.LoopIntervalSeconds = 1000.0;
                r.LoopTimeUnit = LoopTimeUnit.Sec;
            }
            RecordingStore.AddCommittedInternal(head);
            RecordingStore.AddCommittedInternal(tip);
            Vessel vessel = MakeVessel(4242u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(owner, vessel);
            var committed = new List<IPlaybackTrajectory> { head, tip };
            return (head, tip, vessel,
                GhostPlaybackLogic.LoopUnitSet.Empty.WithStandaloneLoopSource(committed));
        }

        [Fact]
        public void LoopRepoint_TipTakesTheVesselTheHeadKeepsOutOfItsWindow()
        {
            var (_, tip, _, units) = LoopedSplitFlight(owner: 0);

            // Live 1250: the HEAD is in its pause (kept Hidden), the TIP replays at 250.
            GhostMapPresence.ChainRepointDecision d = GhostMapPresence.TryRepointTrackingStationChainGhost(
                1, tip, GhostMapPresence.TrackingStationGhostSource.Placed, default(OrbitSegment),
                tip.Points[0], 250.0, 1250.0, units, deferred: null);

            Assert.Equal(GhostMapPresence.ChainRepointDecision.Repoint, d);
            Assert.Equal(4242u, GhostMapPresence.GetGhostVesselPidForRecording(1));
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Contains(logLines, l => l.Contains("Chain map vessel re-pointed (tracking station): pid=4242 #0 head -> #1 tip")
                && l.Contains("from=loop-out-of-window") && l.Contains("loop=True loopShift=1000.0"));
        }

        [Fact]
        public void LoopRepoint_NextCycleHeadTakesTheVesselBackFromTheTip()
        {
            var (head, _, _, units) = LoopedSplitFlight(owner: 1);

            // Live 1150: the TIP is in its pause, the HEAD replays cycle 1 at 150: the earlier
            // piece takes the vessel back, the same pid as the last cycle's.
            GhostMapPresence.ChainRepointDecision d = GhostMapPresence.TryRepointTrackingStationChainGhost(
                0, head, GhostMapPresence.TrackingStationGhostSource.Placed, default(OrbitSegment),
                head.Points[0], 150.0, 1150.0, units, deferred: null);

            Assert.Equal(GhostMapPresence.ChainRepointDecision.Repoint, d);
            Assert.Equal(4242u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(1));
        }

        [Fact]
        public void LoopRepoint_EarlierPieceWaitsWhileTheOwnerIsInItsWindow()
        {
            var (head, _, _, _) = LoopedSplitFlight(owner: 1);

            // No loop source published: every member reads as in its window, so the TIP owner
            // is still flying and the earlier HEAD waits instead of taking the vessel or getting
            // its own.
            GhostMapPresence.ChainRepointDecision d = GhostMapPresence.TryRepointTrackingStationChainGhost(
                0, head, GhostMapPresence.TrackingStationGhostSource.Placed, default(OrbitSegment),
                head.Points[0], 150.0, 1150.0, GhostPlaybackLogic.LoopUnitSet.Empty, deferred: null);

            Assert.Equal(GhostMapPresence.ChainRepointDecision.Wait, d);
            Assert.Equal(4242u, GhostMapPresence.GetGhostVesselPidForRecording(1));
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
        }

        [Fact]
        public void FindLoopChainOwner_PrefersTheMemberKeptOutOfItsWindow()
        {
            var (head, tip, _, units) = LoopedSplitFlight(owner: 0);
            Recording third = Member("third", 2, 300.0, 400.0);
            third.LoopPlayback = true;
            third.LoopIntervalSeconds = 1000.0;
            RecordingStore.AddCommittedInternal(third);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(1, MakeVessel(5151u));
            var committed = RecordingStore.CommittedRecordings;
            var looped = units.WithStandaloneLoopSource(new List<IPlaybackTrajectory> { head, tip, third });

            // Live 1250: the HEAD (pause) is preferred over the TIP (in its window).
            Assert.Equal(0, GhostMapPresence.FindTrackingStationLoopChainOwner(2, third, committed, 1250.0, looped));
            // Live 1150: the HEAD is in its window and the TIP in its pause.
            Assert.Equal(1, GhostMapPresence.FindTrackingStationLoopChainOwner(2, third, committed, 1150.0, looped));
            // Nobody else of the chain: -1.
            Recording other = Member("other", 0, 0.0, 1.0);
            other.ChainId = "chain-b";
            Assert.Equal(-1, GhostMapPresence.FindTrackingStationLoopChainOwner(
                2, other, committed, 1250.0, looped));
        }
    }
}
