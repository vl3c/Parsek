using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A player's name, look and site as a standing carries them (<c>LOOK</c>); they win over the join record's.</summary>
    internal struct StandingLook
    {
        internal string DisplayName;
        /// <summary>The player's color, a row of <see cref="RaceLookTable"/>. No two players have the same.</summary>
        internal int Look;
        /// <summary>The suit of his kerbals, a row too; null: that of <see cref="Look"/>.</summary>
        internal int? Suit;
        internal int SiteSlot;

        internal int Wears => Suit ?? Look;
    }

    /// <summary>What a player's game runs with, as the race's own file says it of the creator's.</summary>
    internal struct StandingGame
    {
        /// <summary>A <c>MOD_LIST</c>; null when it is not said.</summary>
        internal ConfigNode Mods;
        /// <summary>A <c>DIFFICULTY</c> with the <see cref="RaceDifficulty.Keys"/>; null when it is not said.</summary>
        internal ConfigNode Difficulty;
        /// <summary>Parsek's test tools ran in this save, at any time.</summary>
        internal bool TestTooling;
        /// <summary>
        /// What the install differs in from the race's content table (<see cref="RaceDisclosure.DiffersInTree"/> and
        /// its like), with commas between; null when in nothing.
        /// </summary>
        internal string ContentDiffers;
    }

    /// <summary>
    /// A player's whole public state at one share, as read from a <c>.pstd</c> file (design 6.1).
    /// Nothing changes one after <see cref="StandingCodec"/> has read it. A block this build does not
    /// read yet is passed over; the task that reads it adds its field here.
    /// </summary>
    internal sealed class Standing
    {
        /// <summary>The share number: it alone says which of a player's standings is newer.</summary>
        internal int Seq;
        internal string PlayerId;
        internal int RaceFormat;
        /// <summary>
        /// <see cref="RaceFormatClass.Current"/>, or <see cref="RaceFormatClass.Newer"/>: such a
        /// standing is not applied, only what could be read of it is shown (design 6.3).
        /// </summary>
        internal RaceFormatClass FormatClass;
        /// <summary>UTC, by the writer's own clock. It may be lower than the standing's before it (design 6.5).</summary>
        internal DateTime ExportedRealTime;
        /// <summary>
        /// The writer's clock was found to be slow, and the stamp is the latest date that is known instead (<see cref="RaceSync.GameTime"/>).
        /// This is the one of the writer's newest standing that has its date from the clock. Null when this one has.
        /// </summary>
        internal DateTime? LastByClock;
        internal DateTime StampByClock => LastByClock ?? ExportedRealTime;
        /// <summary>The standing <see cref="PrevHash"/> proves; 0 for a player's first.</summary>
        internal int PrevSeq;
        /// <summary>The SHA-256 of that standing's file; null for a player's first.</summary>
        internal string PrevHash;
        /// <summary>Why it was written when nothing had changed; null otherwise.</summary>
        internal string ShareNote;
        internal double FrontierUT;
        internal StandingLook Look;
        internal readonly List<StandingRecording> Recordings = new List<StandingRecording>();
        internal readonly List<StandingTree> Trees = new List<StandingTree>();
        /// <summary>Every once-ever milestone, also those outside the race's ladder.</summary>
        internal readonly List<StandingMilestone> Milestones = new List<StandingMilestone>();
        /// <summary>By recording id.</summary>
        internal readonly List<StandingLeftover> Leftovers = new List<StandingLeftover>();
        /// <summary>By recording id, then by date.</summary>
        internal readonly List<StandingFlag> Flags = new List<StandingFlag>();
        /// <summary>By tree id, then by date; of one tree no two at a time.</summary>
        internal readonly List<StandingLoop> Loops = new List<StandingLoop>();
        /// <summary>
        /// Why each loop row of the file that is not in <see cref="Loops"/> was passed over. A loop that cannot be
        /// drawn costs its launches, never the standing.
        /// </summary>
        internal readonly List<string> LoopsPassedOver = new List<string>();
        /// <summary>The player's own numbers, by id; also those that this build does not know, which it does not read.</summary>
        internal readonly List<StandingStat> Stats = new List<StandingStat>();
        /// <summary>Why each row of them that is not in <see cref="Stats"/> was passed over.</summary>
        internal readonly List<string> StatsPassedOver = new List<string>();
        /// <summary>The name a vessel is shown with, by recording id.</summary>
        internal readonly Dictionary<string, string> VesselNames = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>A mission's name, by tree id.</summary>
        internal readonly Dictionary<string, string> MissionNames = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>The mods, the difficulty settings and the test tools (in <c>DISCLOSURE</c>).</summary>
        internal StandingGame Game;
        /// <summary>Dated marks on the whole save (<c>SAVE_MARK</c> in <c>DISCLOSURE</c>).</summary>
        internal readonly List<StandingMark> SaveMarks = new List<StandingMark>();
        /// <summary>The milestones that the player's debug menu completed (<c>DEBUG_COMPLETION</c> in <c>DISCLOSURE</c>).</summary>
        internal readonly List<StandingDebugCompletion> DebugCompletions = new List<StandingDebugCompletion>();
        /// <summary>
        /// The highest standing of each rival that was in effect on the writer's PC before this one was written, by
        /// player id. What a player had seen decides what he can still be first at (design 7.11).
        /// </summary>
        internal readonly Dictionary<string, int> Seen = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>The SHA-256 of the file of each of <see cref="Seen"/>.</summary>
        internal readonly Dictionary<string, string> SeenProofs = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>What counts for the player at the last end that had passed; null while there is none, and once the game went on from it.</summary>
        internal StandingCounts Counts;
        /// <summary>The player chose another stage, which has not started yet; null when not.</summary>
        internal StageChoice Next;
        /// <summary>Every extension of the game that the writer knew, each going on from the end of the one before it.</summary>
        internal readonly List<StageRow> Stages = new List<StageRow>();
        /// <summary>The player chose to stop: nobody waits for the next share.</summary>
        internal bool Stopped;
        /// <summary>Reserved (design 7.15, step A); null in this format.</summary>
        internal string Signature;
    }
}
