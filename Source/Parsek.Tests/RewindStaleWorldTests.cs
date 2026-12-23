using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REWIND-MIRROR-VESSELS-NOT-REMOVED (Phase 2 of the restored-world reconcile): a vessel the
    /// restored save holds that committed history the save does not hold says left at or before
    /// the landing UT is removed (no ledger row, no payout), and one a later flight left
    /// elsewhere is replaced by that flight's replay (owner ruling Q1: the ship where my
    /// re-flight left it); a recovery or a Tracking Station termination after the landing is the
    /// holds' (owner ruling Q2: the ship exists until terminated).
    /// </summary>
    [Collection("Sequential")]
    public class RewindStaleWorldTests : IDisposable
    {
        private const double LandingUT = 1000.0;
        private const uint ShipPid = 42u;
        private const string ShipGuid = "11111111111111111111111111111111";
        private const string OtherGuid = "22222222222222222222222222222222";

        private readonly List<string> logLines = new List<string>();

        public RewindStaleWorldTests()
        {
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            StockDebrisSettings.MaxPersistentDebrisForTesting = null;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            StockDebrisSettings.MaxPersistentDebrisForTesting = null;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        private static Recording Leg(string id, double startUT, double endUT, TerminalState? terminal,
            uint pid = ShipPid, string guid = ShipGuid, string treeId = null)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Ship " + id,
                TreeId = treeId ?? "t-" + id,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                TerminalStateValue = terminal,
            };
        }

        private static RewindSpawnScope.RewindSaveInventory Inventory(params string[] knownIds)
        {
            var inv = new RewindSpawnScope.RewindSaveInventory { HasParsekScenario = true };
            inv.Vessels.Add((ShipPid, ShipGuid));
            foreach (string id in knownIds)
                inv.KnownRecordingIds.Add(id);
            return inv;
        }

        private static GameAction Row(GameActionType type, string recId, double ut)
        {
            return new GameAction { Type = type, RecordingId = recId, UT = ut, RecoveredVesselPid = ShipPid };
        }

        private static RewindSpawnScope.StaleWorldDecision Decide(
            List<Recording> legs, RewindSpawnScope.RewindSaveInventory inv,
            List<GameAction> ledger = null, List<ReFlyInvokeHold.ChangeClaim> claims = null,
            ICollection<string> inactive = null, string exemptTree = null, List<Recording> all = null)
        {
            return RewindSpawnScope.ClassifyStaleWorldVessel(
                ShipPid, ShipGuid, legs, all ?? legs, LandingUT, inv, inactive, exemptTree, ledger, claims);
        }

        // ---- Q1: a later flight left the ship elsewhere ----

        [Fact]
        public void Q1_ReFlownOldShipEndedElsewhere_IsReplacedByTheLaterFlight()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var reflight = Leg("reflight", 500, 700, TerminalState.Landed);

            var d = Decide(new List<Recording> { original, reflight }, Inventory("orig"));

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Replace, d.Verdict);
            Assert.Same(reflight, d.Recording);
            Assert.Equal("ended Landed", d.Reason);
            Assert.Equal(700.0, d.EventUT);
        }

        [Fact]
        public void Q1_ReFlightStillFlyingAtTheLanding_IsReplacedUnderWay()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var reflight = Leg("reflight", 500, 1500, TerminalState.Landed);

            var d = Decide(new List<Recording> { original, reflight }, Inventory("orig"));

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Replace, d.Verdict);
            Assert.Same(reflight, d.Recording);
            Assert.Equal("under-way at the landing", d.Reason);
        }

        [Fact]
        public void LatestLegKnownToTheSave_IsNotTouched()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var reflight = Leg("reflight", 500, 700, TerminalState.Landed);

            var d = Decide(new List<Recording> { original, reflight }, Inventory("orig", "reflight"));

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, d.Verdict);
        }

        [Fact]
        public void LatestLegOfAChainTheSaveKnows_IsNotTouched()
        {
            var reflight = Leg("reflight", 500, 700, TerminalState.Landed);
            reflight.ChainId = "c1";
            var inv = Inventory();
            inv.KnownChainKeys.Add(RewindSpawnScope.RewindSaveInventory.ChainKey(reflight.TreeId, "c1", ShipPid));

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None,
                Decide(new List<Recording> { reflight }, inv).Verdict);
        }

        [Fact]
        public void LaterFlightWhoseEndSpawnIsRefused_KeepsTheShip()
        {
            var reflight = Leg("reflight", 500, 700, TerminalState.Landed);
            reflight.ChainBranch = 1;

            var d = Decide(new List<Recording> { reflight }, Inventory());

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.KeepRefused, d.Verdict);
            Assert.Contains("chain branch", d.Reason);
        }

        [Fact]
        public void LaterFlightWhoseEndSpawnAnotherGateRefuses_KeepsTheShip()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var reflight = Leg("reflight", 500, 700, TerminalState.Landed);
            var legs = new List<Recording> { original, reflight };
            var asked = new List<string>();
            Func<Recording, string> refuses = r => { asked.Add(r.RecordingId); return "debris not kept"; };

            var d = RewindSpawnScope.ClassifyStaleWorldVessel(
                ShipPid, ShipGuid, legs, legs, LandingUT, Inventory("orig"), null, null, null, null, refuses);

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.KeepRefused, d.Verdict);
            Assert.Equal("its end spawn is refused: debris not kept", d.Reason);
            Assert.Equal(new[] { "reflight" }, asked);

            // A gate that lets it spawn, or none given: replaced as before.
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Replace, RewindSpawnScope.ClassifyStaleWorldVessel(
                ShipPid, ShipGuid, legs, legs, LandingUT, Inventory("orig"), null, null, null, null,
                r => null).Verdict);

            // A flight still under way at the landing is replaced regardless (its end is the replay's).
            var underWay = Leg("uw", 500, 1500, TerminalState.Landed);
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Replace, RewindSpawnScope.ClassifyStaleWorldVessel(
                ShipPid, ShipGuid, new List<Recording> { original, underWay }, null, LandingUT,
                Inventory("orig"), null, null, null, null, refuses).Verdict);

            // The plan passes the gate through and counts the keep.
            var plan = RewindSpawnScope.ResolveStaleWorldPlan(
                new List<(uint pid, string guid)> { (ShipPid, ShipGuid) }, null, (p, g) => legs, legs,
                LandingUT, Inventory("orig"), null, null, null, null,
                RewindSpawnScope.RestoredWorldContextPlainRewind, refuses);
            Assert.Equal(1, plan.KeptRefused);
            Assert.Equal(0, plan.Replaced);
            Assert.Contains(logLines, l => l.Contains("Restored-world stale vessel (plain-rewind): keep pid=42")
                && l.Contains("its end spawn is refused: debris not kept"));
        }

        private static Recording SpawnableEnd(bool debris)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "ORBITING");
            snapshot.AddValue("type", debris ? "Debris" : "Ship");
            var rec = Leg("end", 500, 700, TerminalState.Orbiting);
            rec.IsDebris = debris;
            rec.VesselSnapshot = snapshot;
            return rec;
        }

        [Fact]
        public void ReplaceEndSpawnGate_ReadsTheSpawnPathsOtherGates()
        {
            // The stock debris setting keeps no debris: the replay would bring nothing back.
            StockDebrisSettings.MaxPersistentDebrisForTesting = 0;
            Assert.Equal(GhostPlaybackLogic.DebrisNotKeptByStockSettingReason,
                ParsekScenario.StaleWorldReplaceEndSpawnRefusal(SpawnableEnd(debris: true)));
            Assert.Null(ParsekScenario.StaleWorldReplaceEndSpawnRefusal(SpawnableEnd(debris: false)));
            StockDebrisSettings.MaxPersistentDebrisForTesting = 25;
            Assert.Null(ParsekScenario.StaleWorldReplaceEndSpawnRefusal(SpawnableEnd(debris: true)));

            // A destroyed spawn and the #573 rewind-target block are refusals too.
            var destroyed = SpawnableEnd(debris: false);
            destroyed.VesselDestroyed = true;
            Assert.Equal("vessel destroyed", ParsekScenario.StaleWorldReplaceEndSpawnRefusal(destroyed));
            var rewound = SpawnableEnd(debris: false);
            rewound.SpawnSuppressedByRewind = true;
            rewound.SpawnSuppressedByRewindReason = ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            Assert.Contains("#573", ParsekScenario.StaleWorldReplaceEndSpawnRefusal(rewound));

            // The transient spawn state is not read: the Replace clears it.
            var spawnedBefore = SpawnableEnd(debris: false);
            spawnedBefore.VesselSpawned = true;
            spawnedBefore.SpawnedVesselPersistentId = 99u;
            Assert.Null(ParsekScenario.StaleWorldReplaceEndSpawnRefusal(spawnedBefore));
        }

        // ---- Q2: recovered or terminated, before and after the landing ----

        [Fact]
        public void Q2_TerminatedAfterTheLanding_IsLeftToTheHolds()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var ledger = new List<GameAction> { Row(GameActionType.VesselTerminated, "orig", 1500) };

            var d = Decide(new List<Recording> { original }, Inventory("orig"), ledger);

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.LeftToHolds, d.Verdict);
            Assert.Equal("terminated after the landing (ledger row)", d.Reason);
            Assert.Equal(1500.0, d.EventUT);
        }

        [Fact]
        public void Q2_TerminatedAfterTheRewind_IsHeldUntilTheTermination()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var ledger = new List<GameAction> { Row(GameActionType.VesselTerminated, "orig", 1500) };

            var held = ReFlyInvokeHold.Classify(
                new List<(uint, string)> { (ShipPid, ShipGuid) }, null, new List<Recording> { original },
                ledger, LandingUT, out _);

            var entry = Assert.Single(held);
            Assert.Equal(1500.0, entry.FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceTerminated, entry.Evidence);
        }

        [Fact]
        public void Q2_RecoveryAndTerminationAfterTheRewind_TheEarlierWins()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var ledger = new List<GameAction>
            {
                Row(GameActionType.VesselTerminated, "orig", 1800),
                Row(GameActionType.VesselRecovered, "orig", 1600),
            };
            var entry = Assert.Single(ReFlyInvokeHold.Classify(
                new List<(uint, string)> { (ShipPid, ShipGuid) }, null, new List<Recording> { original },
                ledger, LandingUT, out _));
            Assert.Equal(1600.0, entry.FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceRecovery, entry.Evidence);
        }

        [Fact]
        public void Q2_TerminationRowOnADestroyedLeg_HoldsNothing()
        {
            var destroyed = Leg("d", 100, 300, TerminalState.Destroyed);
            var ledger = new List<GameAction> { Row(GameActionType.VesselTerminated, "d", 1500) };
            Assert.Empty(ReFlyInvokeHold.Classify(
                new List<(uint, string)> { (ShipPid, ShipGuid) }, null, new List<Recording> { destroyed },
                ledger, LandingUT, out _));
        }

        [Fact]
        public void TerminatedBeforeTheLanding_IsRemoved()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var ledger = new List<GameAction> { Row(GameActionType.VesselTerminated, "orig", 800) };

            var d = Decide(new List<Recording> { original }, Inventory("orig"), ledger);

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Left, d.Verdict);
            Assert.Equal("terminated in the Tracking Station (ledger row)", d.Reason);
            Assert.Equal(800.0, d.EventUT);
        }

        [Fact]
        public void RecoveredBeforeTheLanding_IsRemoved()
        {
            var original = Leg("orig", 100, 300, TerminalState.Landed);
            var ledger = new List<GameAction> { Row(GameActionType.VesselRecovered, "orig", 800) };

            var d = Decide(new List<Recording> { original }, Inventory("orig"), ledger);

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Left, d.Verdict);
            Assert.Equal("recovered (ledger row)", d.Reason);
        }

        [Fact]
        public void RowBeforeTheLanding_ThenFlownAgain_IsNotARemovalByTheRow()
        {
            var original = Leg("orig", 100, 300, TerminalState.Landed);
            var later = Leg("later", 850, 900, TerminalState.Orbiting);
            var ledger = new List<GameAction> { Row(GameActionType.VesselRecovered, "orig", 800) };

            var d = Decide(new List<Recording> { original, later }, Inventory("orig"), ledger);

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Replace, d.Verdict);
            Assert.Same(later, d.Recording);
        }

        [Fact]
        public void RowOnADestroyedLeg_IsNoDeparture()
        {
            Assert.False(RewindSpawnScope.IsVesselLeavingRow(
                Row(GameActionType.VesselRecovered, "d", 800), Leg("d", 100, 300, TerminalState.Destroyed), out _));
            Assert.True(RewindSpawnScope.IsVesselLeavingRow(
                Row(GameActionType.VesselTerminated, "o", 800), Leg("o", 100, 300, TerminalState.Orbiting), out bool t));
            Assert.True(t);
            Assert.False(RewindSpawnScope.IsVesselLeavingRow(
                Row(GameActionType.VesselTerminated, "x", 800), Leg("o", 100, 300, TerminalState.Orbiting), out _));
            Assert.False(RewindSpawnScope.IsVesselLeavingRow(
                Row(GameActionType.VesselTerminated, "o", double.NaN), Leg("o", 100, 300, TerminalState.Orbiting), out _));
        }

        // ---- The later flight's own ending ----

        [Theory]
        [InlineData(TerminalState.Recovered, "ended recovered")]
        [InlineData(TerminalState.Destroyed, "ended destroyed")]
        [InlineData(TerminalState.Docked, "ended docked away")]
        [InlineData(TerminalState.Boarded, "ended boarded")]
        public void LaterFlightThatLeftTheWorld_RemovesTheShip(TerminalState terminal, string reason)
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var later = Leg("later", 500, 700, terminal);

            var d = Decide(new List<Recording> { original, later }, Inventory("orig"));

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Left, d.Verdict);
            Assert.Equal(reason, d.Reason);
            Assert.Same(later, d.Recording);
        }

        [Fact]
        public void LaterFlightEndingInAPredictedCrash_IsLeftToTheCrashReconciler()
        {
            var later = Leg("later", 500, 700, TerminalState.Destroyed);
            later.TerminalPredicted = true;

            var d = Decide(new List<Recording> { later }, Inventory());

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.LeavePredicted, d.Verdict);
        }

        [Fact]
        public void LegStartingAtOrAfterTheLanding_IsLeftToTheHolds()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var future = Leg("future", 1200, 1300, TerminalState.Recovered);

            var d = Decide(new List<Recording> { original, future }, Inventory("orig"));

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.LeftToHolds, d.Verdict);
            Assert.Same(future, d.Recording);
        }

        [Fact]
        public void InactiveAndSessionTreeLegs_DoNotCount()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var superseded = Leg("sup", 500, 700, TerminalState.Recovered);
            var session = Leg("sess", 500, 700, TerminalState.Recovered, treeId: "session");
            var legs = new List<Recording> { original, superseded, session };

            var d = Decide(legs, Inventory("orig"), inactive: new HashSet<string> { "sup" }, exemptTree: "session");

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, d.Verdict);
        }

        [Fact]
        public void NoLegs_OrNoInventory_OrNoLanding_DecidesNothing()
        {
            var later = Leg("later", 500, 700, TerminalState.Recovered);
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, Decide(null, Inventory()).Verdict);
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, RewindSpawnScope.ClassifyStaleWorldVessel(
                ShipPid, ShipGuid, new List<Recording> { later }, null, LandingUT, null, null, null, null, null).Verdict);
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, RewindSpawnScope.ClassifyStaleWorldVessel(
                ShipPid, ShipGuid, new List<Recording> { later }, null, double.NaN, Inventory(), null, null, null, null).Verdict);
        }

        // ---- Gap (a): a later flight docked into the ship ----

        private static ReFlyInvokeHold.ChangeClaim Dock(string recId, double ut, string guid = ShipGuid, string kind = "dock")
        {
            return new ReFlyInvokeHold.ChangeClaim
            {
                Pid = ShipPid, LaunchGuid = guid, UT = ut, RecordingId = recId, Kind = kind,
            };
        }

        [Fact]
        public void GapA_DockedIntoByAFlightTheSaveDoesNotHold_IsRemoved()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var docker = Leg("docker", 400, 600, TerminalState.Docked, pid: 77u, guid: OtherGuid);
            var all = new List<Recording> { original, docker };

            var d = Decide(new List<Recording> { original }, Inventory("orig"),
                claims: new List<ReFlyInvokeHold.ChangeClaim> { Dock("docker", 600) }, all: all);

            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Left, d.Verdict);
            Assert.Same(docker, d.Recording);
            Assert.Equal(600.0, d.EventUT);
            Assert.StartsWith("docked into by 'Ship docker'", d.Reason);
        }

        [Fact]
        public void GapA_Mirrors_KnownDockerLaterDockOtherGuidBoardOrFlownOn_KeepTheShip()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var docker = Leg("docker", 400, 600, TerminalState.Docked, pid: 77u, guid: OtherGuid);
            var all = new List<Recording> { original, docker };
            var legs = new List<Recording> { original };

            // The save holds the docker's recording: the dock is the save's own past.
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, Decide(legs, Inventory("orig", "docker"),
                claims: new List<ReFlyInvokeHold.ChangeClaim> { Dock("docker", 600) }, all: all).Verdict);
            // After the landing: the holds' claim.
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, Decide(legs, Inventory("orig"),
                claims: new List<ReFlyInvokeHold.ChangeClaim> { Dock("docker", 1100) }, all: all).Verdict);
            // Another launch of the craft, or an unknown guid: never by pid alone.
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, Decide(legs, Inventory("orig"),
                claims: new List<ReFlyInvokeHold.ChangeClaim> { Dock("docker", 600, OtherGuid) }, all: all).Verdict);
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, Decide(legs, Inventory("orig"),
                claims: new List<ReFlyInvokeHold.ChangeClaim> { Dock("docker", 600, null) }, all: all).Verdict);
            // A boarding kerbal leaves the ship standing.
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, Decide(legs, Inventory("orig"),
                claims: new List<ReFlyInvokeHold.ChangeClaim> { Dock("docker", 600, kind: "board") }, all: all).Verdict);
            // The docker is no longer on the timeline.
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None, Decide(legs, Inventory("orig"),
                claims: new List<ReFlyInvokeHold.ChangeClaim> { Dock("docker", 600) },
                inactive: new HashSet<string> { "docker" }, all: all).Verdict);
            // The ship flew on after the dock (an undock): its own later leg decides.
            var flownOn = Leg("flownOn", 650, 900, TerminalState.Orbiting);
            var d = Decide(new List<Recording> { original, flownOn }, Inventory("orig"),
                claims: new List<ReFlyInvokeHold.ChangeClaim> { Dock("docker", 600) },
                all: new List<Recording> { original, docker, flownOn });
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Replace, d.Verdict);
            Assert.Same(flownOn, d.Recording);
        }

        [Fact]
        public void GapA_DockClaimsInTheWindow_OnlyAtOrBeforeTheLanding()
        {
            var tree = new RecordingTree { Id = "tree-dock" };
            var docker = Leg("docker", 400, 600, null, pid: 77u, guid: OtherGuid, treeId: tree.Id);
            tree.Recordings[docker.RecordingId] = docker;
            tree.RootRecordingId = docker.RecordingId;
            var (bp, child) = ParsekFlight.BuildMergeBranchData(
                new List<string> { "docker" }, tree.Id, 600.0, BranchPointType.Dock, 77u, "Docker",
                branchPartnerPid: ShipPid, branchPartnerGuid: ShipGuid);
            tree.BranchPoints.Add(bp);
            child.TreeId = tree.Id;
            tree.Recordings[child.RecordingId] = child;
            var trees = new List<RecordingTree> { tree };

            var inWindow = ReFlyInvokeHold.CollectChangeClaimsInWindow(
                trees, double.NegativeInfinity, LandingUT, null, out _);
            var claim = Assert.Single(inWindow);
            Assert.Equal(ShipPid, claim.Pid);
            Assert.Equal("docker", claim.RecordingId);
            Assert.Equal(RewindSpawnScope.StaleWorldDockClaimKind, claim.Kind);

            Assert.Empty(ReFlyInvokeHold.CollectChangeClaimsInWindow(
                trees, double.NegativeInfinity, 599.0, null, out _));
            // The holds' window (after the rewind UT) is unchanged.
            Assert.Empty(ReFlyInvokeHold.CollectChangeClaims(trees, LandingUT, null, out _));
            Assert.Single(ReFlyInvokeHold.CollectChangeClaims(trees, 500.0, null, out _));
        }

        private static List<RecordingTree> UnstampedDockTree(out Recording docker)
        {
            var tree = new RecordingTree { Id = "tree-klaw" };
            docker = Leg("docker", 400, 600, null, pid: 77u, guid: OtherGuid, treeId: tree.Id);
            tree.Recordings[docker.RecordingId] = docker;
            tree.RootRecordingId = docker.RecordingId;
            var (bp, child) = ParsekFlight.BuildMergeBranchData(
                new List<string> { "docker" }, tree.Id, 600.0, BranchPointType.Dock, 77u, "Docker",
                branchPartnerPid: ShipPid, branchPartnerGuid: null);
            tree.BranchPoints.Add(bp);
            child.TreeId = tree.Id;
            tree.Recordings[child.RecordingId] = child;
            return new List<RecordingTree> { tree };
        }

        [Fact]
        public void GapA_UnstampedDockIntoASpaceObject_TakesTheRocksGuid_AndRemovesIt()
        {
            // A klaw grab recorded before the partner guid was stamped: the claim names the
            // asteroid by pid only. A space object's pid is not craft-baked, so the rock's own
            // guid identifies it, as in the holds.
            List<RecordingTree> trees = UnstampedDockTree(out Recording docker);
            var rocks = new Dictionary<uint, string> { { ShipPid, ShipGuid } };

            var claims = RewindSpawnScope.CollectStaleWorldDockClaims(
                trees, LandingUT, null, rocks, null, out int skipped, out int spaceObjects, out int witnessed);

            var claim = Assert.Single(claims);
            Assert.Equal(ShipGuid, claim.LaunchGuid);
            Assert.Equal(0, skipped);
            Assert.Equal(1, spaceObjects);
            Assert.Equal(0, witnessed);
            var d = Decide(null, Inventory(), claims: claims, all: new List<Recording> { docker });
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.Left, d.Verdict);
            Assert.StartsWith("docked into by 'Ship docker'", d.Reason);

            // Not a space object of the world: the unstamped claim stays unmatched.
            var unmatched = RewindSpawnScope.CollectStaleWorldDockClaims(
                trees, LandingUT, null, new Dictionary<uint, string>(), null, out _, out spaceObjects, out _);
            Assert.Equal(0, spaceObjects);
            Assert.Null(Assert.Single(unmatched).LaunchGuid);
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None,
                Decide(null, Inventory(), claims: unmatched, all: new List<Recording> { docker }).Verdict);
        }

        [Fact]
        public void GapA_SkippedClaimant_DoesNotClaim()
        {
            List<RecordingTree> trees = UnstampedDockTree(out Recording docker);
            var rocks = new Dictionary<uint, string> { { ShipPid, ShipGuid } };

            var claims = RewindSpawnScope.CollectStaleWorldDockClaims(
                trees, LandingUT, id => id == "docker", rocks, null, out int skipped, out _, out _);

            Assert.Empty(claims);
            Assert.Equal(1, skipped);
            Assert.Equal(RewindSpawnScope.StaleWorldVerdict.None,
                Decide(null, Inventory(), claims: claims, all: new List<Recording> { docker }).Verdict);
        }

        [Fact]
        public void DockClaimantFilter_SkipsSupersededAndSessionSuppressedClaimants()
        {
            // The active Re-Fly session suppresses its origin's subtree: the origin's dock may be
            // re-flown, so it never removes a vessel, as in the Re-Fly start hold.
            var origin = new Recording { RecordingId = "rec_origin", TreeId = "tree_1", VesselPersistentId = 1001u };
            var outside = new Recording { RecordingId = "rec_outside", TreeId = "tree_1", VesselPersistentId = 1003u };
            var tree = new RecordingTree { Id = "tree_1", TreeName = "Test_tree_1" };
            tree.AddOrReplaceRecording(origin);
            tree.AddOrReplaceRecording(outside);
            RecordingStore.AddRecordingWithTreeForTesting(origin, "tree_1");
            RecordingStore.AddRecordingWithTreeForTesting(outside, "tree_1");
            RecordingStore.CommittedTrees.Add(tree);
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess_1", TreeId = "tree_1", ActiveReFlyRecordingId = "rec_provisional",
                    OriginChildRecordingId = "rec_origin", RewindPointId = "rp_1", InvokedUT = 0.0,
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            SessionSuppressionState.ResetForTesting();
            var supersedes = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "rel_1", OldRecordingId = "rec_old", NewRecordingId = "rec_new" },
            };

            Func<string, bool> skipped = ParsekScenario.BuildStaleWorldDockClaimantFilter(supersedes);

            Assert.True(skipped("rec_origin"));
            Assert.True(skipped("rec_old"));
            Assert.False(skipped("rec_outside"));
            Assert.False(skipped("rec_new"));

            scenario.ActiveReFlySessionMarker = null;
            SessionSuppressionState.ResetForTesting();
            Assert.False(ParsekScenario.BuildStaleWorldDockClaimantFilter(null)("rec_origin"));
        }

        // ---- Gap (b): a later flight still under way at the landing is latched, not skipped ----

        [Fact]
        public void GapB_UnderWayRecordingWhoseSaveCopyIsPositivelyItsLaunch_IsLatched()
        {
            var inv = Inventory();
            var underWay = Leg("uw", 500, 1500, TerminalState.Orbiting);
            var verdict = RewindSpawnScope.ClassifyUnknownHistory(
                underWay, new List<Recording> { underWay }, LandingUT, inv, null, null, null, out string reason);
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.LatchSpanning, verdict);
            Assert.StartsWith("under-way", reason);
            Assert.Contains("stale", reason);
        }

        [Fact]
        public void GapB_Mirrors_PidOnlyOrEndedOrKnownChain_StaySkippedPresent()
        {
            var inv = Inventory();
            // A guid-less recording matches the save's vessel by pid only: never positive.
            var pidOnly = Leg("p", 500, 1500, TerminalState.Orbiting, guid: null);
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedPresent, RewindSpawnScope.ClassifyUnknownHistory(
                pidOnly, new List<Recording> { pidOnly }, LandingUT, inv, null, null, null, out _));
            // Ended before the landing: the stale-world pass decides the copy.
            var ended = Leg("e", 500, 700, TerminalState.Orbiting);
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedPresent, RewindSpawnScope.ClassifyUnknownHistory(
                ended, new List<Recording> { ended }, LandingUT, inv, null, null, null, out _));
            // The save knows the chain: its copy is that chain's own state.
            var chained = Leg("c", 500, 1500, TerminalState.Orbiting);
            chained.ChainId = "c1";
            inv.KnownChainKeys.Add(RewindSpawnScope.RewindSaveInventory.ChainKey(chained.TreeId, "c1", ShipPid));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedPresent, RewindSpawnScope.ClassifyUnknownHistory(
                chained, new List<Recording> { chained }, LandingUT, inv, null, null, null, out _));
        }

        // ---- The pass: identity, exclusions, latch sets, logs ----

        [Fact]
        public void IdentityLegLookup_ResolvesByGuidAndPid_NeverByPidAlone()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting, treeId: "t1");
            var reflight = Leg("reflight", 500, 700, TerminalState.Landed, treeId: "t2");
            var t1 = new RecordingTree { Id = "t1", RootRecordingId = "orig" };
            t1.AddOrReplaceRecording(original);
            var t2 = new RecordingTree { Id = "t2", RootRecordingId = "reflight" };
            t2.AddOrReplaceRecording(reflight);
            var all = new List<Recording> { original, reflight };
            var lookup = RewindSpawnScope.BuildIdentityLegLookup(
                VesselIdentity.Resolve(new[] { t1, t2 }, null), all);

            var legs = lookup(ShipPid, ShipGuid);
            Assert.NotNull(legs);
            Assert.Equal(2, legs.Count);
            Assert.Null(lookup(ShipPid, null));
            Assert.Null(lookup(ShipPid, OtherGuid));
            Assert.Null(lookup(99u, ShipGuid));
        }

        [Fact]
        public void Plan_DecidesEachWorldVessel_ExcludesPids_LatchesTheReplacement_LogsEach()
        {
            var original = Leg("orig", 100, 300, TerminalState.Orbiting);
            var reflight = Leg("reflight", 500, 700, TerminalState.Landed);
            reflight.ChainId = "c1";
            reflight.ChainIndex = 1;
            var head = Leg("head", 400, 500, null, treeId: reflight.TreeId);
            head.ChainId = "c1";
            head.ChainIndex = 0;
            const uint goner = 43u;
            const string gonerGuid = "33333333333333333333333333333333";
            var gone = Leg("gone", 100, 300, TerminalState.Landed, pid: goner, guid: gonerGuid);
            var all = new List<Recording> { original, reflight, head, gone };
            var ledger = new List<GameAction> { Row(GameActionType.VesselRecovered, "gone", 800) };
            Func<uint, string, List<Recording>> legsOf = (pid, guid) =>
                pid == ShipPid ? new List<Recording> { original, head, reflight }
                : pid == goner ? new List<Recording> { gone }
                : null;
            var world = new List<(uint pid, string guid)> { (ShipPid, ShipGuid), (goner, gonerGuid), (7u, null), (8u, null) };

            var plan = RewindSpawnScope.ResolveStaleWorldPlan(
                world, new HashSet<uint> { 8u }, legsOf, all, LandingUT, Inventory("orig", "gone"),
                null, null, ledger, null, RewindSpawnScope.RestoredWorldContextPlainRewind);

            Assert.Equal(3, plan.Examined);
            Assert.Equal(1, plan.Unmatched);
            Assert.Equal(1, plan.Replaced);
            Assert.Equal(1, plan.Left);
            Assert.Equal(2, plan.Decisions.Count);
            var replace = plan.Decisions.Find(x => x.Verdict == RewindSpawnScope.StaleWorldVerdict.Replace);
            Assert.Contains("reflight", replace.LatchIds);
            Assert.Contains("head", replace.LatchIds);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Restored-world stale vessel (plain-rewind): replace pid=42")
                && l.Contains("rec=reflight") && l.Contains("ended Landed") && l.Contains("latch=2"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Restored-world stale vessel (plain-rewind): remove pid=43")
                && l.Contains("recovered (ledger row)") && l.Contains("no ledger row, no payout"));
        }

        // ---- a stranded kerbal picked up before the landing (REWIND-STALE-WORLD-RESCUE-BEFORE-LANDING)

        private const uint RescuerPid = 77u;
        private const string RescuerGuid = "44444444444444444444444444444444";

        private static List<RewindSpawnScope.StaleRescue> Rescues(double pickupUT,
            RewindSpawnScope.RewindSaveInventory inv, string inactive = null, string exemptTree = null,
            uint excluded = 0u, string rowRecording = "rescue")
        {
            var rescuer = Leg("rescue", 500, 1200, TerminalState.Landed, pid: RescuerPid, guid: RescuerGuid);
            var world = new List<(uint pid, string guid, IList<string> crew)>
            {
                (ShipPid, ShipGuid, new List<string> { "Lost Kerman", "Other Kerman" }),
                (RescuerPid, RescuerGuid, new List<string> { "Lost Kerman" }),
                (9u, null, new List<string> { "Unrelated Kerman" }),
            };
            var ledger = new List<GameAction>
            {
                new GameAction { Type = GameActionType.KerbalRescue, KerbalName = "Lost Kerman",
                    RecordingId = rowRecording, UT = pickupUT },
            };
            return RewindSpawnScope.ResolveStaleRescues(world, ledger, new List<Recording> { rescuer }, LandingUT,
                inv, inactive == null ? null : new[] { inactive }, null, exemptTree,
                excluded == 0u ? null : new HashSet<uint> { excluded }, RewindSpawnScope.RestoredWorldContextPlainRewind);
        }

        [Theory]
        [InlineData(600.0)]
        [InlineData(LandingUT)]
        public void RescuedAtOrBeforeTheLanding_ByAFlightTheSaveDoesNotKnow_LeavesHisPod(double pickupUT)
        {
            var r = Assert.Single(Rescues(pickupUT, Inventory("other")));
            Assert.Equal(ShipPid, r.Pid); // the pod, never the rescuer's own ship
            Assert.Equal(new[] { "Lost Kerman" }, r.Kerbals);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Restored-world rescued kerbal (plain-rewind): 'Lost Kerman' is still aboard pid=42"));
        }

        [Fact]
        public void RescuedAfterTheLanding_IsLeftToTheHold()
        {
            Assert.Empty(Rescues(LandingUT + 1, Inventory("other")));
        }

        [Fact]
        public void RescueNotCounted_KnownInactiveSessionExcludedOrOwnerless_KeepsThePod()
        {
            Assert.Empty(Rescues(600, Inventory("rescue")));
            Assert.Empty(Rescues(600, Inventory(), inactive: "rescue"));
            Assert.Empty(Rescues(600, Inventory(), exemptTree: "t-rescue"));
            Assert.Empty(Rescues(600, Inventory(), excluded: ShipPid));
            Assert.Empty(Rescues(600, Inventory(), rowRecording: null));
            Assert.Empty(Rescues(600, null));
        }

        [Fact]
        public void Plan_NoInventory_LogsTheSkip_DecidesNothing()
        {
            var plan = RewindSpawnScope.ResolveStaleWorldPlan(
                new List<(uint pid, string guid)> { (ShipPid, ShipGuid) }, null, (p, g) => null,
                new List<Recording>(), LandingUT, null, null, null, null, null,
                RewindSpawnScope.RestoredWorldContextReFlyStart);
            Assert.Empty(plan.Decisions);
            Assert.Equal(0, plan.Examined);
            Assert.Contains(logLines, l => l.Contains("Restored-world stale vessels (refly-start): skipped (no restored save inventory)"));
        }
    }
}
