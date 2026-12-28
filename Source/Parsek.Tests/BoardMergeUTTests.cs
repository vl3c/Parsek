using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo BOARD-POINT-AT-STALE-SAMPLE: a Board (or Dock) branch point took the stopped
    /// recorder's LAST trajectory sample as its UT. A kerbal standing still before he boards is
    /// not sampled (adaptive sampling), so the sample can be seconds old, while the boarded
    /// vessel's background recording and the kerbal's own closing section end at the live
    /// clock. The two parents then end past the merged child's start, the crew handoff refused
    /// them (1 s tolerance) and both kerbals stayed held with no end.
    /// The write side now branches at the recorder's stop UT (<see cref="ParsekFlight.ResolveMergeBranchUT"/>);
    /// the read side accepts a Dock / Board point's own parent / child pair whatever the gap,
    /// for recordings already made with a stale point.
    /// </summary>
    [Collection("Sequential")]
    public class BoardMergeUTTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        private const string Jeb = "Jebediah Kerman";
        private const string Bob = "Bob Kerman";
        private const string TreeId = "tree-board";
        private const string EvaBp = "bp-eva";
        private const string BoardBp = "bp-board";
        private const string ShipA = "rec-ship-a";
        private const string ShipB = "rec-ship-b";
        private const string BobEva = "rec-bob-eva";
        private const string ShipC = "rec-ship-c";
        private const double LaunchUT = 100.0;
        private const double EvaUT = 150.0;
        private const double StaleBoardUT = 200.0;   // Bob's last sample
        private const double LiveBoardUT = 202.5;    // the real board, where both parents end
        private const double RecoveryUT = 260.0;

        public BoardMergeUTTests()
        {
            // The walk row lines these tests read print only with ledgerTracing on.
            LedgerTrace.ForceEnabledForTesting = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
        }

        public void Dispose()
        {
            LedgerTrace.ForceEnabledForTesting = false;
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            GameStateStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KerbalsModule.LiveClockUTProviderForTesting = null;
            KerbalsModule.LoadedSaveUTProviderForTesting = null;
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // Write side: the merge UT
        // ------------------------------------------------------------------

        // catches: a Board / Dock branch point placed at the last trajectory sample (the bug)
        // instead of the instant the recorder stopped.
        [Fact]
        public void ResolveMergeBranchUT_StaleLastSample_UsesTheStopUT()
        {
            string source;
            double ut = ParsekFlight.ResolveMergeBranchUT(LiveBoardUT, StaleBoardUT, LiveBoardUT + 0.04, out source);
            Assert.Equal(LiveBoardUT, ut);
            Assert.Equal("stop", source);
        }

        // catches: a merge several frames after the stop taking the later live clock (the stop
        // is the board instant), and a missing stop UT falling back to the stale sample.
        [Fact]
        public void ResolveMergeBranchUT_Fallbacks()
        {
            string source;
            Assert.Equal(LiveBoardUT, ParsekFlight.ResolveMergeBranchUT(LiveBoardUT, StaleBoardUT, 210.0, out source));
            Assert.Equal("stop", source);

            Assert.Equal(210.0, ParsekFlight.ResolveMergeBranchUT(double.NaN, StaleBoardUT, 210.0, out source));
            Assert.Equal("live", source);

            Assert.Equal(StaleBoardUT, ParsekFlight.ResolveMergeBranchUT(double.NaN, StaleBoardUT, double.NaN, out source));
            Assert.Equal("last-sample", source);

            // Never before the recorder's last sample.
            Assert.Equal(205.0, ParsekFlight.ResolveMergeBranchUT(LiveBoardUT, 205.0, 210.0, out source));
            Assert.Equal("last-sample", source);

            // No sample at all: the stop UT still decides.
            Assert.Equal(LiveBoardUT, ParsekFlight.ResolveMergeBranchUT(LiveBoardUT, double.NaN, 210.0, out source));
            Assert.Equal("stop", source);
        }

        // catches: the board / dock handlers going back to the last captured sample (the
        // source read that put the merge point seconds before the board).
        [Fact]
        public void MergeHandlers_ReadTheStopUT_NotTheLastSample()
        {
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(
                RepoRoot(), "Source", "Parsek", "Controllers", "ParsekFlightSplitBrancher.cs")));
            Assert.Contains("ResolveStoppedRecorderMergeUT(host.recorder, \"Dock\")", src);
            Assert.Contains("ResolveStoppedRecorderMergeUT(host.recorder, \"Board\")", src);
            Assert.DoesNotContain("mergeUT = host.recorder.CaptureAtStop.Points[", src);
        }

        private static string RepoRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, "..", "..", "..", "..", ".."));
        }

        // ------------------------------------------------------------------
        // Read side: the crew handoff at a stale merge point
        // ------------------------------------------------------------------

        // catches: the merge exception reaching splits (a breakup-continuous parent that
        // flies on past its split must keep its own row), and the tolerance still applying
        // to a merge.
        [Fact]
        public void ResolveSplitHandoffUT_MergeAcceptsThePairPastTheTolerance_SplitDoesNot()
        {
            var handoffs = new Dictionary<string, KerbalsModule.SplitHandoff>(StringComparer.Ordinal)
            {
                { KerbalsModule.SplitHandoffKey("t", "board", Jeb),
                    new KerbalsModule.SplitHandoff { ChildRecordingId = "c", ChildStartUT = StaleBoardUT, AtMerge = true } },
                { KerbalsModule.SplitHandoffKey("t", "split", Jeb),
                    new KerbalsModule.SplitHandoff { ChildRecordingId = "c", ChildStartUT = StaleBoardUT } },
            };
            string child;
            bool pastTolerance;

            Assert.Equal(LiveBoardUT, KerbalsModule.ResolveSplitHandoffUT(
                handoffs, "t", "board", LiveBoardUT, Jeb, out child, out pastTolerance));
            Assert.Equal("c", child);
            Assert.True(pastTolerance);

            Assert.Equal(StaleBoardUT + 0.5, KerbalsModule.ResolveSplitHandoffUT(
                handoffs, "t", "board", StaleBoardUT + 0.5, Jeb, out child, out pastTolerance));
            Assert.False(pastTolerance);

            Assert.True(double.IsPositiveInfinity(KerbalsModule.ResolveSplitHandoffUT(
                handoffs, "t", "split", LiveBoardUT, Jeb, out child, out pastTolerance)));
            Assert.Null(child);
            Assert.False(pastTolerance);
        }

        // catches: the save-40 shape: a kerbal who stood still boards the ship, the Board
        // point sits at his last sample 2.5 s before both parents end, and after the boarded
        // ship is recovered Jeb (on the ship's row) and Bob (on his EVA row) stay held with
        // no end.
        [Fact]
        public void StaleBoardPoint_BothBoardParentsHandOff_CrewFreedAtTheRecovery()
        {
            CommitBoardTree();

            KerbalsModule during = Walk(230.0);
            Assert.Equal(RecoveryUT, during.Reservations[Jeb].ReservedUntilUT);
            Assert.Equal(RecoveryUT, during.Reservations[Bob].ReservedUntilUT);
            Assert.True(during.IsReservedNow(Jeb));

            KerbalsModule after = Walk(300.0);
            Assert.False(after.IsReservedNow(Jeb), "Jeb still held after the recovery");
            Assert.False(after.IsReservedNow(Bob), "Bob still held after the recovery");

            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Reservation bounded by split handoff: '" + Jeb + "' recording '" + ShipB + "'")
                && l.Contains("child='" + ShipC + "'")
                && l.Contains("accepted at a Dock / Board point"));
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Reservation bounded by split handoff: '" + Bob + "' recording '" + BobEva + "'")
                && l.Contains("accepted at a Dock / Board point"));
        }

        private static ConfigNode CrewSnapshot(params string[] crew)
        {
            var snapshot = new ConfigNode("VESSEL");
            var part = snapshot.AddNode("PART");
            for (int i = 0; i < crew.Length; i++)
                part.AddValue("crew", crew[i]);
            return snapshot;
        }

        /// <summary>A ship with Jeb and Bob; Bob goes on EVA (the ship flies on as ShipB,
        /// Bob as BobEva), stands still and boards again: the Board point sits at his last
        /// sample (StaleBoardUT), both parents end at the board (LiveBoardUT), and the merged
        /// ship ShipC, starting at the stale point, is recovered.</summary>
        private static void CommitBoardTree()
        {
            var shipA = new Recording
            {
                RecordingId = ShipA, VesselName = "Board Test", TreeId = TreeId,
                GhostVisualSnapshot = CrewSnapshot(Jeb, Bob),
                ExplicitStartUT = LaunchUT, ExplicitEndUT = EvaUT,
                ChildBranchPointId = EvaBp,
            };
            var shipB = new Recording
            {
                RecordingId = ShipB, VesselName = "Board Test", TreeId = TreeId,
                ParentBranchPointId = EvaBp, ChildBranchPointId = BoardBp,
                GhostVisualSnapshot = CrewSnapshot(Jeb),
                ExplicitStartUT = EvaUT, ExplicitEndUT = LiveBoardUT,
                TerminalStateValue = TerminalState.Boarded,
            };
            var bobEva = new Recording
            {
                RecordingId = BobEva, VesselName = Bob, TreeId = TreeId,
                ParentBranchPointId = EvaBp, ChildBranchPointId = BoardBp,
                GhostVisualSnapshot = CrewSnapshot(Bob),
                ExplicitStartUT = EvaUT, ExplicitEndUT = LiveBoardUT,
                TerminalStateValue = TerminalState.Boarded,
            };
            var shipC = new Recording
            {
                RecordingId = ShipC, VesselName = "Board Test", TreeId = TreeId,
                ParentBranchPointId = BoardBp,
                GhostVisualSnapshot = CrewSnapshot(Jeb, Bob),
                ExplicitStartUT = StaleBoardUT, ExplicitEndUT = RecoveryUT,
                TerminalStateValue = TerminalState.Recovered,
            };

            var tree = new RecordingTree
            {
                Id = TreeId, TreeName = "Board Test",
                RootRecordingId = ShipA, ActiveRecordingId = ShipC,
            };
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = EvaBp, UT = EvaUT, Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { ShipA },
                ChildRecordingIds = new List<string> { ShipB, BobEva },
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = BoardBp, UT = StaleBoardUT, Type = BranchPointType.Board,
                ParentRecordingIds = new List<string> { BobEva, ShipB },
                ChildRecordingIds = new List<string> { ShipC },
            });
            foreach (var rec in new[] { shipA, shipB, bobEva, shipC })
            {
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
        }

        private static KerbalsModule Walk(double clockUT)
        {
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(clockUT, "board-merge-test");
            KerbalsModule kerbals = LedgerOrchestrator.Kerbals;
            Assert.NotNull(kerbals);
            return kerbals;
        }
    }
}
