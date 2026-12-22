using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class ChainSpawnSuppressionTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ChainSpawnSuppressionTests()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        #region Helpers

        static Recording MakeRecording(string id, uint vesselPid,
            double startUT, double endUT, string vesselName = "")
        {
            return new Recording
            {
                RecordingId = id,
                VesselPersistentId = vesselPid,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                VesselName = vesselName,
                Points = new List<TrajectoryPoint>()
            };
        }

        /// <summary>
        /// Builds a two-link chain for vessel PID=100.
        /// Link 1: recordingId="r1" at ut=1000
        /// Link 2 (tip): recordingId="tip-rec" at ut=2000
        /// </summary>
        static (Dictionary<uint, GhostChain> chains, GhostChain chain) MakeTwoLinkChain(
            bool terminated = false)
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                TipRecordingId = "tip-rec",
                SpawnUT = 2000.0,
                IsTerminated = terminated
            };
            chain.Links.Add(new ChainLink { recordingId = "r1", ut = 1000.0 });
            chain.Links.Add(new ChainLink { recordingId = "tip-rec", ut = 2000.0 });
            var chains = new Dictionary<uint, GhostChain> { { 100, chain } };
            return (chains, chain);
        }

        #endregion

        #region Committed fixtures

        /// <summary>
        /// todo TS-FLY-SKIPS-SCENE-SETUP: on these recorded saves the end row of a ship a later
        /// mission docks to carries no dock mark, so the evaluated ghost chains are the only thing
        /// that stops it from turning real at its end. A flight entry that evaluates no chains
        /// (null) lets it spawn.
        /// </summary>
        [Theory]
        [InlineData("depot-route-recorded", "ed43b6fbd97b438895d9cfbaf3bf1c9b")]
        [InlineData("rover-relay-c-recorded", "4a31577192894f9ab7390db3f00bfc35")]
        [InlineData("interbody-route-recorded", "58130506e8f84025b78a95d2497534ab")]
        public void ClaimedShipOfARecordedSave_OnlyTheChainsStopItsSpawn(string fixture, string recordingId)
        {
            string saveDir = System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            var trees = new List<RecordingTree>();
            foreach (ConfigNode treeNode in FixtureCorpus.ScenarioNode(saveDir).GetNodes("RECORDING_TREE"))
                trees.Add(RecordingTree.Load(treeNode));
            Recording rec = null;
            RecordingTree owner = null;
            foreach (RecordingTree tree in trees)
                if (tree.Recordings.TryGetValue(recordingId, out rec))
                {
                    owner = tree;
                    break;
                }
            Assert.NotNull(rec);
            string sidecars = System.IO.Path.Combine(saveDir, "Parsek", "Recordings");
            FixtureCorpus.LoadSnapshotSidecars(rec,
                System.IO.Path.Combine(sidecars, recordingId + "_vessel.craft"),
                System.IO.Path.Combine(sidecars, recordingId + "_ghost.craft"));
            // As after a rewind: the replay has not spawned it yet.
            rec.VesselSpawned = false;
            rec.SpawnedVesselPersistentId = 0;

            Assert.True(string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId));
            var (needsSpawn, why) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false, treeContext: owner);
            Assert.True(needsSpawn, why);
            Assert.False(GhostPlaybackLogic.ShouldSuppressSpawnForChain(null, rec).suppressed);

            var chains = GhostChainWalker.ComputeAllGhostChains(trees, 0.0);
            Assert.True(GhostPlaybackLogic.ShouldSuppressSpawnForChain(chains, rec).suppressed);
        }

        #endregion

        #region ShouldSuppressSpawnForChain

        /// <summary>
        /// An intermediate chain link (not the tip) should have its spawn suppressed.
        /// </summary>
        [Fact]
        public void IntermediateLink_SpawnSuppressed()
        {
            var (chains, _) = MakeTwoLinkChain();
            var intermediateRec = MakeRecording("r1", 50, 900, 1050, "IntermediateVessel");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                chains, intermediateRec);

            Assert.True(suppressed);
            Assert.Equal("intermediate ghost chain link", reason);
            Assert.Contains(logLines, l =>
                l.Contains("[ChainWalker]") && l.Contains("Intermediate spawn suppressed")
                && l.Contains("rec=r1"));
        }

        /// <summary>
        /// The chain tip should NOT have its spawn suppressed.
        /// </summary>
        [Fact]
        public void ChainTip_SpawnAllowed()
        {
            var (chains, _) = MakeTwoLinkChain();
            var tipRec = MakeRecording("tip-rec", 100, 1500, 2000, "TipVessel");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                chains, tipRec);

            Assert.False(suppressed);
            Assert.Equal("", reason);
        }

        /// <summary>
        /// THE CRITICAL REGRESSION GUARD: standalone recording with empty chains
        /// must NOT be suppressed.
        /// </summary>
        [Fact]
        public void StandaloneRecording_NoChainsPresent_SpawnAllowed()
        {
            var emptyChains = new Dictionary<uint, GhostChain>();
            var standalone = MakeRecording("standalone-1", 500, 3000, 3120, "MyRocket");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                emptyChains, standalone);

            Assert.False(suppressed);
            Assert.Equal("", reason);
        }

        /// <summary>
        /// Chains exist for other vessels, but the recording is not in any chain.
        /// Spawn must be allowed.
        /// </summary>
        [Fact]
        public void StandaloneRecording_ChainsExistButRecordingNotInAny_SpawnAllowed()
        {
            var (chains, _) = MakeTwoLinkChain();
            // Recording with PID=999 — not claimed by any chain
            var unrelated = MakeRecording("unrelated-rec", 999, 5000, 5120, "UnrelatedVessel");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                chains, unrelated);

            Assert.False(suppressed);
            Assert.Equal("", reason);
        }

        /// <summary>
        /// Null chains dict must not suppress spawn (caller has no chain data).
        /// </summary>
        [Fact]
        public void NullChains_SpawnAllowed()
        {
            var rec = MakeRecording("any-rec", 100, 1000, 1060, "SomeVessel");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                null, rec);

            Assert.False(suppressed);
            Assert.Equal("", reason);
        }

        /// <summary>
        /// A terminated chain's tip is not refused by the chain check: the tip's own
        /// terminal refuses it in ShouldSpawnAtRecordingEnd (see the disjointness cell
        /// below), so the chain check has no terminated arm
        /// (TERMINATED-CHAIN-SPAWN-SUPPRESSED-LINE-UNREACHABLE).
        /// </summary>
        [Fact]
        public void TerminatedChain_TipNotRefusedByChainCheck_TerminalRefusesIt()
        {
            var (chains, _) = MakeTwoLinkChain(terminated: true);
            var tipRec = MakeRecording("tip-rec", 100, 1500, 2000, "TerminatedTipVessel");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                chains, tipRec);

            Assert.False(suppressed);
            Assert.Equal("", reason);
            Assert.DoesNotContain(logLines, l => l.Contains("Terminated chain spawn suppressed"));

            tipRec.TerminalStateValue = TerminalState.Destroyed;
            tipRec.VesselSnapshot = new ConfigNode("VESSEL");
            var (needsSpawn, spawnReason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                tipRec, isActiveChainMember: false);
            Assert.False(needsSpawn);
            Assert.Equal("terminal state Destroyed", spawnReason);
        }

        /// <summary>
        /// The invariant the chain check relies on: every terminal that marks a chain
        /// terminated is non-spawnable, so a terminated chain's tip can never pass
        /// ShouldSpawnAtRecordingEnd. Walks every TerminalState member, so a new member
        /// added to the terminating set and the spawnable set at once reds here.
        /// </summary>
        [Fact]
        public void ChainTerminatingTerminals_AreNeverSpawnable()
        {
            int terminating = 0;
            foreach (TerminalState ts in Enum.GetValues(typeof(TerminalState)))
            {
                if (!GhostChainWalker.IsChainTerminatingTerminal(ts))
                    continue;
                terminating++;
                Assert.False(GhostPlaybackLogic.IsSpawnableTerminal(ts),
                    "chain-terminating terminal " + ts + " must not be spawnable");
            }
            Assert.Equal(3, terminating);
            Assert.True(GhostChainWalker.IsChainTerminatingTerminal(TerminalState.Destroyed));
            Assert.True(GhostChainWalker.IsChainTerminatingTerminal(TerminalState.Recovered));
            Assert.True(GhostChainWalker.IsChainTerminatingTerminal(TerminalState.Disassembled));
        }

        /// <summary>
        /// Terminated chain, but the recording is not the tip (e.g., intermediate link).
        /// The intermediate check fires first (it IS an intermediate link), so it gets
        /// suppressed as intermediate, not as terminated.
        /// For a recording that is NOT in the chain at all, spawn is allowed.
        /// </summary>
        [Fact]
        public void TerminatedChain_NonTipRecording_NotAffected()
        {
            var (chains, _) = MakeTwoLinkChain(terminated: true);
            // A recording that is NOT the chain tip and NOT an intermediate link
            // (completely unrelated vessel PID)
            var unrelated = MakeRecording("other-rec", 999, 5000, 5120, "OtherVessel");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                chains, unrelated);

            Assert.False(suppressed);
            Assert.Equal("", reason);
        }

        /// <summary>
        /// A terminated chain only suppresses its OWN tip. A later recording of the same
        /// vessel PID that the chain does not claim (its id is in no link, and it ends
        /// after the chain's spawn UT, so the PID-based intermediate path does not bite
        /// either) still spawns: the chain's termination says nothing about a recording
        /// it never covered. The existing terminated-chain cells use the tip itself or an
        /// unrelated PID, so neither reaches this conjunct.
        /// </summary>
        [Fact]
        public void TerminatedChain_SamePidNonTipRecording_SpawnAllowed()
        {
            var (chains, _) = MakeTwoLinkChain(terminated: true);
            var laterSamePid = MakeRecording("later-same-pid", 100, 2100, 2300, "LaterVessel");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                chains, laterSamePid);

            Assert.False(suppressed);
            Assert.Equal("", reason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("Terminated chain spawn suppressed")
                && l.Contains("rec=later-same-pid"));
        }

        /// <summary>
        /// A looped recording at the chain tip should NOT be suppressed by chain logic.
        /// Loop dedup is handled separately by ShouldSpawnAtRecordingEnd via SpawnedVesselPersistentId.
        /// </summary>
        [Fact]
        public void LoopedRecordingAtChainTip_SpawnAllowed()
        {
            var (chains, chain) = MakeTwoLinkChain();
            var tipRec = MakeRecording("tip-rec", 100, 1500, 2000, "LoopedTipVessel");
            tipRec.LoopPlayback = true;

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                chains, tipRec);

            Assert.False(suppressed);
            Assert.Equal("", reason);
        }

        /// <summary>
        /// A Recording with VesselPersistentId=100 and EndUT=1500 (before chain tip SpawnUT=2000)
        /// whose RecordingId is NOT in the chain's Links list — but its vessel PID IS claimed.
        /// ShouldSuppressSpawnForChain should return (true, "intermediate ghost chain link")
        /// because IsIntermediateChainLink uses the PID-based path.
        /// </summary>
        [Fact]
        public void PidBasedIntermediate_SpawnSuppressed()
        {
            var (chains, _) = MakeTwoLinkChain();

            // Recording with PID=100 (same as chain's OriginalVesselPid) and
            // EndUT=1500 (before chain.SpawnUT=2000), but RecordingId NOT in chain links
            var pidMatchRec = MakeRecording("pid-match-rec", 100, 1400, 1500, "PidMatchVessel");

            var (suppressed, reason) = GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                chains, pidMatchRec);

            Assert.True(suppressed);
            Assert.Equal("intermediate ghost chain link", reason);
        }

        /// <summary>
        /// Verify that ShouldSpawnAtRecordingEnd still exists and works correctly
        /// with a simple recording — we did NOT accidentally modify the existing method.
        /// </summary>
        [Fact]
        public void ExistingSpawnLogicUnchanged()
        {
            var rec = new Recording
            {
                VesselSnapshot = new ConfigNode("VESSEL"),
                VesselSpawned = false,
                VesselDestroyed = false,
                SpawnedVesselPersistentId = 0,
                LoopPlayback = false
            };

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.True(needsSpawn);
            Assert.Equal("", reason);
        }

        [Fact]
        public void TerminalSpawnSuperseded_SpawnSuppressed()
        {
            var rec = new Recording
            {
                RecordingId = "old-endpoint",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalSpawnSupersededByRecordingId = "continued-tip",
                VesselSpawned = false,
                VesselDestroyed = false,
                SpawnedVesselPersistentId = 0,
                LoopPlayback = false
            };

            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false);

            Assert.False(needsSpawn);
            Assert.Contains("terminal spawn superseded by recording continued-tip", reason);
        }

        #endregion
    }
}
