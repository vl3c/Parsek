using static Parsek.InGameTests.PartPackGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The USI Exploration Pack's, Karbonite's and Kerbal Foundries' own modules on ghosts (todo
    /// USI-FOUNDRIES-PARTS), on every loaded part that carries them.
    /// </summary>
    public class UsiPartGhostTests
    {
        private const string Category = "UsiParts";

        private static readonly string[] ClipModules = { "ModuleAirbag", "FloaterModule", "LifeBoat", "USIAnimation" };

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every USI airbag, float, life boat and landing frame moves its part on its own event")]
        public void EveryInflatableMovesItsPart() => OnEveryPart("usi clips", ClipModules, ClipProblem);
    }
}
