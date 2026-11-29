using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Reads the science data moves of the live committed trees back through the two surfaces
    /// a player and a later session see: the mission Log's Science rows (built exactly as the
    /// Log window builds them, with the live part and experiment titles) and the MOVE nodes of
    /// the saved campaign file. Lane SDM-1 runs it after its SaveGame and pins the logged rows
    /// and counts; the cell itself asserts only what holds for any tree with moves.
    /// </summary>
    public class ScienceDataLogRuntimeTests
    {
        [InGameTest(Category = "ScienceDataLog", Scene = GameScenes.FLIGHT,
            Description = "Committed science data moves show as Log rows and match the MOVE nodes of the saved persistent.sfs")]
        public void ScienceDataMoves_ShowInLogAndMatchTheSave()
        {
            var trees = RecordingStore.CommittedTrees;
            var withMoves = new List<RecordingTree>();
            foreach (RecordingTree tree in trees)
                if (tree != null && CountMemoryMoves(tree) > 0) withMoves.Add(tree);
            if (withMoves.Count == 0)
                InGameAssert.Skip("No committed tree holds a science data move");

            ConfigNode savedParsek = ParsekScenario.TryLoadCarryForwardSourceParsekNode(out string savePath);
            InGameAssert.IsTrue(savedParsek != null,
                $"No ParsekScenario node in the saved campaign file '{savePath ?? "(none)"}'");

            StructureLogDetail detail = StructureListWindowUI.BuildLogDetail();
            foreach (RecordingTree tree in withMoves)
            {
                List<StructureStep> steps = MissionStructureListBuilder.Build(
                    tree, MissionStructureBuilder.Build(tree), StructureListWindowUI.ResolvePartTitle,
                    null, null, null, null, detail);
                int dataRows = 0;
                foreach (StructureStep step in steps)
                {
                    if (step.Kind != StructureStepKind.Science) continue;
                    string label = step.Label ?? "";
                    if (label.StartsWith("Data ", StringComparison.Ordinal)) dataRows++;
                    ParsekLog.Info("TestRunner",
                        $"Science data Log row: tree={tree.Id} rec={step.RecordingId} " +
                        $"ut={step.UT.ToString("F2", CultureInfo.InvariantCulture)} " +
                        $"label='{label}' full='{step.Tooltip ?? label}'");
                }
                InGameAssert.IsTrue(dataRows > 0,
                    $"Tree {tree.Id} holds science data moves but its Log built no 'Data ...' row");

                int memory = CountMemoryMoves(tree);
                ConfigNode savedTree = ParsekScenario.FindCommittedTreeNodeById(savedParsek, tree.Id);
                int saved = CountSavedMoves(savedTree);
                ParsekLog.Info("TestRunner",
                    $"Science data saved: tree={tree.Id} memory={memory} saved={saved} " +
                    $"dataRows={dataRows} treeInSave={savedTree != null}");
                InGameAssert.IsTrue(savedTree != null, $"Tree {tree.Id} is not in the saved campaign file");
                InGameAssert.AreEqual(memory, saved,
                    $"Tree {tree.Id}: science data moves in memory vs MOVE nodes in the saved file");
            }
        }

        private static int CountMemoryMoves(RecordingTree tree)
        {
            int n = 0;
            if (tree?.Recordings == null) return 0;
            foreach (Recording rec in tree.Recordings.Values)
                if (rec?.ScienceDataMoves != null) n += rec.ScienceDataMoves.Count;
            return n;
        }

        private static int CountSavedMoves(ConfigNode treeNode)
        {
            int n = 0;
            if (treeNode == null) return 0;
            foreach (ConfigNode recNode in treeNode.GetNodes("RECORDING"))
                foreach (ConfigNode data in recNode.GetNodes(ScienceDataMoveCodec.NodeName))
                    n += data.GetNodes(ScienceDataMoveCodec.MoveNodeName).Length;
            return n;
        }
    }
}
