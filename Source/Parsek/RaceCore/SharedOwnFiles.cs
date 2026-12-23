using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What the shared folder holds of this player, asked once per tick and kept true to what is copied
    /// there since (<see cref="RaceSync"/>).
    /// </summary>
    internal sealed class SharedOwnFiles
    {
        /// <summary>The requests that have no answer yet, by their shared path.</summary>
        internal readonly HashSet<string> Open = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The first answers are in, or will not come before the next tick.</summary>
        internal bool Answered;
        /// <summary>Why nothing goes out in this tick; null while it does.</summary>
        internal string Stop;

        /// <summary>The folder is this race's: by its <c>race.cfg</c>, or by this player's folder when that file is gone.</summary>
        internal bool IsThisRace;
        /// <summary>There is no <c>race.cfg</c>.</summary>
        internal bool NoRaceFile;
        /// <summary>The folder this player joined with is there.</summary>
        internal bool HasPlayerFolder;
        /// <summary>The names of the files there: standings, flights' files and tree files.</summary>
        internal readonly HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The size and write time of each of them, and of the join record (<see cref="RaceArrival.Stamps"/>).</summary>
        internal readonly Dictionary<string, string> Stamps = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>This player's standings there were listed. Without that nothing says that there is none.</summary>
        internal bool StandingsListed;
        /// <summary>The highest number of a standing there; 0 with none, or when it could not be asked.</summary>
        internal int HighestSeq;
        /// <summary>The numbers of the standings there, ascending.</summary>
        internal List<int> Seqs = new List<int>();

        /// <summary>The names of the own files that were brought back; null before any was asked for.</summary>
        internal HashSet<string> Brought;
        /// <summary>The standings among them are in the own mirror, or were refused.</summary>
        internal bool HistoryJudged;
        internal int StandingsTaken;
        /// <summary>A standing that came late does not go on from the own newest one: another computer wrote it.</summary>
        internal bool IsForeign;
        internal int FilesBrought;

        /// <summary>The standing on its way and the files it names; 0 between two.</summary>
        internal int Seq;
        internal readonly List<RaceCopyRequest> Files = new List<RaceCopyRequest>();
        internal int FilesCopied;
        /// <summary>The files to put back, once this tick has looked for them; null before.</summary>
        internal List<OwnFileThere> ToHeal;
        /// <summary>What was kept when it looked.</summary>
        internal KeepRule HealsOf;
        /// <summary>The open requests of that, by their shared path.</summary>
        internal readonly Dictionary<string, OwnFileThere> Healing = new Dictionary<string, OwnFileThere>(StringComparer.Ordinal);
        /// <summary>The files that were put back in this tick.</summary>
        internal readonly List<string> Healed = new List<string>();
        /// <summary>What is of no use there was looked for in this tick.</summary>
        internal bool Pruned;
        /// <summary>Standings whose files the own mirror does not hold as they were named.</summary>
        internal readonly HashSet<int> PassedOver = new HashSet<int>();
    }

    /// <summary>A file of this player as it has to be in the shared folder.</summary>
    internal sealed class OwnFileThere
    {
        internal string Name;
        /// <summary>The size and write time of the file that is there under the name; null: there is none.</summary>
        internal string StampThere;
        internal RaceCopyRequest Copy;
        /// <summary>0 for a file that is no standing.</summary>
        internal int Seq;
    }
}
