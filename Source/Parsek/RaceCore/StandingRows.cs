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
        /// <summary>The name of the place it was launched from; null for a flight that does not begin at a launch.</summary>
        internal string LaunchSite;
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
        /// <summary>Of a docking: the flight's record has the docked ship in orbit at that moment.</summary>
        internal bool InOrbit;
        /// <summary>The way to the body when nobody flew the ship then; null for any other date.</summary>
        internal CoastToBody Coast;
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

    /// <summary>A milestone date that a button or a command of KSP's debug menu made (<c>DEBUG_COMPLETION</c>). The board drops it.</summary>
    internal struct StandingDebugCompletion
    {
        /// <summary>As <see cref="StandingMilestone.MilestoneId"/>.</summary>
        internal string MilestoneId;
        internal double UT;
    }

    /// <summary>A vessel a flight left in the world, and how long it stood there (<c>L</c>). One row at most for a flight.</summary>
    internal struct StandingLeftover
    {
        internal string RecordingId;
        /// <summary>The flight's end.</summary>
        internal double FromUT;
        /// <summary>Null while it still stands.</summary>
        internal double? UntilUT;
        /// <summary>Stock's name of the vessel's type, for its map icon; null when it is not known.</summary>
        internal string TypeName;

        internal static int Compare(StandingLeftover a, StandingLeftover b)
        {
            return string.CompareOrdinal(a.RecordingId, b.RecordingId);
        }
    }

    /// <summary>A flag planted during a flight (<c>F</c>). Its texts are as the player typed them, line ends too.</summary>
    internal struct StandingFlag
    {
        internal string RecordingId;
        internal string SiteName;
        /// <summary>The one place where a kerbal's name is shared (design 4.3).</summary>
        internal string PlacedBy;
        internal string Plaque;
        /// <summary>The texture's path in the writer's install.</summary>
        internal string FlagUrl;
        internal string BodyName;
        internal double Latitude;
        internal double Longitude;
        internal double Altitude;
        /// <summary>Relative to the surface: x, y, z, w.</summary>
        internal double[] Rotation;
        internal double UT;
        /// <summary>When it was taken away; null while it stands.</summary>
        internal double? PickupUT;

        internal static int Compare(StandingFlag a, StandingFlag b)
        {
            int order = string.CompareOrdinal(a.RecordingId, b.RecordingId);
            order = order != 0 ? order : a.UT.CompareTo(b.UT);
            order = order != 0 ? order : a.Latitude.CompareTo(b.Latitude);
            return order != 0 ? order : a.Longitude.CompareTo(b.Longitude);
        }
    }

    /// <summary>
    /// One mission a player flies in a loop (<c>LOOP</c>, design 6.1, 7.7), from <see cref="FromUT"/> up to
    /// <see cref="UntilUT"/>. Launch number n (from 0) leaves at <see cref="FirstUT"/> + n x
    /// <see cref="EverySeconds"/> and shows the flown flight from <see cref="StartUT"/> on. A changed loop is a
    /// new row, and the one before it keeps the date of the change, so an old date shows what flew then.
    /// Nothing in it moves with the clock: a row is shared once, never once for each launch.
    /// </summary>
    internal sealed class StandingLoop
    {
        internal string TreeId;
        internal double FirstUT;
        internal double EverySeconds;
        /// <summary>The recorded date each launch begins with.</summary>
        internal double StartUT;
        internal double FromUT;
        /// <summary>When it was turned off, changed or deleted; null while it flies.</summary>
        internal double? UntilUT;
        internal readonly List<StandingLoopShip> Ships = new List<StandingLoopShip>();

        internal static int Compare(StandingLoop a, StandingLoop b)
        {
            int order = string.CompareOrdinal(a.TreeId, b.TreeId);
            return order != 0 ? order : a.FromUT.CompareTo(b.FromUT);
        }
    }

    /// <summary>One recording of a looped mission and the part of it each launch shows (<c>SHIP</c>), in recorded dates.</summary>
    internal struct StandingLoopShip
    {
        internal string RecordingId;
        internal double StartUT;
        internal double EndUT;
        /// <summary>How long the ship is drawn on where its recording left it: <see cref="EndUT"/>, or later.</summary>
        internal double DrawnUntilUT;

        internal static int Compare(StandingLoopShip a, StandingLoopShip b)
        {
            return string.CompareOrdinal(a.RecordingId, b.RecordingId);
        }
    }
}
