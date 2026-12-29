using System;
using System.Collections.Generic;

namespace Parsek
{
    internal enum RivalStandingOutcome
    {
        /// <summary>The rival's newest standing is in effect.</summary>
        Applied,
        /// <summary>
        /// A newer one is still arriving, or something the rival shared was refused; the good one before
        /// it, if any, stays in effect.
        /// </summary>
        KeptPrevious,
        /// <summary>The rival plays a race format this build does not read.</summary>
        NewerFormat,
        /// <summary>No standing of the rival can be used.</summary>
        Refused,
    }

    /// <summary>
    /// What the import found of one rival (design 7.6). The import (R3E-18) makes these; the rival
    /// store and the board read them.
    /// </summary>
    internal struct RivalStandingVerdict
    {
        internal string PlayerId;
        /// <summary>The rival's folder in the local race directory, relative to it.</summary>
        internal string CacheDir;
        internal RivalStandingOutcome Outcome;
        /// <summary>The share number of <see cref="Shared"/>; 0 with none.</summary>
        internal int AppliedSeq;
        /// <summary>The standing in effect; null with none.</summary>
        internal Standing Shared;
        /// <summary>The last standing stamped before the race's end, which can be <see cref="Shared"/>; null with none, or without an end.</summary>
        internal Standing BeforeEnd;
        /// <summary>One of the rival's older standings by its number; null when it is not here.</summary>
        internal Func<int, Standing> Kept;
        /// <summary>The SHA-256 of one of the rival's standings by its number; null when it was never seen here.</summary>
        internal Func<int, string> ProofOf;
        /// <summary>
        /// When this PC first took a standing of the rival with this number or a higher one, up to
        /// <see cref="BeforeEnd"/>'s, in UTC by its own clock; null when it does not know.
        /// </summary>
        internal Func<int, DateTime?> SeenFrom;
        /// <summary>Of the files the standing in effect names: how many are here, and how many there are.</summary>
        internal int FilesDone;
        internal int FilesTotal;
        /// <summary>The join record; null when it is missing. The standing's name, look and site win over it.</summary>
        internal PlayerManifest Manifest;
        /// <summary>
        /// What is marked on this player's row (design 7.15): that files in the player's folder were changed, and how
        /// that was noticed (<see cref="WitnessLog.MarkPrefix"/>). A mark moves no point.
        /// </summary>
        internal List<string> Marks;
        /// <summary>
        /// Where this player says to have seen another standing than this PC knows (design 7.15): his id, the id of
        /// the player whose standing it is, and its number, with a blank between them. It changes neither a score nor
        /// which standing is in effect.
        /// </summary>
        internal List<string> Disagreements;
    }
}
