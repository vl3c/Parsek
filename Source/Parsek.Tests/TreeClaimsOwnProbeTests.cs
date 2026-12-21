using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo TREE-CLAIMS-OWN-PROBE-RESPAWN-WRONG-ORBIT: a mission's tree claimed its own probe
    /// (decoupled with the parent continuing, off a parent whose ChildBranchPointId was a later
    /// branch point) as a BACKGROUND_EVENT vessel, ghosted the real probe the player was flying
    /// and re-spawned it from the predicted final orbit at a UT inside the recording. These
    /// cells pin each link of that chain.
    /// </summary>
    [Collection("Sequential")]
    public class TreeClaimsOwnProbeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TreeClaimsOwnProbeTests()
        {
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.ResetIsGhostedOverride();
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetIsGhostedOverride();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        private const uint MotherPid = 3001u;
        private const uint ProbePid = 1191013270u;
        private const string ProbeGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        private static Recording Rec(string id, uint pid, double start, double end,
            string parentBp = null, string childBp = null)
        {
            return new Recording
            {
                RecordingId = id,
                VesselPersistentId = pid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                ParentBranchPointId = parentBp,
                ChildBranchPointId = childBp,
                Points = new List<TrajectoryPoint>(),
            };
        }

        private static BranchPoint Bp(string id, BranchPointType type, double ut,
            string[] parents, string[] children, bool parentContinues = false)
        {
            return new BranchPoint
            {
                Id = id,
                Type = type,
                UT = ut,
                ParentRecordingIds = new List<string>(parents),
                ChildRecordingIds = new List<string>(children),
                ParentContinues = parentContinues,
            };
        }

        private static void AddEngineIgnition(Recording rec, double ut)
        {
            rec.PartEvents = new List<PartEvent>
            {
                new PartEvent
                {
                    ut = ut, partPersistentId = 77u, eventType = PartEventType.EngineIgnited,
                    partName = "ionEngine", moduleIndex = 0, value = 1f,
                },
            };
        }

        /// <summary>
        /// The save-46 shape: the mother R0 decouples the probe (JointBreak, parent continues),
        /// and R0's ChildBranchPointId is a LATER vessel-switch continuation, so the decouple is
        /// linked only through its ParentRecordingIds. The probe burned (EngineIgnited).
        /// </summary>
        private static RecordingTree LaytheShapeTree()
        {
            var tree = new RecordingTree { Id = "tree-laythe", RootRecordingId = "R0" };
            Recording r0 = Rec("R0", MotherPid, 100, 1000, childBp: "bp-switch");
            Recording r0b = Rec("R0b", MotherPid, 1000, 2000, parentBp: "bp-switch");
            Recording probe = Rec("P1", ProbePid, 500, 3000, parentBp: "bp-dec");
            AddEngineIgnition(probe, 800);
            foreach (Recording r in new[] { r0, r0b, probe })
            {
                r.TreeId = tree.Id;
                tree.Recordings[r.RecordingId] = r;
            }
            tree.BranchPoints.Add(Bp("bp-dec", BranchPointType.JointBreak, 500,
                new[] { "R0" }, new[] { "P1" }, parentContinues: true));
            tree.BranchPoints.Add(Bp("bp-switch", BranchPointType.VesselSwitchContinuation, 1000,
                new[] { "R0" }, new[] { "R0b" }));
            return tree;
        }

        // ---- (1) the lineage walk ----

        [Fact]
        public void Lineage_IncludesChildOfDecoupleThatIsNotTheParentsChildBranchPoint()
        {
            HashSet<uint> pids = GhostChainWalker.GetRootLineageVesselPids(LaytheShapeTree());
            Assert.Contains(MotherPid, pids);
            Assert.Contains(ProbePid, pids);
        }

        [Fact]
        public void TreeNeverClaimsItsOwnDecoupledProbe_AsBackgroundEvent()
        {
            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { LaytheShapeTree() }, 50);
            Assert.False(chains.ContainsKey(ProbePid));
            Assert.Empty(chains);
            Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                && l.Contains("a tree never claims a vessel it made"));
        }

        [Fact]
        public void Lineage_FollowsTheChildOfTheProbe_Downstream()
        {
            // The probe itself later separates a lander: that lander is the tree's too.
            RecordingTree tree = LaytheShapeTree();
            Recording probe = tree.Recordings["P1"];
            probe.ChildBranchPointId = "bp-lander";
            Recording lander = Rec("L1", 4004u, 2500, 3500, parentBp: "bp-lander");
            lander.TreeId = tree.Id;
            tree.Recordings["L1"] = lander;
            tree.BranchPoints.Add(Bp("bp-lander", BranchPointType.Undock, 2500,
                new[] { "P1" }, new[] { "L1" }));
            HashSet<uint> pids = GhostChainWalker.GetRootLineageVesselPids(tree);
            Assert.Contains(4004u, pids);
        }

        [Fact]
        public void Lineage_DoesNotFollowAForeignInventoryTransfer()
        {
            // A foreign vessel joins the tree through an InventoryTransfer (design 12.6): it is
            // claimed through its own transfer, never folded into the lineage.
            RecordingTree tree = LaytheShapeTree();
            Recording foreign = Rec("F1", 5005u, 600, 700, parentBp: "bp-xfer");
            foreign.TreeId = tree.Id;
            tree.Recordings["F1"] = foreign;
            tree.BranchPoints.Add(Bp("bp-xfer", BranchPointType.InventoryTransfer, 600,
                new[] { "R0" }, new[] { "F1" }));
            HashSet<uint> pids = GhostChainWalker.GetRootLineageVesselPids(tree);
            Assert.DoesNotContain(5005u, pids);
        }

        /// <summary>
        /// Save 46: each wrong respawn gave the probe a new pid, and the player flew it on under
        /// that pid, so its line went P1 (1191013270) -> 602284794 -> 1875483685 -> 1396786965
        /// -> 4203079808 through vessel-switch continuations, each piece burning. The old walk
        /// never reached P1, so the tree claimed the probe again under every respawn pid and the
        /// map stand-in `Ghost: Laythe 1` grew from one to three. None of them may be claimed.
        /// </summary>
        [Fact]
        public void RespawnPidChainOfTheProbe_IsNeverClaimed()
        {
            RecordingTree tree = LaytheShapeTree();
            uint[] respawnPids = { 602284794u, 1875483685u, 1396786965u, 4203079808u };
            string prev = "P1";
            for (int i = 0; i < respawnPids.Length; i++)
            {
                string id = "P" + (i + 2);
                string bpId = "bp-cont-" + (i + 1);
                tree.Recordings[prev].ChildBranchPointId = bpId;
                Recording next = Rec(id, respawnPids[i], 3000 + i * 1000, 4000 + i * 1000, parentBp: bpId);
                AddEngineIgnition(next, 3500 + i * 1000);
                next.TreeId = tree.Id;
                tree.Recordings[id] = next;
                tree.BranchPoints.Add(Bp(bpId, BranchPointType.VesselSwitchContinuation,
                    3000 + i * 1000, new[] { prev }, new[] { id }));
                prev = id;
            }

            HashSet<uint> lineage = GhostChainWalker.GetRootLineageVesselPids(tree);
            Assert.Contains(ProbePid, lineage);
            foreach (uint pid in respawnPids)
                Assert.Contains(pid, lineage);

            var chains = GhostChainWalker.ComputeAllGhostChains(new List<RecordingTree> { tree }, 50);
            Assert.Empty(chains);
            Assert.DoesNotContain(logLines, l => l.Contains("via BACKGROUND_EVENT"));
            Assert.Contains(logLines, l => l.Contains("Background-event scan: tree=tree-laythe left 5 recording(s)"));
        }

        /// <summary>
        /// The committed harness fixture `kerbin-splashdown-recorded` holds a real launch tree
        /// whose staged boosters and stages fired their engines after the separation. Before the
        /// fix the walker claimed six of the tree's own vessels as BACKGROUND_EVENT (lane FW-10's
        /// KSP.log: `Vessel PID=... claimed by tree=c05c834c... via BACKGROUND_EVENT`, six lines).
        /// A tree never claims a vessel one of its own recordings flies.
        /// </summary>
        [Fact]
        public void RealLaunchFixture_TreeClaimsNoneOfItsOwnVessels()
        {
            string saveDir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "kerbin-splashdown-recorded");
            ConfigNode[] scenarios = FixtureCorpus.ScenarioNodes(saveDir);
            Assert.NotNull(scenarios);
            var trees = new List<RecordingTree>();
            foreach (ConfigNode scen in scenarios)
                foreach (ConfigNode tn in scen.GetNodes("RECORDING_TREE"))
                {
                    RecordingTree tree = RecordingTree.Load(tn);
                    foreach (Recording rec in tree.Recordings.Values)
                    {
                        string precTxt = Path.Combine(saveDir, "Parsek", "Recordings", rec.RecordingId + ".prec.txt");
                        if (!File.Exists(precTxt)) continue;
                        ConfigNode node = FixtureCorpus.LoadTextNode(precTxt);
                        if (node != null) TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, rec);
                    }
                    trees.Add(tree);
                }
            Assert.Single(trees);
            RecordingTree launch = trees[0];

            var ownPids = new HashSet<uint>();
            int withTriggers = 0;
            foreach (Recording rec in launch.Recordings.Values)
            {
                if (rec.VesselPersistentId != 0u)
                    ownPids.Add(rec.VesselPersistentId);
                if (GhostingTriggerClassifier.HasGhostingTriggerEvents(rec))
                    withTriggers++;
            }
            // The shape the bug needs: several of the tree's own recordings carry trigger events.
            Assert.True(withTriggers >= 2, "fixture lost its trigger-event recordings: " + withTriggers);

            HashSet<uint> lineage = GhostChainWalker.GetRootLineageVesselPids(launch);
            foreach (uint pid in ownPids)
                Assert.Contains(pid, lineage);

            var chains = GhostChainWalker.ComputeAllGhostChains(trees, 0);
            foreach (uint pid in chains.Keys)
                Assert.DoesNotContain(pid, ownPids);
            Assert.DoesNotContain(logLines, l => l.Contains("via BACKGROUND_EVENT"));
        }

        // ---- (2) a chain resolved by its tip's live vessel ----

        private static Recording PredictedFinalOrbitTip()
        {
            var tip = new Recording
            {
                RecordingId = "tip",
                VesselPersistentId = ProbePid,
                RecordedVesselGuid = ProbeGuid,
                ExplicitStartUT = 500,
                ExplicitEndUT = 5000,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalPredicted = true,
            };
            tip.Points.Add(new TrajectoryPoint { ut = 500, bodyName = "Sun" });
            tip.Points.Add(new TrajectoryPoint { ut = 1000, bodyName = "Sun" });
            tip.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1000, endUT = 5000, isPredicted = true, bodyName = "Laythe", semiMajorAxis = 700000,
            });
            return tip;
        }

        private static GhostChain ChainFor(Recording tip) => new GhostChain
        {
            OriginalVesselPid = ProbePid,
            TipRecordingId = tip.RecordingId,
            SpawnUT = tip.EndUT,
            Links = new List<ChainLink>(),
        };

        [Fact]
        public void LiveTip_PastRecordedEnd_ResolvesTheChain()
        {
            Recording tip = PredictedFinalOrbitTip();
            Assert.Equal(1000, PredictedEndingTakeover.ResolveRecordedEndUT(tip));
            Assert.Equal(ParsekFlightSpawnHost.ChainResolvedLiveTipVessel,
                ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                    ProbePid, ChainFor(tip), tip, 1500, pid => pid == ProbePid, pid => ProbeGuid, 0u));
        }

        [Fact]
        public void LiveTip_BeforeRecordedEnd_KeepsTheChainRule()
        {
            // An F9 onto a vessel before its recorded flight ends (CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY).
            Recording tip = PredictedFinalOrbitTip();
            Assert.Null(ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                ProbePid, ChainFor(tip), tip, 900, pid => true, pid => ProbeGuid, 0u));
        }

        [Fact]
        public void TipWithoutPredictedTail_KeepsTheChainRule()
        {
            Recording tip = PredictedFinalOrbitTip();
            tip.OrbitSegments.Clear();
            tip.TerminalPredicted = false;
            tip.ExplicitEndUT = 1000;
            Assert.Null(ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                ProbePid, ChainFor(tip), tip, 1500, pid => true, pid => ProbeGuid, 0u));
        }

        [Fact]
        public void TipVesselNotInScene_KeepsTheChainRule()
        {
            Recording tip = PredictedFinalOrbitTip();
            Assert.Null(ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                ProbePid, ChainFor(tip), tip, 1500, pid => false, pid => ProbeGuid, 0u));
        }

        [Fact]
        public void AnotherLaunchWithTheSamePid_KeepsTheChainRule()
        {
            Recording tip = PredictedFinalOrbitTip();
            Assert.Null(ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                ProbePid, ChainFor(tip), tip, 1500, pid => true, pid => "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", 0u));
        }

        [Fact]
        public void ClaimOfAnotherVessel_KeepsTheChainRule()
        {
            // A station a later flight docks to: the tip flies another vessel.
            Recording tip = PredictedFinalOrbitTip();
            Assert.Null(ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                9999u, ChainFor(tip), tip, 1500, pid => true, pid => ProbeGuid, 0u));
        }

        [Fact]
        public void LiveTip_GuidUnknownOnEitherSide_KeepsTheChain()
        {
            // A guid-less tip, or a live vessel whose guid cannot be read: the vessel on the pid
            // may be another launch of the craft, so the chain stays held (PR 3387 review B).
            Recording tip = PredictedFinalOrbitTip();
            Assert.Null(ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                ProbePid, ChainFor(tip), tip, 1500, pid => true, pid => null, 0u));
            tip.RecordedVesselGuid = null;
            Assert.Null(ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                ProbePid, ChainFor(tip), tip, 1500, pid => true, pid => ProbeGuid, 0u));
        }

        [Fact]
        public void LiveTip_ThatRolledOutFreshInThisScene_KeepsTheChain()
        {
            // After a Rewind-to-Launch holds the claimed vessel, a fresh rollout of the same craft
            // carries its baked pid: it is not the tip's vessel whatever the guids say.
            Recording tip = PredictedFinalOrbitTip();
            Assert.Null(ParsekFlightSpawnHost.ResolveChainResolvedByLiveTipVessel(
                ProbePid, ChainFor(tip), tip, 1500, pid => true, pid => ProbeGuid, ProbePid));
        }

        // ---- (3) a tree-leaf spawn of a leaf a ghost chain holds ----

        [Fact]
        public void LeafThatIsAnActiveChainTip_IsHeld()
        {
            Recording tip = PredictedFinalOrbitTip();
            var chains = new Dictionary<uint, GhostChain> { { ProbePid, ChainFor(tip) } };
            Assert.NotNull(ParsekFlightSpawnHost.FindActiveChainHoldingLeaf(chains, tip, 1500));
        }

        [Fact]
        public void LeafOfAChainPastItsSpawnUT_OrTerminated_IsNotHeld()
        {
            Recording tip = PredictedFinalOrbitTip();
            GhostChain chain = ChainFor(tip);
            var chains = new Dictionary<uint, GhostChain> { { ProbePid, chain } };
            Assert.Null(ParsekFlightSpawnHost.FindActiveChainHoldingLeaf(chains, tip, 5000));
            chain.IsTerminated = true;
            Assert.Null(ParsekFlightSpawnHost.FindActiveChainHoldingLeaf(chains, tip, 1500));
        }

        [Fact]
        public void LeafNoChainHolds_IsNotHeld()
        {
            Recording tip = PredictedFinalOrbitTip();
            Recording other = Rec("other", 42u, 0, 10);
            var chains = new Dictionary<uint, GhostChain> { { ProbePid, ChainFor(tip) } };
            Assert.Null(ParsekFlightSpawnHost.FindActiveChainHoldingLeaf(chains, other, 1500));
            Assert.Null(ParsekFlightSpawnHost.FindActiveChainHoldingLeaf(null, tip, 1500));
        }

        // ---- (4) a terminal-orbit spawn inside the recording around another body ----

        private static Recording SunThenJoolRecording()
        {
            var rec = new Recording { RecordingId = "probe", ExplicitStartUT = 100, ExplicitEndUT = 5000 };
            rec.OrbitSegments.Add(new OrbitSegment { startUT = 100, endUT = 2000, bodyName = "Sun" });
            rec.OrbitSegments.Add(new OrbitSegment { startUT = 2000, endUT = 5000, bodyName = "Jool", isPredicted = true });
            return rec;
        }

        [Fact]
        public void SpawnInsideRecording_AroundAnotherBody_IsNamed()
        {
            // The save-46 respawn: the Sun conic carried back to a UT the probe was in Jool's sphere.
            Assert.Equal("Jool", VesselSpawner.ResolveRecordedBodyContradictingTerminal(
                SunThenJoolRecording(), "Sun", 2500));
        }

        [Fact]
        public void SpawnInsideRecording_OnTheSameBody_IsNotJudged()
        {
            Assert.Null(VesselSpawner.ResolveRecordedBodyContradictingTerminal(
                SunThenJoolRecording(), "Jool", 2500));
        }

        [Fact]
        public void SpawnAtOrPastTheEnd_IsNotJudged()
        {
            Assert.Null(VesselSpawner.ResolveRecordedBodyContradictingTerminal(
                SunThenJoolRecording(), "Sun", 5000));
            Assert.Null(VesselSpawner.ResolveRecordedBodyContradictingTerminal(
                SunThenJoolRecording(), "Sun", 4999.5));
            Assert.Null(VesselSpawner.ResolveRecordedBodyContradictingTerminal(
                SunThenJoolRecording(), "Sun", 9000));
        }

        [Fact]
        public void SpawnInsideAGapNoSegmentCovers_IsNotJudged()
        {
            Recording rec = SunThenJoolRecording();
            rec.OrbitSegments.RemoveAt(1);
            Assert.Null(VesselSpawner.ResolveRecordedBodyContradictingTerminal(rec, "Sun", 2500));
        }

        // ---- the stock-fate questions do not read a ghost chain's despawn as stock's ----

        [Fact]
        public void VesselHeldByGhostChain_AnotherLaunchOnTheSamePid_DoesNotHoldTheRecording()
        {
            // Launch A of a craft (pid P, guid gA) ended in a predicted touchdown stock deleted;
            // relaunch B carries the baked pid P and a later mission's chain holds B. A is not
            // held: its stock-fate refusal stands, so its capsule is not spawned back (PR 3387
            // review A).
            const string relaunchGuid = "cccccccccccccccccccccccccccccccc";
            GhostPlaybackLogic.SetIsGhostedOverride(pid => pid == ProbePid,
                pid => pid == ProbePid ? relaunchGuid : null);
            Assert.False(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { RecordingId = "A", VesselPersistentId = ProbePid, RecordedVesselGuid = ProbeGuid }));
            Assert.Contains(logLines, l => l.Contains("[Spawner]") && l.Contains("as another launch"));
            // The held vessel IS the recording's launch: held.
            Assert.True(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { RecordingId = "B", VesselPersistentId = ProbePid, RecordedVesselGuid = relaunchGuid }));
            // A guid unknown on either side keeps the pid match.
            Assert.True(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { RecordingId = "C", VesselPersistentId = ProbePid }));
            GhostPlaybackLogic.SetIsGhostedOverride(pid => pid == ProbePid, pid => null);
            Assert.True(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { RecordingId = "A", VesselPersistentId = ProbePid, RecordedVesselGuid = ProbeGuid }));
            // The spawned pid is a Parsek spawn pid: pid-only.
            GhostPlaybackLogic.SetIsGhostedOverride(pid => pid == ProbePid,
                pid => pid == ProbePid ? relaunchGuid : null);
            Assert.True(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { VesselPersistentId = 1u, SpawnedVesselPersistentId = ProbePid, RecordedVesselGuid = ProbeGuid }));
        }

        [Fact]
        public void VesselHeldByGhostChain_IsRecognised_ByOwnOrSpawnedPid()
        {
            GhostPlaybackLogic.SetIsGhostedOverride(pid => pid == ProbePid);
            Assert.True(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { VesselPersistentId = ProbePid }));
            Assert.True(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { VesselPersistentId = 1u, SpawnedVesselPersistentId = ProbePid }));
            Assert.False(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { VesselPersistentId = 1u }));
            Assert.False(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(null));
            GhostPlaybackLogic.ResetIsGhostedOverride();
            Assert.False(GhostPlaybackLogic.IsVesselOfRecordingHeldByGhostChain(
                new Recording { VesselPersistentId = ProbePid }));
        }
    }
}
