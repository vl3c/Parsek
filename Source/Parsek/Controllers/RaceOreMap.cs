using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Where the ground holds ore. Stock works it out from a number that it draws for each save (decompiled 1.12.5: <c>ResourceMap</c> reads
    /// <c>ResourceScenario.gameSettings.Seed</c>, saved as GameSeed), so one spot is rich in one save and poor in another. A new multiplayer
    /// game gives all its players one number, made from the game's id as <see cref="RaceIds.GameSeed"/> is.
    /// </summary>
    internal static class RaceOreMap
    {
        private const string SettingsNode = "RESOURCE_SETTINGS";
        private const string SeedKey = "GameSeed";
        /// <summary>Stock's <c>ResourceGameSettings.defaultMaxDeltaTime</c>: with the node there, a key that is missing in it is 0.</summary>
        private const int StockMaxDeltaTime = 21600;

        /// <summary>Stock draws from 1 on.</summary>
        internal static int SeedOf(string raceId) => Math.Max(1, RaceIds.GameSeed(raceId));

        /// <summary>
        /// Into the node of stock's <c>ResourceScenario</c>, as its OnSave writes it. Stock draws the seed of the rocks and craters of Breaking
        /// Ground beside it, and with the node there it does so no longer: it is the same number for every player too.
        /// </summary>
        internal static void Write(ConfigNode scenario, string raceId)
        {
            var ic = CultureInfo.InvariantCulture;
            ConfigNode settings = scenario.GetNode(SettingsNode) ?? scenario.AddNode(SettingsNode);
            settings.SetValue(SeedKey, SeedOf(raceId).ToString(ic), true);
            settings.SetValue("ROCMissionSeed", SeedOf(raceId).ToString(ic), true);
            if (!settings.HasValue("MaxDeltaTime"))
                settings.AddValue("MaxDeltaTime", StockMaxDeltaTime.ToString(ic));
        }

        /// <summary>
        /// Whether the loaded save has the game's own ore. It is asked of the save and not of the shared file: a game made by an older Parsek
        /// has no mark for it, and neither would a save whose number was changed or that was made in another way.
        /// </summary>
        /// <param name="seed">Of the save; null while stock's scenario is not there, as between two scenes.</param>
        internal static bool? IsShared(int? seed, string raceId) => seed == null ? (bool?)null : seed.Value == SeedOf(raceId);

        /// <summary>For one game: between two scenes the last answer stays, so that no number comes and goes.</summary>
        internal static Func<bool> Asked(string raceId, Func<int?> seedNow)
        {
            bool last = false;
            return () => last = IsShared(seedNow(), raceId) ?? last;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int? ReadSeed() => ResourceScenario.Instance != null && ResourceScenario.Instance.gameSettings != null ? ResourceScenario.Instance.gameSettings.Seed : (int?)null;
    }
}
