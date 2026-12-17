using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.Analyzer;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>A saved career's trees, recordings (hydrated), events, baselines and ledger in
    /// the live stores, for tests that run the production recalculation over it.</summary>
    internal static class CareerSaveFixture
    {
        internal static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerHeldWindow.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KerbalsModule.LiveClockUTProviderForTesting = null;
            CommittedFutureIndexCache.NowUtProviderForTesting = null;
        }

        internal static void Load(string save)
        {
            AnalyzerModel model = SaveDirectoryLoader.Load(save, name => null);
            ConfigNode root = ConfigNode.Load(Path.Combine(save, "persistent.sfs"));
            ConfigNode game = root.GetNode("FLIGHTSTATE") != null ? root : root.GetNode("GAME");
            ConfigNode scenario = game.GetNodes("SCENARIO").Single(n => n.GetValue("name") == "ParsekScenario");
            var branchPoints = new Dictionary<string, List<BranchPoint>>(StringComparer.Ordinal);
            foreach (ConfigNode tree in scenario.GetNodes("RECORDING_TREE"))
                branchPoints[tree.GetValue("id")] = RecordingTree.Load(tree).BranchPoints;
            // Committed-list order is the save's tree order, as OnLoad adds them.
            foreach (RecordingTree tree in model.Trees)
            {
                tree.BranchPoints = branchPoints[tree.Id];
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddCommittedInternal(rec);
            }

            string gameState = Path.Combine(save, "Parsek", "GameState");
            string events = Path.Combine(gameState, "events.pgse");
            if (File.Exists(events))
                GameStateStore.LoadEventsFromSaveNode(ConfigNode.Load(events));
            foreach (string file in Directory.GetFiles(gameState, "baseline_*.pgsb").OrderBy(f => f, StringComparer.Ordinal))
                GameStateStore.AddBaseline(GameStateBaseline.DeserializeFrom(ConfigNode.Load(file)));
            LedgerOrchestrator.Initialize();
            Assert.True(Ledger.LoadFromFile(Path.Combine(gameState, "ledger.pgld")), "the ledger did not load: " + save);
        }
    }
}
