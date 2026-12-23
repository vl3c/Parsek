using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a player's game runs with that the race was not made with (design 7.12). It is shown and
    /// never changes a point.
    /// </summary>
    internal sealed class RaceDisclosure
    {
        internal RaceModDiff Mods = new RaceModDiff();

        /// <summary>The <see cref="RaceDifficulty.Keys"/> with another value.</summary>
        internal readonly List<string> Settings = new List<string>();

        /// <summary>Parsek's test tools ran in the player's save.</summary>
        internal bool TestTooling;

        internal bool IsAny => TestTooling || Settings.Count + Mods.Count > 0;

        /// <summary>What one of the two does not say is no difference.</summary>
        /// <param name="standing">Null for a player who has shared nothing yet.</param>
        internal static RaceDisclosure Of(Standing standing, RaceManifest race)
        {
            var found = new RaceDisclosure();
            if (standing == null)
                return found;
            found.TestTooling = standing.Game.TestTooling;
            if (standing.Game.Mods != null && race.ModList != null)
                found.Mods = RaceModDiff.Compare(race.ModList, standing.Game.Mods);
            if (standing.Game.Difficulty == null || race.Difficulty == null)
                return found;
            foreach (string key in RaceDifficulty.Keys)
            {
                string at = race.Difficulty.GetValue(key), now = standing.Game.Difficulty.GetValue(key);
                if (at != null && now != null && at != now)
                    found.Settings.Add(key);
            }
            return found;
        }
    }
}
