using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a player's game runs with that the race was not made with (design 7.12). It is shown and
    /// never changes a point: what does not score is marked on the flights and dates themselves.
    /// </summary>
    internal sealed class RaceDisclosure
    {
        /// <summary>The words of <see cref="StandingGame.ContentDiffers"/>; a newer Parsek may have more.</summary>
        internal const string DiffersInTree = "tree", DiffersInPhysics = "physics", DiffersInPlanets = "planets", DiffersInMods = "mods",
            DiffersInParts = "parts";

        /// <summary>The detail of a save mark that a contract's reward left, beside the three of <see cref="ToolUseDecision"/>.</summary>
        internal const string CheatedContract = "contract";

        internal RaceModDiff Mods = new RaceModDiff();

        /// <summary>The <see cref="RaceDifficulty.Keys"/> with another value.</summary>
        internal readonly List<string> Settings = new List<string>();

        /// <summary>Parsek's test tools ran in the player's save.</summary>
        internal bool TestTooling;

        /// <summary>What the install differs in from the race's content table.</summary>
        internal string[] ContentDiffers = new string[0];

        /// <summary>
        /// No flight that this game records now scores (design 7.2): the install is not the race's, or the game has come
        /// to its <see cref="SaveMark"/>. Parts with other values alone keep only the flights with one of them from it.
        /// </summary>
        internal bool NotScoring => IsPastSaveMark || HasOtherGame;

        /// <summary>It differs in more than the values of parts.</summary>
        internal bool HasOtherGame => Array.Exists(ContentDiffers, d => d != DiffersInParts);

        /// <summary>The first mark on the whole save: nothing from its date on scores. Null with none.</summary>
        internal StandingMark? SaveMark;

        /// <summary>The player's game had come to the date of the <see cref="SaveMark"/>. After a rewind to before it,
        /// it may not have.</summary>
        internal bool IsPastSaveMark;

        /// <summary>How many milestone dates the player's debug menu made. The board has none of them.</summary>
        internal int DebugCompleted;

        internal bool IsAny => TestTooling || DebugCompleted > 0 || SaveMark != null || Settings.Count + Mods.Count + ContentDiffers.Length > 0;

        /// <summary>What one of the two does not say is no difference.</summary>
        /// <param name="standing">Null for a player who has shared nothing yet.</param>
        internal static RaceDisclosure Of(Standing standing, RaceManifest race)
        {
            var found = new RaceDisclosure();
            if (standing == null)
                return found;
            found.TestTooling = standing.Game.TestTooling;
            found.SaveMark = RaceBoard.First(standing.SaveMarks);
            found.DebugCompleted = standing.DebugCompletions.Count;
            found.IsPastSaveMark = found.SaveMark != null && found.SaveMark.Value.UT <= standing.FrontierUT;
            if (standing.Game.ContentDiffers != null)
                found.ContentDiffers = standing.Game.ContentDiffers.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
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
