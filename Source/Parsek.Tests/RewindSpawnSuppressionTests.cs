using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Focused tests for the scoped SpawnSuppressedByRewind lifecycle (#573/#589).
    /// </summary>
    [Collection("Sequential")]
    public class RewindSpawnSuppressionTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RewindSpawnSuppressionTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            VesselNameStore.ResetForTesting();
        }

        private const uint RoverPid = 110406740u;
        private const string OwnGuid = "11111111111111111111111111111111";
        private const string RelaunchGuid = "22222222222222222222222222222222";

        private static void SetLiveVessels(params (uint pid, string guid)[] vessels) =>
            GhostPlaybackLogic.SetLiveVesselsOverrideForTesting(() => vessels);

        private static Recording MakeRewoundRover()
        {
            Recording rec = MakeRecording(
                "rewound-rover", "Rover A", RoverPid, "tree-rover", startUT: 31.0, endUT: 1829.9);
            rec.RecordedVesselGuid = OwnGuid;
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 30.0;
            return rec;
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetLiveVesselsOverrideForTesting();
            VesselNameStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
        }

        [Fact]
        public void MarkRewoundTreeRecordingsAsGhostOnly_LogsSourceProtectionAndFutureSkip()
        {
            const uint sourcePid = 2708531065u;
            const string treeId = "tree-589";
            const double rewindUT = 10.0;

            var source = MakeRecording(
                "source",
                "Kerbal X",
                sourcePid,
                treeId,
                startUT: 0.0,
                endUT: 30.0);
            var futureSameTree = MakeRecording(
                "future-bob",
                "Bob Kerman",
                sourcePid,
                treeId,
                startUT: 24034.0,
                endUT: 24062.0);

            SceneEntryVesselScope.RewindReplayTargetSourcePid = sourcePid;
            SceneEntryVesselScope.RewindReplayTargetRecordingId = source.RecordingId;
            RewindContext.BeginRewind(rewindUT, default(BudgetSummary), 0, 0, 0);

            int marked = ParsekScenario.MarkRewoundTreeRecordingsAsGhostOnly(
                new List<Recording> { source, futureSameTree });

            Assert.Equal(1, marked);
            Assert.True(source.SpawnSuppressedByRewind);
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording,
                source.SpawnSuppressedByRewindReason);
            Assert.False(futureSameTree.SpawnSuppressedByRewind);

            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("SpawnSuppressedByRewind applied") &&
                l.Contains("reason=same-recording") &&
                l.Contains("#573 active/source recording protection"));
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("SpawnSuppressedByRewind not applied") &&
                l.Contains("reason=same-tree-future-recording") &&
                l.Contains("spawn allowed when endpoint is reached post-rewind"));
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("SpawnSuppressedByRewind scope summary") &&
                l.Contains("futureAllowed=1"));
        }

        [Fact]
        public void ShouldSpawnAtRecordingEnd_SameRecordingMarker_BlocksWithoutMutatingMarker()
        {
            // The #573 spawn-suppression check is a pure predicate: it blocks the
            // same-recording active/source marker WITHOUT clearing it. The decision
            // must not mutate the recording — the marker is lifted only by the
            // explicit watch-entry path (TryClearSpawnSuppressionOnWatchEntry).
            var rec = MakeRecording(
                "same-recording-blocked",
                "Kerbal X",
                2708531065u,
                "tree-block",
                startUT: 0.0,
                endUT: 182.766);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 50.0;

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false);

            Assert.False(result.needsSpawn);
            Assert.Contains("#573", result.reason);
            // Marker preserved — the decision did not mutate the recording.
            Assert.True(rec.SpawnSuppressedByRewind);
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording,
                rec.SpawnSuppressedByRewindReason);
            Assert.Equal(50.0, rec.SpawnSuppressedByRewindUT);
        }

        [Fact]
        public void ShouldSpawnAtRecordingEnd_SameRecordingMarker_StandaloneNoLiveLaunch_LiftsAndSpawns()
        {
            // The fix: a STANDALONE Rewind-to-Launch target the player did not re-fly
            // (its recorded ship is not in the world) must still materialize its recorded
            // terminal. The same-recording block lifts and the recording falls through
            // to the normal spawn gates (Landed terminal + snapshot → needsSpawn=true).
            // The decision stays pure: the marker is preserved, not mutated.
            var rec = MakeRecording(
                "standalone-target-lift",
                "Kerbal X",
                3620499050u,
                "tree-lift",
                startUT: 0.0,
                endUT: 182.766);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 50.0;

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false,
                treeContext: null,
                liveSameLaunchVesselPresent: false);

            Assert.True(result.needsSpawn,
                $"Standalone abandoned rewind target must spawn at its terminal. " +
                $"Got reason='{result.reason}'.");
            // Marker preserved — the predicate did not mutate the recording.
            Assert.True(rec.SpawnSuppressedByRewind);
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording,
                rec.SpawnSuppressedByRewindReason);
            Assert.Equal(50.0, rec.SpawnSuppressedByRewindUT);
        }

        [Fact]
        public void ShouldSpawnAtRecordingEnd_SameRecordingMarker_StandaloneLiveLaunchPresent_StaysBlocked()
        {
            // The recorded ship itself IS in the world: the block must stay absolute so it
            // is never there twice (the original #573 protection).
            var rec = MakeRecording(
                "standalone-target-reflight",
                "Kerbal X",
                3620499050u,
                "tree-reflight",
                startUT: 0.0,
                endUT: 182.766);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 50.0;

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false,
                treeContext: null,
                liveSameLaunchVesselPresent: true);

            Assert.False(result.needsSpawn);
            Assert.Contains("#573", result.reason);
            Assert.True(rec.SpawnSuppressedByRewind);
        }

        [Fact]
        public void ShouldSpawnAtRecordingEnd_SameRecordingMarker_ChainTarget_StaysBlockedWithoutLiveLaunch()
        {
            // A CHAIN rewind target stays blocked even with its ship not in the world:
            // a continuation tip can resurrect via the chain-tip spawn path, which is
            // the #573 phantom class. Only standalone targets are liftable.
            var rec = MakeRecording(
                "chain-target-blocked",
                "Kerbal X",
                3620499050u,
                "tree-chain",
                startUT: 0.0,
                endUT: 182.766);
            rec.ChainId = "chain-abc";
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 50.0;

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false,
                treeContext: null,
                liveSameLaunchVesselPresent: false);

            Assert.False(result.needsSpawn);
            Assert.Contains("#573", result.reason);
            Assert.True(rec.SpawnSuppressedByRewind);
        }

        [Fact]
        public void ShouldSpawnAtRecordingEnd_NonSameRecordingMarker_AllowsWithoutMutatingMarker()
        {
            // Defensive: a flag-true marker whose reason is NOT same-recording is not
            // an absolute block (production only ever scopes same-recording). The pure
            // predicate allows spawn to evaluate and does not mutate the recording.
            var rec = MakeRecording(
                "non-same-recording-marker",
                "Bob Kerman",
                736156658u,
                "tree-allow",
                startUT: 24034.0,
                endUT: 24062.0);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameTreeFutureRecording;
            rec.SpawnSuppressedByRewindUT = 30.0;

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false);

            Assert.True(result.needsSpawn);
            // Marker preserved (not consumed) — the decision is pure.
            Assert.True(rec.SpawnSuppressedByRewind);
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameTreeFutureRecording,
                rec.SpawnSuppressedByRewindReason);
            Assert.Equal(30.0, rec.SpawnSuppressedByRewindUT);
        }

        [Fact]
        public void ShouldSpawnAtRecordingEnd_FlagTrueNullReason_AllowsWithoutMutatingMarker()
        {
            // The exact retired-legacy shape: flag set, reason absent. The old code
            // consumed (cleared + logged) such a marker; the pure predicate now treats
            // it as not-an-absolute-block and allows spawn to evaluate without mutating.
            // Production never produces this shape (the gate always sets same-recording),
            // so this only pins the predicate's behavior, not a live path.
            var rec = MakeRecording(
                "flag-true-null-reason",
                "Jeb Kerman",
                736156659u,
                "tree-null-reason",
                startUT: 24034.0,
                endUT: 24062.0);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason = null;

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false);

            Assert.True(result.needsSpawn);
            // Not cleared, not logged: the decision is a pure query.
            Assert.True(rec.SpawnSuppressedByRewind);
            Assert.Null(rec.SpawnSuppressedByRewindReason);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("SpawnSuppressedByRewind"));
        }

        [Fact]
        public void RepeatedRewind_ClearsStaleSuppressionOnUnrelatedRecording()
        {
            const uint firstPid = 111u;
            const uint secondPid = 222u;

            var staleFirstTree = MakeRecording(
                "first-source",
                "First Source",
                firstPid,
                "first-tree",
                startUT: 0.0,
                endUT: 20.0);
            staleFirstTree.SpawnSuppressedByRewind = true;
            staleFirstTree.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            staleFirstTree.SpawnSuppressedByRewindUT = 0.0;

            var secondSource = MakeRecording(
                "second-source",
                "Second Source",
                secondPid,
                "second-tree",
                startUT: 100.0,
                endUT: 160.0);

            SceneEntryVesselScope.RewindReplayTargetSourcePid = secondPid;
            SceneEntryVesselScope.RewindReplayTargetRecordingId = secondSource.RecordingId;
            RewindContext.BeginRewind(120.0, default(BudgetSummary), 0, 0, 0);

            int marked = ParsekScenario.MarkRewoundTreeRecordingsAsGhostOnly(
                new List<Recording> { staleFirstTree, secondSource });

            Assert.Equal(1, marked);
            Assert.False(staleFirstTree.SpawnSuppressedByRewind);
            Assert.True(secondSource.SpawnSuppressedByRewind);
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("SpawnSuppressedByRewind cleared") &&
                l.Contains("stale marker no longer matches active/source scope"));
        }

        [Fact]
        public void ResetAllPlaybackState_LogsSuppressionClearLifecycle()
        {
            var rec = MakeRecording(
                "reset-source",
                "Reset Source",
                333u,
                "reset-tree",
                startUT: 0.0,
                endUT: 30.0);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 0.0;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            RewindLauncher.ResetAllPlaybackState();

            Assert.False(rec.SpawnSuppressedByRewind);
            Assert.Null(rec.SpawnSuppressedByRewindReason);
            Assert.True(double.IsNaN(rec.SpawnSuppressedByRewindUT));
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("SpawnSuppressedByRewind reset") &&
                l.Contains("reason=same-recording"));
        }

        [Fact]
        public void RecordingTree_SaveLoadRoundTrip_PreservesScopedSuppressionMetadata()
        {
            var source = MakeRecording(
                "persist-source",
                "Persist Source",
                444u,
                "persist-tree",
                startUT: 0.0,
                endUT: 30.0);
            source.SpawnSuppressedByRewind = true;
            source.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            source.SpawnSuppressedByRewindUT = 12.5;

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, source);

            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(node, loaded);

            Assert.True(loaded.SpawnSuppressedByRewind);
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording,
                loaded.SpawnSuppressedByRewindReason);
            Assert.Equal(12.5, loaded.SpawnSuppressedByRewindUT);
        }

        [Fact]
        public void RecordingTree_LoadBoolOnlySuppression_LeavesReasonNull_NoLegacyNormalization()
        {
            // The legacy-unscoped normalizer was removed: a flag-true marker saved
            // without a reason round-trips with a null reason (the codec no longer
            // fabricates one). Production never writes a reasonless marker —
            // MarkRewoundTreeRecordingsAsGhostOnly always sets same-recording — and
            // pre-reset saves are rejected at the schema-generation gate on load.
            var rec = MakeRecording(
                "bool-only-source",
                "Bool Only Source",
                555u,
                "bool-only-tree",
                startUT: 0.0,
                endUT: 30.0);
            rec.SpawnSuppressedByRewind = true;

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(node, loaded);

            Assert.True(loaded.SpawnSuppressedByRewind);
            Assert.Null(loaded.SpawnSuppressedByRewindReason);
            Assert.True(double.IsNaN(loaded.SpawnSuppressedByRewindUT));
        }

        [Fact]
        public void RecordingTree_LoadStraySuppressionMetadataWithoutBool_IgnoresReasonAndUT()
        {
            var node = new ConfigNode("RECORDING");
            node.AddValue("id", "stray-metadata");
            node.AddValue("spawnSuppressedByRewindReason",
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording);
            node.AddValue("spawnSuppressedByRewindUT", "12.5");

            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(node, loaded);

            Assert.False(loaded.SpawnSuppressedByRewind);
            Assert.Null(loaded.SpawnSuppressedByRewindReason);
            Assert.True(double.IsNaN(loaded.SpawnSuppressedByRewindUT));
        }

        [Fact]
        public void TryClearSpawnSuppressionOnWatchEntry_SameRecordingMarker_ClearsAndAllowsSpawn()
        {
            // Reproduces the user-facing bug behind this fix: a rewound recording
            // (terminal=Landed) carries the same-recording #573 marker, watch is
            // entered, and the spawn-at-recording-end path must now allow the
            // vessel to materialize when ghost playback reaches the terminal point.
            var rec = MakeRecording(
                "kerbal-x-rewound",
                "Kerbal X",
                pid: 2708531065u,
                treeId: "tree-watch-rewind",
                startUT: 92.5,
                endUT: 182.766);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 92.5;

            bool cleared = ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec);

            Assert.True(cleared);
            Assert.False(rec.SpawnSuppressedByRewind);
            Assert.Null(rec.SpawnSuppressedByRewindReason);
            Assert.True(double.IsNaN(rec.SpawnSuppressedByRewindUT));

            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("SpawnSuppressedByRewind cleared") &&
                l.Contains("reason=same-recording") &&
                l.Contains("watch-entry: user engaged with rewound recording"));

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false);
            Assert.True(result.needsSpawn,
                $"After watch-entry clears the same-recording rewind marker, the " +
                $"Landed terminal recording must be spawn-eligible. Got reason='{result.reason}'.");
            Assert.Equal(string.Empty, result.reason);
        }

        [Fact]
        public void TryClearSpawnSuppressionOnWatchEntry_NoMarker_ReturnsFalse_NoLog()
        {
            var rec = MakeRecording(
                "fresh-rec",
                "Fresh",
                pid: 12345u,
                treeId: "fresh-tree",
                startUT: 0.0,
                endUT: 30.0);
            // No SpawnSuppressedByRewind set.

            int logCount = logLines.Count;
            bool cleared = ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec);

            Assert.False(cleared);
            Assert.False(rec.SpawnSuppressedByRewind);
            Assert.Equal(logCount, logLines.Count);
        }

        [Fact]
        public void TryClearSpawnSuppressionOnWatchEntry_NonSameRecordingMarker_DoesNotClear()
        {
            // Watch entry only lifts the same-recording marker. A marker carrying any
            // other reason is left untouched (and no clearance is logged).
            var rec = MakeRecording(
                "non-same-recording-future",
                "Other Reason",
                pid: 736156658u,
                treeId: "other-tree",
                startUT: 100.0,
                endUT: 160.0);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameTreeFutureRecording;
            rec.SpawnSuppressedByRewindUT = 50.0;

            int logCount = logLines.Count;
            bool cleared = ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec);

            Assert.False(cleared);
            Assert.True(rec.SpawnSuppressedByRewind);
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameTreeFutureRecording,
                rec.SpawnSuppressedByRewindReason);
            Assert.Equal(50.0, rec.SpawnSuppressedByRewindUT);
            Assert.Equal(logCount, logLines.Count);
        }

        [Fact]
        public void TryClearSpawnSuppressionOnWatchEntry_NullRecording_ReturnsFalse()
        {
            bool cleared = ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(null);
            Assert.False(cleared);
        }

        [Fact]
        public void TryClearSpawnSuppressionOnWatchEntry_NullTerminal_ClearsAndAllowsSpawn()
        {
            // ShouldSpawnAtRecordingEnd accepts null TerminalStateValue when the
            // snapshot situation is spawnable (see ShouldSpawnAtRecordingEnd's
            // terminal-state and snapshot-situation gates). Gating the watch-entry
            // helper on an enum whitelist would leave the rewind+watch bug in place
            // for legacy / null-terminal recordings. Mirror the snapshot situation
            // KSP captures for a vessel on the pad: LANDED is spawnable.
            var rec = MakeRecording(
                "null-terminal-rewound",
                "Legacy Probe",
                pid: 4242u,
                treeId: "legacy-null-tree",
                startUT: 0.0,
                endUT: 60.0);
            rec.TerminalStateValue = null;
            rec.VesselSnapshot = new ConfigNode("VESSEL");
            rec.VesselSnapshot.AddValue("sit", "LANDED");
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 30.0;

            bool cleared = ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec);

            Assert.True(cleared);
            Assert.False(rec.SpawnSuppressedByRewind);

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false);
            Assert.True(result.needsSpawn,
                $"Null-terminal recording with spawnable snapshot must spawn after " +
                $"watch lifts the rewind marker. Got reason='{result.reason}'.");
        }

        [Theory]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Recovered)]
        [InlineData(TerminalState.Docked)]
        [InlineData(TerminalState.Boarded)]
        [InlineData(TerminalState.SubOrbital)]
        public void TryClearSpawnSuppressionOnWatchEntry_NonSpawnableTerminal_StillClears_SpawnGateRefuses(
            TerminalState terminal)
        {
            // The helper now mirrors ShouldSpawnAtRecordingEnd's contract: it lifts
            // the rewind-specific suppression unconditionally so the player's
            // explicit Watch is honored, and downstream gates make the final
            // spawnability decision. For any non-spawnable terminal listed in
            // ShouldSpawnAtRecordingEnd's terminal-state block (Destroyed,
            // Recovered, Docked, Boarded, SubOrbital), the marker clears but the
            // spawn gate refuses on the terminal-state check.
            var rec = MakeRecording(
                $"rec-{terminal}",
                $"Vessel-{terminal}",
                pid: 99u,
                treeId: $"tree-{terminal}",
                startUT: 0.0,
                endUT: 60.0);
            rec.TerminalStateValue = terminal;
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 30.0;

            bool cleared = ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec);

            Assert.True(cleared);
            Assert.False(rec.SpawnSuppressedByRewind);

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember: false);
            Assert.False(result.needsSpawn);
            Assert.Contains(terminal.ToString(), result.reason);
        }

        [Fact]
        public void TryClearSpawnSuppressionOnWatchEntry_WatchSwitch_OnlyMarkedRecordingClears()
        {
            // Pin recording-scoped semantics: the helper acts on the recording passed
            // in and nothing else. A watch-switch from a clean rec A to a marked rec
            // B must clear B's marker without touching A; if A were re-watched first
            // and B second, the per-call short-circuit on !SpawnSuppressedByRewind
            // means no spurious second clearance log either.
            var recA = MakeRecording(
                "watch-switch-A-clean",
                "A",
                pid: 1u,
                treeId: "tree-A",
                startUT: 0.0,
                endUT: 30.0);
            // recA has no SpawnSuppressedByRewind set.

            var recB = MakeRecording(
                "watch-switch-B-marked",
                "B",
                pid: 2u,
                treeId: "tree-B",
                startUT: 100.0,
                endUT: 160.0);
            recB.SpawnSuppressedByRewind = true;
            recB.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            recB.SpawnSuppressedByRewindUT = 120.0;

            // First entry (A): no-op.
            Assert.False(ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(recA));
            Assert.False(recA.SpawnSuppressedByRewind);
            // recB untouched while A is in scope.
            Assert.True(recB.SpawnSuppressedByRewind);

            // Switch to B: marker clears on B only.
            Assert.True(ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(recB));
            Assert.False(recB.SpawnSuppressedByRewind);
            // A remains unmarked (no spurious state propagation).
            Assert.False(recA.SpawnSuppressedByRewind);
        }

        [Fact]
        public void ShouldRetainMapPresenceForTerminalRealSpawn_SuppressedRewindMarker_NoMapPresenceRetained()
        {
            // Pin the symmetric refusal at ParsekPlaybackPolicy.cs:1130-1134: when
            // SpawnSuppressedByRewind is set, terminal-orbit map-presence retention is
            // also refused so the orbit line / icon does not survive past the marker's
            // scope. Without this, the suppressed source would render through the
            // tracking station while the spawn gate blocked materialization.
            var rec = MakeRecording(
                "orbital-rewound",
                "Kerbal X Probe",
                pid: 2823934496u,
                treeId: "tree-map-presence",
                startUT: 0.0,
                endUT: 992.23);
            rec.TerminalStateValue = TerminalState.Orbiting;
            // A recorded terminal orbit, so every other term in the predicate
            // answers "retain". The control assertion below proves the same
            // fixture returns true without the marker, which leaves the
            // SpawnSuppressedByRewind clause as the sole discriminator.
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitSemiMajorAxis = 700000.0;
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(
                rec, hasFutureSegment: false));

            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 500.0;

            bool retain = ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(
                rec, hasFutureSegment: false);

            Assert.False(retain);
        }

        [Fact]
        public void ApplyPersistenceArtifactsFrom_DoesNotCopySuppressionFields_DeepClone_Does()
        {
            // Pin the load-bearing invariant behind the explicit field copy at
            // ParsekScenario.RestoreCommittedSidecarPayloadIntoActiveTreeRecording
            // (lines 4819-4821): ApplyPersistenceArtifactsFrom intentionally does NOT
            // copy SpawnSuppressedByRewind / Reason / UT, but DeepClone DOES. A
            // regression that "fixes" ApplyPersistenceArtifactsFrom to copy the
            // fields and removes the explicit copy will shift behavior at every
            // other ApplyPersistenceArtifactsFrom call site (chain commit etc).
            var source = MakeRecording(
                "source-with-marker",
                "Marked",
                pid: 1234u,
                treeId: "marked-tree",
                startUT: 0.0,
                endUT: 30.0);
            source.SpawnSuppressedByRewind = true;
            source.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            source.SpawnSuppressedByRewindUT = 15.5;

            var artifactTarget = new Recording();
            artifactTarget.ApplyPersistenceArtifactsFrom(source);
            Assert.False(artifactTarget.SpawnSuppressedByRewind);
            Assert.Null(artifactTarget.SpawnSuppressedByRewindReason);
            Assert.True(double.IsNaN(artifactTarget.SpawnSuppressedByRewindUT));

            var clone = Recording.DeepClone(source);
            Assert.True(clone.SpawnSuppressedByRewind);
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording,
                clone.SpawnSuppressedByRewindReason);
            Assert.Equal(15.5, clone.SpawnSuppressedByRewindUT);
        }

        [Fact]
        public void TryClearSpawnSuppressionOnWatchEntry_SecondEntryAfterClear_IsNoOp()
        {
            // First watch-entry clears the marker; toggle-off → toggle-on (or any second
            // EnterWatchMode for the same recording) should be a silent no-op with no
            // spurious clearance log.
            var rec = MakeRecording(
                "kerbal-x-toggle",
                "Kerbal X",
                pid: 2708531065u,
                treeId: "tree-toggle",
                startUT: 92.5,
                endUT: 182.766);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 92.5;

            Assert.True(ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec));
            int logCount = logLines.Count;

            bool secondTry = ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec);
            Assert.False(secondTry);
            Assert.Equal(logCount, logLines.Count);
        }

        [Fact]
        public void TryClearSpawnSuppressionOnWatchEntry_FullSequence_MarkThenWatchThenSpawn()
        {
            // End-to-end: drive the production sequence through the helper. The user
            // rewinds (MarkRewoundTreeRecordingsAsGhostOnly applies same-recording),
            // then enters Watch (TryClearSpawnSuppressionOnWatchEntry clears it),
            // and the spawn-at-recording-end decision permits materialization.
            const uint sourcePid = 2708531065u;
            const string treeId = "tree-end-to-end";
            const double rewindUT = 92.5;

            var source = MakeRecording(
                "kerbal-x-source",
                "Kerbal X",
                sourcePid,
                treeId,
                startUT: 0.0,
                endUT: 182.766);

            SceneEntryVesselScope.RewindReplayTargetSourcePid = sourcePid;
            SceneEntryVesselScope.RewindReplayTargetRecordingId = source.RecordingId;
            RewindContext.BeginRewind(rewindUT, default(BudgetSummary), 0, 0, 0);

            int marked = ParsekScenario.MarkRewoundTreeRecordingsAsGhostOnly(
                new List<Recording> { source });
            Assert.Equal(1, marked);
            Assert.True(source.SpawnSuppressedByRewind);

            // Before watch entry: spawn must remain blocked.
            var blocked = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                source,
                isActiveChainMember: false);
            Assert.False(blocked.needsSpawn);
            Assert.Contains("#573", blocked.reason);

            // Watch entry clears the same-recording marker.
            Assert.True(ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(source));

            // After watch entry: spawn is allowed.
            var allowed = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                source,
                isActiveChainMember: false);
            Assert.True(allowed.needsSpawn,
                $"Watched rewound recording must be spawn-eligible. " +
                $"Got reason='{allowed.reason}'.");
        }

        [Fact]
        public void ShouldApplyRewindSpawnSuppression_BoundaryOverlapUsesEpsilonOnly()
        {
            const uint sourcePid = 888u;
            const string treeId = "boundary-tree";
            const double rewindUT = 100.0;

            var endsExactlyAtRewind = MakeRecording(
                "ends-exactly",
                "Boundary Exact",
                sourcePid,
                treeId,
                startUT: 0.0,
                endUT: rewindUT);
            var endsWithinBoundaryEpsilon = MakeRecording(
                "ends-within-epsilon",
                "Boundary Within",
                sourcePid,
                treeId,
                startUT: 0.0,
                endUT: rewindUT - 0.0005);
            var endedBeforeBoundary = MakeRecording(
                "ended-before",
                "Boundary Before",
                sourcePid,
                treeId,
                startUT: 0.0,
                endUT: rewindUT - 0.01);

            Assert.True(ParsekScenario.ShouldApplyRewindSpawnSuppression(
                endsExactlyAtRewind,
                rewindRecordingId: "different-source",
                rewindSourcePid: sourcePid,
                rewoundTreeId: treeId,
                rewindUT: rewindUT,
                out string exactReason));
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording, exactReason);

            Assert.True(ParsekScenario.ShouldApplyRewindSpawnSuppression(
                endsWithinBoundaryEpsilon,
                rewindRecordingId: "different-source",
                rewindSourcePid: sourcePid,
                rewoundTreeId: treeId,
                rewindUT: rewindUT,
                out string withinReason));
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording, withinReason);

            Assert.False(ParsekScenario.ShouldApplyRewindSpawnSuppression(
                endedBeforeBoundary,
                rewindRecordingId: "different-source",
                rewindSourcePid: sourcePid,
                rewoundTreeId: treeId,
                rewindUT: rewindUT,
                out string beforeReason));
            Assert.Null(beforeReason);
        }

        // F3 / #829: a DIFFERENT launch of the same craft (same baked pid, different launch guid)
        // overlapping the rewind UT must NOT be spawn-suppressed; only the rewound launch is.
        [Fact]
        public void ShouldApplyRewindSpawnSuppression_DifferentLaunchSamePid_NotSuppressed()
        {
            const uint pid = 2708531065u;
            const double rewindUT = 100.0;
            const string rewoundGuid = "2b6e6a60d2c947489753371317fa067e";
            const string otherGuid = "a424011b746440baae6030e225c9de31";

            // A prior, unrelated launch of the same craft, in its own tree, overlapping the rewind UT.
            var otherLaunch = MakeRecording("other-launch", "Kerbal X", pid, "other-tree", 0.0, rewindUT + 50.0);
            otherLaunch.RecordedVesselGuid = otherGuid;

            Assert.False(ParsekScenario.ShouldApplyRewindSpawnSuppression(
                otherLaunch,
                rewindRecordingId: "rewound-rec",
                rewindSourcePid: pid,
                rewoundTreeId: null,            // standalone-branch path (the most permissive)
                rewindUT: rewindUT,
                out string otherReason,
                rewindRecordingGuid: rewoundGuid));
            Assert.Null(otherReason);

            // The genuinely-rewound launch (matching guid) is still suppressed.
            var sameLaunch = MakeRecording("same-launch", "Kerbal X", pid, "rewound-tree", 0.0, rewindUT + 50.0);
            sameLaunch.RecordedVesselGuid = rewoundGuid;
            Assert.True(ParsekScenario.ShouldApplyRewindSpawnSuppression(
                sameLaunch,
                rewindRecordingId: "rewound-rec",
                rewindSourcePid: pid,
                rewoundTreeId: null,
                rewindUT: rewindUT,
                out string sameReason,
                rewindRecordingGuid: rewoundGuid));
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording, sameReason);
        }

        // ----------------------------------------------------------------
        // Scene-agnostic #573 rewind lift: the Space Center (KSC) spawn path.
        // The original fix (PR #1068) was flight-only; ShouldSpawnAtKscEnd now
        // routes the standalone lift through the same shared
        // resolver (GhostPlaybackLogic.ResolveRewindSuppressionLiveLaunchPresence)
        // so a rewound-then-abandoned standalone target re-materializes while the
        // player watches its ghost from the Space Center / Tracking Station. The
        // live vessel list is injected via SetLiveVesselsOverrideForTesting so
        // these stay pure xUnit (no FlightGlobals).
        // ----------------------------------------------------------------

        [Fact]
        public void ShouldSpawnAtKscEnd_StandaloneSameRecordingMarker_NoLiveCraft_LiftsAndSpawns()
        {
            var rec = MakeRecording(
                "ksc-standalone-lift",
                "Kerbal X",
                3620499050u,
                treeId: null,
                startUT: 0.0,
                endUT: 182.766);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 50.0;

            // Nothing of this craft is in the world: the player rewound and did NOT launch it again.
            SetLiveVessels();

            var result = GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, rec.EndUT + 1);

            Assert.True(result.needsSpawn,
                $"Standalone abandoned rewind target must spawn at its terminal at KSC. " +
                $"Got reason='{result.reason}'.");
            // The lift is observable in KSP.log in every scene.
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("same-recording spawn suppression lifted"));
            // Marker preserved — the decision did not mutate the recording.
            Assert.True(rec.SpawnSuppressedByRewind);
            Assert.Equal(ParsekScenario.RewindSpawnSuppressionReasonSameRecording,
                rec.SpawnSuppressedByRewindReason);
            Assert.Equal(50.0, rec.SpawnSuppressedByRewindUT);
        }

        [Fact]
        public void ShouldSpawnAtKscEnd_StandaloneSameRecordingMarker_OwnShipLive_StaysBlocked()
        {
            var rec = MakeRecording(
                "ksc-standalone-reflight",
                "Kerbal X",
                3620499050u,
                treeId: null,
                startUT: 0.0,
                endUT: 182.766);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 50.0;

            // The recorded ship ITSELF is in the world (same number, same launch): the
            // block must stay so it is never there twice.
            rec.RecordedVesselGuid = OwnGuid;
            SetLiveVessels((rec.VesselPersistentId, OwnGuid));

            var result = GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, rec.EndUT + 1);

            Assert.False(result.needsSpawn);
            Assert.Contains("#573", result.reason);
            Assert.True(rec.SpawnSuppressedByRewind);
        }

        [Fact]
        public void ShouldSpawnAtKscEnd_ChainSameRecordingMarker_NoLiveCraft_StaysBlocked()
        {
            var rec = MakeRecording(
                "ksc-chain-blocked",
                "Kerbal X",
                3620499050u,
                treeId: null,
                startUT: 0.0,
                endUT: 182.766);
            rec.ChainId = "chain-abc";
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 50.0;

            // Even with no live craft, a CHAIN target stays blocked: the resolver never
            // consults the live vessel list for chain targets (a continuation tip can
            // resurrect via the chain-tip spawn path, the #573 phantom class). Only
            // standalone targets are liftable.
            SetLiveVessels();

            var result = GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, rec.EndUT + 1);

            Assert.False(result.needsSpawn);
            Assert.Contains("#573", result.reason);
            Assert.True(rec.SpawnSuppressedByRewind);
        }

        // ----------------------------------------------------------------
        // S12-G1 (todo DESIGN-REVIEW-2026-12-23): the live check asks for the recorded
        // SHIP, not for its craft. Stock gives every launch of one craft file the same
        // persistentId, so a relaunch after a rewind used to hold the first ship back for
        // as long as the second one existed. The timeline is append-only: a relaunch adds
        // a flight and replaces none, so both ships must stand there. The recorded ship
        // itself (same launch guid, a guid linked to it, or a guid nobody knows) still
        // holds the block: it is never in the world twice.
        // ----------------------------------------------------------------

        [Fact]
        public void ShouldSpawnAtKscEnd_RewoundFlight_RelaunchOfTheSameCraftLive_Spawns()
        {
            Recording rec = MakeRewoundRover();
            SetLiveVessels((RoverPid, RelaunchGuid));

            var result = GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, rec.EndUT + 1);

            Assert.True(result.needsSpawn,
                $"The first ship must come back beside a relaunch of its craft. Got reason='{result.reason}'.");
            Assert.True(rec.SpawnSuppressedByRewind);
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("same-recording spawn suppression lifted") &&
                l.Contains("otherLaunchesOfCraft=1"));
        }

        [Fact]
        public void ShouldSpawnAtTrackingStationEnd_RewoundFlight_RelaunchOfTheSameCraftLive_Spawns()
        {
            Recording rec = MakeRewoundRover();
            SetLiveVessels((RoverPid, RelaunchGuid));

            var result = GhostMapPresence.ShouldSpawnAtTrackingStationEnd(rec, rec.EndUT + 1, chains: null);

            Assert.True(result.needsSpawn,
                $"The first ship must come back beside a relaunch of its craft. Got reason='{result.reason}'.");
        }

        [Fact]
        public void IsNearbySpawnCandidateEligible_RewoundFlight_RelaunchOfTheSameCraftLive_IsListed()
        {
            Recording rec = MakeRewoundRover();
            SetLiveVessels((RoverPid, RelaunchGuid));

            Assert.True(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));
        }

        [Fact]
        public void ShouldSpawnAtKscEnd_RewoundFlight_RelaunchAndOwnShipLive_StaysBlocked()
        {
            Recording rec = MakeRewoundRover();
            SetLiveVessels((RoverPid, RelaunchGuid), (RoverPid, OwnGuid));

            var result = GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, rec.EndUT + 1);

            Assert.False(result.needsSpawn);
            Assert.Contains("#573", result.reason);
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") &&
                l.Contains("same-recording spawn suppression HELD"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("same-recording spawn suppression lifted"));
        }

        [Fact]
        public void ShouldSpawnAtKscEnd_RewoundFlight_LiveShipLinkedToIt_StaysBlocked()
        {
            // The ship resumed or respawned under a fresh guid is still the recorded ship.
            Recording rec = MakeRewoundRover();
            VesselNameStore.AddLink(RelaunchGuid, OwnGuid, VesselIdentityLinkKind.Spawn, "test");
            SetLiveVessels((RoverPid, RelaunchGuid));

            Assert.False(GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, rec.EndUT + 1).needsSpawn);
        }

        [Fact]
        public void ShouldSpawnAtKscEnd_RewoundFlight_LaunchUnknown_StaysBlocked()
        {
            // No launch guid to compare: nothing proves the live vessel is another ship.
            Recording rec = MakeRewoundRover();
            rec.RecordedVesselGuid = null;
            SetLiveVessels((RoverPid, RelaunchGuid));

            Assert.False(GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, rec.EndUT + 1).needsSpawn);
        }

        [Fact]
        public void ResolveRewindSuppressionLiveLaunchPresence_NonLiftableTarget_SkipsTheScanEntirely()
        {
            // The short-circuit that keeps the uncached FlightGlobals scan at most once per
            // frame: a recording carrying no liftable same-recording marker is answered
            // conservatively without any scan, so neither line is emitted.
            var rec = MakeRecording(
                "not-marked",
                "Kerbal X",
                3620499050u,
                treeId: null,
                startUT: 0.0,
                endUT: 182.766);

            bool scanned = false;
            GhostPlaybackLogic.SetLiveVesselsOverrideForTesting(() =>
            {
                scanned = true;
                return Array.Empty<(uint, string)>();
            });

            Assert.True(GhostPlaybackLogic.ResolveRewindSuppressionLiveLaunchPresence(rec));
            Assert.False(scanned);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("same-recording spawn suppression"));
        }

        // ----------------------------------------------------------------
        // Real Spawn Control's nearby-candidate list reads the same scene-aware
        // #573 lift as the playback spawn: a standalone Rewind-to-Launch target
        // the player did not re-fly is listed (MINE-9 found it refused
        // realspawn-not-a-candidate because the scan assumed a live launch).
        // ----------------------------------------------------------------

        [Fact]
        public void IsNearbySpawnCandidateEligible_StandaloneRewindTarget_NoLiveCraft_IsListed()
        {
            var rec = MakeRecording(
                "rsc-standalone-lift",
                "Mining Rover RC",
                110406740u,
                treeId: null,
                startUT: 31.0,
                endUT: 1829.9);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.SpawnSuppressedByRewindUT = 30.0;
            SetLiveVessels();

            Assert.True(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));
            Assert.True(rec.SpawnSuppressedByRewind);
        }

        [Fact]
        public void IsNearbySpawnCandidateEligible_StandaloneRewindTarget_OwnShipLive_IsNotListed()
        {
            var rec = MakeRecording(
                "rsc-standalone-reflight",
                "Mining Rover RC",
                110406740u,
                treeId: null,
                startUT: 31.0,
                endUT: 1829.9);
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason =
                ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            rec.RecordedVesselGuid = OwnGuid;
            SetLiveVessels((rec.VesselPersistentId, OwnGuid));

            Assert.False(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));
        }

        [Fact]
        public void IsNearbySpawnCandidateEligible_Debris_IsNotListed()
        {
            var rec = MakeRecording(
                "rsc-debris",
                "Mining Rover RC Debris",
                110406741u,
                treeId: null,
                startUT: 31.0,
                endUT: 1829.9);
            Assert.True(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));

            rec.IsDebris = true;

            Assert.False(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));
        }

        [Fact]
        public void IsNearbySpawnCandidateEligible_PastEnd_IsNotListed()
        {
            var rec = MakeRecording(
                "rsc-past-end",
                "Mining Rover RC",
                110406740u,
                treeId: null,
                startUT: 31.0,
                endUT: 1829.9);

            Assert.True(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));
            Assert.False(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 1829.9, chains: null));
        }

        [Fact]
        public void IsNearbySpawnCandidateEligible_TerminalOrbitLatchedUnsafe_IsNotListed()
        {
            // The spawner skips a latched terminal-orbit refusal outright, so a Warp to it
            // could only move the clock (todo GUI-P4).
            var rec = MakeRecording(
                "rsc-latched-unsafe",
                "Low Orbiter",
                110406741u,
                treeId: null,
                startUT: 31.0,
                endUT: 1829.9);
            Assert.True(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));

            rec.TerminalSpawnCannotSpawnSafely = true;

            Assert.True(GhostPlaybackLogic.IsSpawnSettledUnspawnable(rec));
            Assert.False(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));
        }

        [Fact]
        public void IsNearbySpawnCandidateEligible_SpawnAttemptsExhausted_IsNotListed()
        {
            var rec = MakeRecording(
                "rsc-attempts-exhausted",
                "Broken Lander",
                110406742u,
                treeId: null,
                startUT: 31.0,
                endUT: 1829.9);
            rec.SpawnAttempts = VesselSpawner.MaxSpawnAttempts - 1;
            Assert.False(GhostPlaybackLogic.IsSpawnSettledUnspawnable(rec));
            Assert.True(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));

            rec.SpawnAttempts = VesselSpawner.MaxSpawnAttempts;

            Assert.False(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(
                rec, currentUT: 60.0, chains: null));
        }

        private static Recording MakeRecording(
            string recordingId,
            string vesselName,
            uint pid,
            string treeId,
            double startUT,
            double endUT)
        {
            return new Recording
            {
                RecordingId = recordingId,
                VesselName = vesselName,
                VesselPersistentId = pid,
                TreeId = treeId,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Landed,
            };
        }

        // ----------------------------------------------------------------
        // Canon (Immutable) Re-Fly fork preservation: end-to-end spawn-gate
        // assertion for fix-rewind-canon-forks. The predicate-classifier
        // upstream keeps the supersede relation across parent rewind; this
        // test confirms ShouldSpawnAtRecordingEnd reports needsSpawn=true
        // for the preserved canon fork, so its terminal-orbit
        // re-materialization actually fires when ghost playback completes.
        // ----------------------------------------------------------------

        [Fact]
        public void ShouldSpawnAtRecordingEnd_ReturnsTrue_ForPreservedCanonForkAfterParentRewind()
        {
            // Tree-less recording: ShouldSpawnAtRecordingEnd's
            // IsEffectiveLeafForVessel / IsNonLeafInTree helpers early-exit on
            // a null/empty TreeId before walking any tree. This is the
            // simplest valid fixture for this assertion; the full
            // tree-fixture path is exercised by other tests in this file
            // (e.g. ResetAllPlaybackState_LogsSuppressionClearLifecycle uses
            // AddRecordingWithTreeForTesting). Both shapes converge on the
            // same gate here because the tree helpers cannot reduce a leaf-
            // shaped recording's spawn eligibility.
            var canonFork = new Recording
            {
                RecordingId = "canon-orbital-probe",
                VesselName = "Kerbal X Probe",
                VesselPersistentId = 2823934496u,
                ExplicitStartUT = 456.79,
                ExplicitEndUT = 992.23,
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Orbiting,
                MergeState = MergeState.Immutable,
                // Post-rewind state: VesselSpawned was reset by the rewind's
                // ResetAllPlaybackState (the live Re-Fly vessel was stripped),
                // so the spawn-at-recording-end path can fire fresh.
                VesselSpawned = false,
                SpawnedVesselPersistentId = 0,
                // Predicate-classifier preserved the supersede relation, so
                // SpawnSuppressedByRewind was never set on the canon fork.
                // (It only ever flagged the active/source recording per #589.)
                SpawnSuppressedByRewind = false,
                // Canon fork has no terminal-spawn supersession from a
                // downstream recording that's still live.
                TerminalSpawnSupersededByRecordingId = null,
            };

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                canonFork,
                isActiveChainMember: false);

            Assert.True(result.needsSpawn,
                $"Canon Immutable orbital fork must be spawn-eligible after " +
                $"parent rewind so the persistent vessel re-materializes when " +
                $"ghost playback reaches EndUT. Got reason='{result.reason}'.");
            Assert.Equal(string.Empty, result.reason);
        }

        [Fact]
        public void ShouldSpawnAtRecordingEnd_TreeContextLeaf_ReturnsTrue_ForPreservedCanonForkAfterParentRewind()
        {
            // Sibling of the test above, this time with a real tree context so
            // ShouldSpawnAtRecordingEnd's IsEffectiveLeafForVessel /
            // IsNonLeafInTree helpers actually walk RecordingStore.CommittedTrees
            // and apply the leaf-shaped logic instead of taking the no-tree
            // shortcut.
            var canonFork = new Recording
            {
                RecordingId = "canon-orbital-tree-probe",
                VesselName = "Kerbal X Probe",
                VesselPersistentId = 2823934496u,
                ExplicitStartUT = 456.79,
                ExplicitEndUT = 992.23,
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Orbiting,
                MergeState = MergeState.Immutable,
                VesselSpawned = false,
                SpawnedVesselPersistentId = 0,
                SpawnSuppressedByRewind = false,
                TerminalSpawnSupersededByRecordingId = null,
                ChildBranchPointId = null,
            };
            // Single-recording tree: canonFork is automatically the effective
            // leaf for its vessel; IsNonLeafInTree's "parent of branch point"
            // path is also skipped (ChildBranchPointId is null).
            RecordingStore.AddRecordingWithTreeForTesting(
                canonFork, treeName: "canon-tree");

            var result = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                canonFork,
                isActiveChainMember: false);

            Assert.True(result.needsSpawn,
                $"Canon Immutable orbital fork (with tree context) must be " +
                $"spawn-eligible after parent rewind. Got reason='{result.reason}'.");
            Assert.Equal(string.Empty, result.reason);
        }
    }
}
