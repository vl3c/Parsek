using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One effective recording of a standing (design 6.1, <c>REC</c>). A board is checked from these
    /// rows alone; the proofs of the two payload files are in the tree file.
    /// </summary>
    internal sealed class StandingRecording
    {
        internal string Id;
        internal string TreeId;
        internal double StartUT;
        internal double EndUT;
        /// <summary>The hash name of its trajectory file.</summary>
        internal string Prec;
        /// <summary>The hash name of its ghost snapshot; null when the flight has none.</summary>
        internal string Ghost;
        /// <summary>The layout of the SHARED trajectory file.</summary>
        internal int FormatVersion;
        internal int SchemaGeneration;
        /// <summary>Cheat, debug and test tools used while it was flown (<c>TOOL</c>).</summary>
        internal readonly List<StandingMark> Tools = new List<StandingMark>();
        /// <summary>Parts outside the counted sets on its path (<c>UNCOUNTED</c>).</summary>
        internal readonly List<StandingMark> Uncounted = new List<StandingMark>();
    }

    /// <summary>A tree file of a standing (<c>TREE</c>).</summary>
    internal struct StandingTree
    {
        internal string Id;
        internal string Hash;
        internal string Proof;
    }

    /// <summary>
    /// One time a player reached a once-ever stock milestone. A player has more than one row for a
    /// milestone after a rewind and an earlier flight that reached it again.
    /// </summary>
    internal struct StandingMilestone
    {
        /// <summary>As the ledger spells it (<see cref="LadderMilestone.StockIds"/>).</summary>
        internal string MilestoneId;
        internal double UT;
        /// <summary>The flight that shows it; empty when no recording ran.</summary>
        internal string RecordingId;
        /// <summary>The share number of the player's first standing with this date.</summary>
        internal int Since;
    }

    /// <summary>
    /// A row that takes the score from every date at or after its own. Its kind is kept as the text it
    /// was written as: a kind this build does not know marks the date all the same, so an older build
    /// never scores what a newer one does not.
    /// </summary>
    internal struct StandingMark
    {
        /// <summary>The tool's kind, the uncounted part's <c>why</c>, or the save mark's kind.</summary>
        internal string MarkKind;
        /// <summary>The tool's detail or the part's name; may be null.</summary>
        internal string Detail;
        internal double UT;
    }
}
