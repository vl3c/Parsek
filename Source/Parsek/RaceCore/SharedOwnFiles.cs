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
        internal int FilesBrought;

        /// <summary>The standing on its way and the files it names; 0 between two.</summary>
        internal int Seq;
        internal readonly List<RaceCopyRequest> Files = new List<RaceCopyRequest>();
        internal int FilesCopied;
        /// <summary>What is of no use there was looked for in this tick.</summary>
        internal bool Pruned;
        /// <summary>Standings whose files the own mirror does not hold as they were named.</summary>
        internal readonly HashSet<int> PassedOver = new HashSet<int>();
    }
}
