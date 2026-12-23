using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo SPLIT-FILES-FALSE-VESSEL-BUILD: a split copies the launch's PreLaunchFunds onto the
    /// later piece, and the commit files PreLaunchFunds minus the first point's funds as a vessel
    /// build. Only the piece a launch starts on may file one.
    /// </summary>
    [Collection("Sequential")]
    public class SplitPieceBuildCostTests : IDisposable
    {
        public SplitPieceBuildCostTests() { ResetAll(); KspStatePatcher.SuppressUnityCallsForTesting = true; }

        public void Dispose() { ResetAll(); }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
        }

        private static TrajectoryPoint PointAt(double ut) => new TrajectoryPoint
        {
            ut = ut, altitude = 50000.0, bodyName = "Kerbin",
            rotation = Quaternion.identity, velocity = Vector3.zero,
            // 50,000 at launch; a contract penalty of 3,000 at UT 14 leaves 47,000.
            funds = ut < 14.0 ? 50000.0 : 47000.0,
        };

        private static TrackSection Section(SegmentEnvironment env, double[] uts) => new TrackSection
        {
            environment = env, referenceFrame = ReferenceFrame.Absolute,
            startUT = uts.First(), endUT = uts.Last(), sampleRateHz = 1f,
            minAltitude = float.NaN, maxAltitude = float.NaN,
            frames = uts.Select(PointAt).ToList(),
        };

        [Fact]
        public void SplitFlightThatLostFundsBeforeTheCut_FilesNoVesselBuildForTheSecondHalf()
        {
            double[] atmo = { 8.0, 14.0, 20.0 };
            double[] exo = { 20.0, 27.0, 34.0, 40.0, 53.0 };
            var rec = new Recording
            {
                RecordingId = "rec_split_build", VesselName = "Probe", TreeId = "tree_split_build",
                VesselPersistentId = 42, MergeState = MergeState.Immutable,
                TerminalStateValue = TerminalState.Orbiting,
                PreLaunchFunds = 50000.0,
            };
            foreach (double ut in atmo.Concat(exo.Skip(1))) rec.Points.Add(PointAt(ut));
            rec.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, atmo));
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, exo));
            var tree = new RecordingTree
            {
                Id = "tree_split_build", TreeName = "tree_split_build",
                RootRecordingId = rec.RecordingId, ActiveRecordingId = rec.RecordingId,
            };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);

            // The order of the merge-dialog commit: optimizer pass, then the ledger notify.
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            var builds = Ledger.Actions.Where(a => a.Type == GameActionType.FundsSpending
                && a.FundsSpendingSource == FundsSpendingSource.VesselBuild).ToList();
            Assert.True(builds.Count == 0, "phantom vessel build row(s): " + string.Join("; ",
                builds.Select(b => b.RecordingId + " UT=" + b.UT + " spent=" + b.FundsSpent)));
        }

        private static List<GameAction> CostRows(string chainId, int chainIndex)
        {
            var rec = new Recording
            {
                RecordingId = "rec_piece", VesselName = "Probe", PreLaunchFunds = 50000.0,
                ChainId = chainId, ChainIndex = chainIndex,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 20.0, funds = 47000.0, bodyName = "Kerbin" });
            return LedgerOrchestrator.BuildVesselCostActions(
                rec, rec.RecordingId, 20.0, 53.0, new List<GameAction>(), out _, out _, out _);
        }

        [Fact]
        public void LaterChainPiece_FilesNoBuild_AndSaysSo()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;

            // An optimizer second half and a Re-Fly TIP are both chain index 1.
            Assert.Empty(CostRows("chain", 1));

            Assert.Contains(lines, l => l.Contains("no vessel build for 'rec_piece'")
                && l.Contains("piece 1 of chain 'chain'"));
        }

        [Theory]
        [InlineData(null, -1)]
        [InlineData("chain", 0)]
        public void ThePieceALaunchStartsOn_StillFilesItsBuildCost(string chainId, int chainIndex)
        {
            GameAction row = Assert.Single(CostRows(chainId, chainIndex));
            Assert.Equal(FundsSpendingSource.VesselBuild, row.FundsSpendingSource);
            Assert.Equal(3000f, row.FundsSpent);
        }
    }
}
