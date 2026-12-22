using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Parsek
{
    /// <summary>One multiplayer save of this PC, as the Continue page shows it.</summary>
    internal sealed class RaceSaveRow
    {
        /// <summary>The save's folder name.</summary>
        internal string Save;
        /// <summary>The game's title; the save's when the game's files beside it are missing.</summary>
        internal string Title;
        /// <summary>The player's name in the game; null when unknown.</summary>
        internal string PlayerName;
        /// <summary>The mark's game mode; null when the mark does not read.</summary>
        internal string GameMode;
        internal string RaceId;
        internal string PlayerId;
        internal DateTime LastPlayed;
        /// <summary>What is wrong with the save, for the player; null when nothing is.</summary>
        internal string Problem;
        /// <summary>Whether this Parsek can open it as a multiplayer game.</summary>
        internal bool Loads;
        /// <summary>Another row is the same player in the same game, so only the folder tells them apart.</summary>
        internal bool HasTwin;
    }

    /// <summary>
    /// Which saves are multiplayer games and what the Continue page says of each (multiplayer plan
    /// R1-14, R1-26). The race mark in the save decides, not the race folder beside it.
    /// </summary>
    internal static class RaceSaveListing
    {
        internal const string NoteNewer = "Made by a newer Parsek. Update Parsek to play it.";
        internal const string NoteUnreadable = "Its multiplayer data cannot be read.";
        internal const string NoteFilesMissing = "Some of its multiplayer files are missing.";

        private const string ScenarioLine = "SCENARIO";

        /// <summary>
        /// The contents of the race mark's node, cut out of a save file line by line so that a whole
        /// career is never parsed; null when the save has none. It reads the layout
        /// <c>ConfigNode.Save</c> writes: each brace and each node name alone on its line.
        /// </summary>
        internal static string CutMark(TextReader save)
        {
            StringBuilder scenario = null;
            bool isMark = false, scenarioNext = false;
            int depth = 0;
            string line;
            while ((line = save.ReadLine()) != null)
            {
                int start = 0;
                while (start < line.Length && char.IsWhiteSpace(line[start]))
                    start++;
                char first = start < line.Length ? line[start] : '\0';
                if (first == '{')
                {
                    depth++;
                    // GAME is the first level, its scenarios the second.
                    if (depth == 2 && scenarioNext)
                    {
                        scenario = new StringBuilder();
                        isMark = false;
                        continue;
                    }
                }
                else if (first == '}')
                {
                    depth--;
                    if (depth == 1 && scenario != null)
                    {
                        if (isMark)
                            return scenario.ToString();
                        scenario = null;
                    }
                }
                else if (depth == 1)
                    scenarioNext = first == 'S' && line.Trim() == ScenarioLine;
                else if (depth == 2 && scenario != null && first == 'n' && !isMark)
                {
                    string[] parts = line.Split(new[] { '=' }, 2);
                    if (parts.Length == 2 && parts[0].Trim() == "name")
                    {
                        isMark = parts[1].Trim() == RaceFormat.ScenarioModuleName;
                        // Another module's data can be megabytes: keep none of it.
                        if (!isMark)
                            scenario = null;
                    }
                }
                scenario?.Append(line).Append('\n');
            }
            return null;
        }

        /// <summary>
        /// The row of a save with a mark. <paramref name="race"/> and <paramref name="local"/> are the
        /// files beside the save, null when they do not read.
        /// </summary>
        internal static RaceSaveRow ToRow(string save, DateTime lastPlayed, string markText, RaceManifest race, RaceLocal local)
        {
            var row = new RaceSaveRow { Save = save, Title = save, LastPlayed = lastPlayed };
            RaceLink link = null;
            string reason;
            try
            {
                RaceLinkCodec.TryRead(ConfigNode.Parse(markText), out link, out reason);
            }
            catch (Exception ex)
            {
                reason = RaceCfgText.ParsePrefix + ex.GetType().Name;
            }
            if (link == null)
            {
                row.Problem = reason == RaceLinkCodec.ReasonFormatNewer ? NoteNewer : NoteUnreadable;
                return row;
            }

            row.Loads = true;
            row.RaceId = link.RaceId;
            row.PlayerId = link.PlayerId;
            row.GameMode = link.GameMode;
            bool ownRace = race != null && race.RaceId == link.RaceId;
            if (ownRace)
                row.Title = race.Title;
            row.PlayerName = local?.DisplayName;
            if (!ownRace || local == null)
                row.Problem = NoteFilesMissing;
            return row;
        }

        /// <summary>Sorts the rows, last played first, and marks those only their folders tell apart.</summary>
        internal static void Arrange(List<RaceSaveRow> rows)
        {
            rows.Sort((a, b) =>
            {
                int byDate = b.LastPlayed.CompareTo(a.LastPlayed);
                return byDate != 0 ? byDate : string.CompareOrdinal(a.Save, b.Save);
            });
            foreach (RaceSaveRow row in rows)
                row.HasTwin = row.RaceId != null
                    && rows.Exists(o => o != row && o.RaceId == row.RaceId && o.PlayerId == row.PlayerId);
        }
    }
}
