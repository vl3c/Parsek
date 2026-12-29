using static Parsek.InGameTests.PartPackGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Impact!'s parts on ghosts (todo IMPACT-GUN-SHOTS). The gun's cell is
    /// <see cref="RouteDockCaptureInGameTest.EachShotOfTheGunIsRecorded"/>, which needs that class's rigs.
    /// </summary>
    public class ImpactPartTests
    {
        private const string Category = "ImpactParts";

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The large spectrometer unfolds on its own event")]
        public void TheLargeSpectrometerUnfolds()
            => OnEveryPart("spectrometers", new[] { "Spectrometer" }, prefab =>
                ClipProblem(prefab) ?? (prefab.partInfo.name == LargeSpectrometer
                    && ModPartModulePoll.DeployClips(prefab, ModPartModulePoll.ModuleNames(prefab)).Find(c => !string.IsNullOrEmpty(c)) == null
                    ? "names no clip" : null), Category);

        private const string LargeSpectrometer = "sci-impact-spectrometers3";
    }
}
