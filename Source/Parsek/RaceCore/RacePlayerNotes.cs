using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What is to be said beside a rival's name about their shared files (design 7.12, 7.15). It is shown and never
    /// changes a point.
    /// </summary>
    internal sealed class RacePlayerNotes
    {
        /// <summary>The order in which a cause is named: what the players can do something about comes first.</summary>
        private static readonly string[] Causes = { WitnessLog.WordTwoVersions, WitnessLog.WordBackwards, WitnessLog.WordChain, WitnessLog.WordChanged };

        /// <summary>Files in the player's folder were changed.</summary>
        internal bool FilesChanged;
        /// <summary>How that was noticed: one of <see cref="WitnessLog"/>'s words. Null when this build knows none of them.</summary>
        internal string Cause;
        /// <summary>A newer Parsek wrote the player's latest share.</summary>
        internal bool NewerParsek;
        /// <summary>The player saw other bytes than this PC under this share number; 0 when they agree.</summary>
        internal int DisagreesOnSeq;
        /// <summary>Whose share that is.</summary>
        internal string DisagreesOnPlayer;
        /// <summary>The parts of the player's ships, each once, that this game does not have. Known once a flight was opened.</summary>
        internal IReadOnlyList<string> MissingParts = new string[0];

        internal bool IsAny => FilesChanged || NewerParsek || DisagreesOnSeq > 0 || MissingParts.Count > 0;

        internal static RacePlayerNotes Of(RacePlayerRecord player)
        {
            var notes = new RacePlayerNotes
            {
                FilesChanged = player.Marks.Count > 0,
                Cause = Array.Find(Causes, word => player.Marks.Contains(WitnessLog.Mark(word))),
                NewerParsek = player.HasNewerShare || player.Applied != null && !player.CheckedHere,
            };
            if (player.Disagreements.Count > 0)
            {
                // <who says it> <whose share> <its number>
                string[] first = player.Disagreements[0].Split(' ');
                notes.DisagreesOnPlayer = first[1];
                notes.DisagreesOnSeq = int.Parse(first[2], CultureInfo.InvariantCulture);
            }
            return notes;
        }
    }
}
