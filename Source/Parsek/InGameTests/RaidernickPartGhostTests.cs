using System.Collections.Generic;
using static Parsek.InGameTests.ModPartModuleGhostTests;
using static Parsek.InGameTests.PartPackGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The Raidernick packs' own modules (BDAnimationModules) on ghosts, on every loaded part that
    /// carries them (todo STERLING-AND-SMALL-PACKS).
    /// </summary>
    public class RaidernickPartGhostTests
    {
        private const string Category = "RaidernickParts";

        private static readonly string[] ClipModules = { "BDFSanimateGeneric", "BDAnimatedDec", "BDAnimDecAnchor" };

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Raidernick door, boom and decoupler moves its part on its own event")]
        public void EveryDoorAndDecouplerMoves() => OnEveryPart("clips", ClipModules, ClipProblem, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Raidernick engine with a clip of its own moves it on the ignition")]
        public void EveryAnimatedEngineMoves()
            => OnEveryPart("engines", new[] { ModPartModuleTable.AnimatedEngineModuleName }, prefab => NozzleProblem(prefab), Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Raidernick part shows its saved shape and paint")]
        public void EverySwitchShowsTheSavedChoice()
            => OnEveryPart("switches", new[] { GhostMeshSwitches.BdFsMeshSwitch, GhostMeshSwitches.BdFsTextureSwitch2 },
                SavedChoiceProblem, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every field and button Parsek reads from the Raidernick modules is on the module, so none is dropped in silence")]
        public void EveryFieldOfARowIsOnItsModule()
        {
            var modules = new List<string>(ClipModules);
            OnEveryPart("fields", new List<string>(ClipModules) { ModPartModuleTable.AnimatedEngineModuleName }.ToArray(), prefab =>
            {
                foreach (PartModule module in prefab.Modules)
                {
                    if (module == null || module.moduleName != ModPartModuleTable.AnimatedEngineModuleName) continue;
                    string missing = MissingField(module, new[] { "EngineAnimationName" });
                    if (missing != null) return missing;
                }
                return RowFieldProblem(prefab, modules);
            }, Category);
        }
    }
}
