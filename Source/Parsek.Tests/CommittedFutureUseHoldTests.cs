using System;
using System.Collections.Generic;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Rewind design 1.8 rule 5 outside a rewind (todo SEALED-FATE-RULINGS-2026-11-30): a vessel
    /// a committed flight flies, recovers, destroys or docks to after the clock is held by the
    /// one future-use predicate (<see cref="ParsekScenario.ScanCommittedFutureUses"/>) at a stock
    /// revert, and the GC-2 / Fly gate reads that predicate too, not only the ghost chains,
    /// which drop every claim of a tree whose leaves all ended destroyed or recovered.
    /// </summary>
    [Collection("Sequential")]
    public class CommittedFutureUseHoldTests : IDisposable
    {
        private const string GuidA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string GuidB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string GuidPad = "cccccccccccccccccccccccccccccccc";
        private const string GuidTug = "dddddddddddddddddddddddddddddddd";
        private const uint StationPid = 42u;
        private const uint TugPid = 50u;
        private const uint PadPid = 7u;
        private const double RevertUT = 1000.0;

        private readonly List<string> logLines = new List<string>();

        public CommittedFutureUseHoldTests()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ClaimedVesselDisposalGate.ResetForTesting();
            SceneEntryVesselScope.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ClaimedVesselDisposalGate.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            SceneEntryVesselScope.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
        }

        private static Recording Rec(string id, string treeId, uint pid, string guid, double start, double end,
            TerminalState? terminal = null)
        {
            return new Recording
            {
                RecordingId = id,
                TreeId = treeId,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                TerminalStateValue = terminal,
                Points = new List<TrajectoryPoint>(),
            };
        }

        /// <summary>
        /// Tug T (pid 50) launches at 1100, docks to the pre-existing station (pid 42, launch
        /// <paramref name="stationGuid"/>) at 1500, and the merged vessel crashes at 1600:
        /// every leaf ended destroyed, so the chain walker drops the tree.
        /// </summary>
        private static RecordingTree DockThenCrashTree(string stationGuid)
        {
            var tree = new RecordingTree { Id = "tree-T", TreeName = "Tug", RootRecordingId = "T" };
            var tug = Rec("T", tree.Id, TugPid, GuidTug, 1100.0, 1500.0);
            tug.ChildBranchPointId = "bp-dock";
            var merged = Rec("T-merged", tree.Id, TugPid, GuidTug, 1500.0, 1600.0, TerminalState.Destroyed);
            merged.ParentBranchPointId = "bp-dock";
            tree.Recordings[tug.RecordingId] = tug;
            tree.Recordings[merged.RecordingId] = merged;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock",
                Type = BranchPointType.Dock,
                UT = 1500.0,
                TargetVesselPersistentId = StationPid,
                TargetVesselGuid = stationGuid,
                ParentRecordingIds = new List<string> { "T" },
                ChildRecordingIds = new List<string> { "T-merged" },
            });
            return tree;
        }

        private static List<(uint pid, string guid, IList<string> crew)> World(params (uint pid, string guid)[] vessels)
        {
            var world = new List<(uint pid, string guid, IList<string> crew)>();
            foreach (var v in vessels)
                world.Add((v.pid, v.guid, new List<string>()));
            return world;
        }

        private static ParsekScenario.CommittedFutureUseScan Scan(
            List<RecordingTree> trees, double cutoff,
            List<(uint pid, string guid, IList<string> crew)> world, Func<Recording, bool> replays = null)
        {
            var ers = new List<Recording>();
            foreach (var t in trees)
                ers.AddRange(t.Recordings.Values);
            return ParsekScenario.ScanCommittedFutureUses(
                world, null, trees, GhostChainWalker.ComputeAllGhostChains(trees, cutoff, supersedes: null),
                ers, new List<GameAction>(), null, cutoff, replays, out _);
        }

        // ---------- the shared predicate ------------------------------------

        [Fact]
        public void DockByAFlightThatEndsDestroyed_IsAFutureUse_TheChainArmDropsIt()
        {
            var trees = new List<RecordingTree> { DockThenCrashTree(GuidA) };
            var scan = Scan(trees, RevertUT, World((StationPid, GuidA)));

            Assert.Empty(scan.ChainEntries);
            var use = Assert.Single(scan.FutureEntries);
            Assert.Equal(StationPid, use.Pid);
            Assert.Equal(ReFlyInvokeHold.EvidenceChanges, use.Evidence);
            Assert.Equal(1500.0, use.FirstClaimUT);
            Assert.Equal("T", use.RecordingId);
        }

        [Fact]
        public void DockInThePast_OrAnotherLaunchOfTheCraft_OrAnUnknownGuid_IsNoUse()
        {
            var trees = new List<RecordingTree> { DockThenCrashTree(GuidA) };
            // Clock past the dock: the committed history already happened.
            Assert.Empty(Scan(trees, 1500.0, World((StationPid, GuidA))).FutureEntries);
            // A relaunch of the same craft: same baked pid, a fresh launch guid.
            Assert.Empty(Scan(trees, RevertUT, World((StationPid, GuidB))).FutureEntries);
            // No launch guid on the live side: never held on a pid alone.
            Assert.Empty(Scan(trees, RevertUT, World((StationPid, null))).FutureEntries);
            // An unrelated vessel.
            Assert.Empty(Scan(trees, RevertUT, World((99u, GuidA))).FutureEntries);
        }

        [Fact]
        public void ACommittedRecordingFlyingTheVesselLater_IsAFutureUse_OnlyWhenItReplays()
        {
            var tree = new RecordingTree { Id = "tree-S", TreeName = "Station hop", RootRecordingId = "S" };
            var flight = Rec("S", tree.Id, StationPid, GuidA, 1200.0, 1400.0, TerminalState.Destroyed);
            tree.Recordings[flight.RecordingId] = flight;
            var trees = new List<RecordingTree> { tree };

            var scan = Scan(trees, RevertUT, World((StationPid, GuidA)));
            var use = Assert.Single(scan.FutureEntries);
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, use.Evidence);
            Assert.Equal(1200.0, use.FirstClaimUT);
            Assert.Contains("S", use.FlyingRecordingIds);

            var notReplayed = Scan(trees, RevertUT, World((StationPid, GuidA)), rec => false);
            Assert.Empty(notReplayed.FutureEntries);
            Assert.Equal(1, notReplayed.FliesNotReplayed);
        }

        // ---------- the stock revert hold ------------------------------------

        [Fact]
        public void StockRevertSelection_SkipsTheLaunchVessel_ChainHeld_AndAlreadyHeld()
        {
            var future = new List<ReFlyHoldEntry>
            {
                new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = GuidA, FirstClaimUT = 1500.0, Evidence = "changes" },
                new ReFlyHoldEntry { Pid = PadPid, LaunchGuid = GuidPad, FirstClaimUT = 1000.0, Evidence = "flies" },
                new ReFlyHoldEntry { Pid = 60u, LaunchGuid = GuidB, FirstClaimUT = 1300.0, Evidence = "flies" },
                new ReFlyHoldEntry { Pid = 61u, LaunchGuid = GuidB, FirstClaimUT = 1300.0, Evidence = "recovery" },
            };
            var chain = new List<ReFlyHoldEntry> { new ReFlyHoldEntry { Pid = 60u } };
            var existing = new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = 61u } },
            };
            var worldGuid = new Dictionary<uint, string>
            {
                { StationPid, GuidA }, { PadPid, GuidPad }, { 60u, GuidB }, { 61u, GuidB },
            };

            var selected = RewindVesselHold.SelectStockRevertHoldEntries(
                future, chain, existing, PadPid, GuidPad, pid => worldGuid[pid],
                out int launchSkipped, out int chainSkipped, out int alreadyHeld);

            var only = Assert.Single(selected);
            Assert.Equal(StationPid, only.Pid);
            Assert.Equal(1, launchSkipped);
            Assert.Equal(1, chainSkipped);
            Assert.Equal(1, alreadyHeld);
        }

        [Fact]
        public void StockRevertSelection_ASameCraftRelaunchOnThePad_IsNotTheLaunchVessel()
        {
            // The scene-entry vessel was another launch of the craft (another guid): the pad
            // exemption is by positive identity only.
            var future = new List<ReFlyHoldEntry>
            {
                new ReFlyHoldEntry { Pid = PadPid, LaunchGuid = GuidA, FirstClaimUT = 1200.0, Evidence = "flies" },
            };
            var selected = RewindVesselHold.SelectStockRevertHoldEntries(
                future, null, null, PadPid, GuidPad, pid => GuidA,
                out int launchSkipped, out _, out _);
            Assert.Single(selected);
            Assert.Equal(0, launchSkipped);
        }

        [Fact]
        public void IsRevertLaunchVessel_NeedsPidAndBothGuidsEqual()
        {
            Assert.True(RewindVesselHold.IsRevertLaunchVessel(PadPid, GuidPad, PadPid, GuidPad));
            Assert.True(RewindVesselHold.IsRevertLaunchVessel(PadPid, GuidPad.ToUpperInvariant(), PadPid, GuidPad));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(PadPid, GuidA, PadPid, GuidPad));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(PadPid, null, PadPid, GuidPad));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(PadPid, GuidPad, PadPid, null));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(8u, GuidPad, PadPid, GuidPad));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(0u, GuidPad, 0u, GuidPad));
        }

        [Fact]
        public void AddHolds_KeepsMemorysHolds_AndAddsOnlyNewPids()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = 5u, FirstClaimUT = 900.0 } },
            }, "test");

            int added = RewindVesselHold.AddHolds(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = 5u, FirstClaimUT = 1900.0 } },
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = StationPid, FirstClaimUT = 1500.0 } },
                null,
            }, "stock-revert");

            Assert.Equal(1, added);
            Assert.Equal(2, RewindVesselHold.Holds.Count);
            Assert.Equal(900.0, RewindVesselHold.Holds[0].Entry.FirstClaimUT);
            Assert.Equal(StationPid, RewindVesselHold.Holds[1].Entry.Pid);
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Rewind vessel holds added: before=1 added=1 after=2 reason=stock-revert"));
            Assert.Equal(0, RewindVesselHold.AddHolds(null, "none"));
        }

        [Fact]
        public void StockRevertPass_IsWiredAfterTheSpawnReconcile_AndReadsTheSharedScan()
        {
            string onLoad = ReadSource("Controllers/ParsekScenario.cs");
            int reconcile = onLoad.IndexOf("ReconcileSpawnStateAfterStrip(\n                        CollectSurvivingVesselIdentities(flightStateForReconcile.protoVessels)", StringComparison.Ordinal);
            int revert = onLoad.IndexOf("else if (refinedLoadKind == LoadKind.StockRevert)", StringComparison.Ordinal);
            int pass = onLoad.IndexOf("ApplyStockRevertVesselHolds(recordings, KerbalsModule.ReadLoadedSaveUT());", StringComparison.Ordinal);
            Assert.True(reconcile >= 0 && reconcile < revert && revert < pass);

            string hold = ReadSource("Controllers/ParsekScenario.RewindVesselHold.cs");
            string body = Between(hold, "private void ApplyStockRevertVesselHolds(", "internal static List<ReFlyInvokeHold.ChangeClaim> CollectRescueClaimsForWorld(");
            int scan = body.IndexOf("ScanLiveCommittedFutureUses(", StringComparison.Ordinal);
            int select = body.IndexOf("RewindVesselHold.SelectStockRevertHoldEntries(", StringComparison.Ordinal);
            int take = body.IndexOf("HoldWorldVessels(", StringComparison.Ordinal);
            int add = body.IndexOf("RewindVesselHold.AddHolds(held, RewindHoldSourceStockRevert);", StringComparison.Ordinal);
            Assert.True(scan >= 0 && scan < select && select < take && take < add);
            Assert.Contains("SceneEntryVesselScope.SceneEntryActiveVesselGuid", body);
            Assert.DoesNotContain("RewindVesselHold.Replace(", body);
        }

        // ---------- GC-2 / Fly gate ------------------------------------------

        [Fact]
        public void Gate_SelectFutureUse_ExemptsOnlyTheSceneEntryVessel()
        {
            var entries = new List<ReFlyHoldEntry>
            {
                new ReFlyHoldEntry { Pid = PadPid, Evidence = "flies" },
                new ReFlyHoldEntry { Pid = StationPid, Evidence = "changes" },
            };
            Assert.Null(ClaimedVesselDisposalGate.SelectFutureUse(entries, PadPid, GuidPad, PadPid, GuidPad));
            Assert.NotNull(ClaimedVesselDisposalGate.SelectFutureUse(entries, PadPid, GuidA, PadPid, GuidPad));
            Assert.NotNull(ClaimedVesselDisposalGate.SelectFutureUse(entries, StationPid, GuidA, PadPid, GuidPad));
            Assert.Null(ClaimedVesselDisposalGate.SelectFutureUse(entries, 99u, GuidA, 0u, null));
            Assert.Null(ClaimedVesselDisposalGate.SelectFutureUse(null, StationPid, GuidA, 0u, null));
        }

        [Fact]
        public void Gate_AFutureUseGreysFlyAndRecover_WithTheNeutralReason()
        {
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => RevertUT;
            ClaimedVesselDisposalGate.FutureUseOverrideForTesting = (pid, guid, crew, so, now) =>
                pid == StationPid && guid == GuidA
                    ? new ReFlyHoldEntry { Pid = pid, LaunchGuid = guid, Evidence = "changes", RecordingId = "T", FirstClaimUT = 1500.0 }
                    : null;

            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out GhostChain claiming));
            Assert.Null(claiming);
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidB, "test", out _));
            Assert.True(ClaimedVesselDisposalPatches.RefuseFly(StationPid, GuidA, "Station", "Tracking Station Fly", true));
            Assert.Contains(logLines, l => l.Contains("[ClaimedVessel]")
                && l.Contains("Blocked Tracking Station Fly of claimed vessel 'Station' pid=42 chainTip=<none>")
                && l.Contains("a committed future flight flies, recovers or changes this vessel later"));
            Assert.Contains(logLines, l => l.Contains("[ClaimedVessel]")
                && l.Contains("Claimed vessel held by a committed future use: pid=42 evidence=changes rec=T"));
            Assert.Equal(
                ReservationExplanation.ClaimedVesselHold(double.NaN, ReservationExplanation.DefaultDateFormatter),
                ClaimedVesselDisposalGate.HoldSentence(null));
        }

        [Fact]
        public void Gate_ReadsTheSharedScan_OverTheCommittedTrees()
        {
            // End to end through ParsekScenario.ScanLiveCommittedFutureUses: the committed tree
            // whose every leaf crashed claims no chain, and the gate still holds the station.
            var tree = DockThenCrashTree(GuidA);
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => RevertUT;

            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out GhostChain claiming));
            Assert.Null(claiming);
            // Another launch of the station's craft, and the clock past the dock: not held.
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidB, "test", out _));
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => 1600.0;
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out _));
        }

        [Fact]
        public void Gate_TheRevertedFlightsPadVessel_IsNotGreyed()
        {
            // A tree committed during the reverted flight flies its own launch vessel after the
            // reverted clock; that vessel is the scene-entry (pad) vessel and stays flyable.
            var tree = new RecordingTree { Id = "tree-P", TreeName = "Pad", RootRecordingId = "P" };
            var flight = Rec("P", tree.Id, PadPid, GuidPad, RevertUT, 1400.0, TerminalState.Orbiting);
            tree.Recordings[flight.RecordingId] = flight;
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddCommittedInternal(flight);
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => RevertUT + 1.0;

            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));
            SceneEntryVesselScope.SceneEntryActiveVesselPid = PadPid;
            SceneEntryVesselScope.SceneEntryActiveVesselGuid = GuidPad;
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));
        }

        [Fact]
        public void Gate_NoCommittedRecording_ReadsNeitherClockNorVessels()
        {
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => throw new InvalidOperationException("clock read");
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out _));
            Assert.DoesNotContain(logLines, l => l.Contains("Claimed-vessel check threw"));
        }

        private static string Between(string text, string start, string end)
        {
            int a = text.IndexOf(start, StringComparison.Ordinal);
            Assert.True(a >= 0, "missing: " + start);
            int b = text.IndexOf(end, a, StringComparison.Ordinal);
            Assert.True(b > a, "missing: " + end);
            return text.Substring(a, b - a);
        }

        private static string ReadSource(string relative)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = System.IO.Path.Combine(dir, "Source", "Parsek", relative);
                if (System.IO.File.Exists(candidate))
                    return System.IO.File.ReadAllText(candidate).Replace("\r\n", "\n");
                dir = System.IO.Path.GetDirectoryName(dir);
            }
            throw new System.IO.FileNotFoundException(relative);
        }
    }
}
