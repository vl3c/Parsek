using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A player's name, look and site as a standing carries them (<c>LOOK</c>); they win over the join record's.</summary>
    internal struct StandingLook
    {
        internal string DisplayName;
        internal int Look;
        internal int SiteSlot;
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
        /// <summary>Every once-ever milestone, also those outside the race's ladder. Empty until R3E-11 writes them.</summary>
        internal readonly List<StandingMilestone> Milestones = new List<StandingMilestone>();
        /// <summary>The name a vessel is shown with, by recording id.</summary>
        internal readonly Dictionary<string, string> VesselNames = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>A mission's name, by tree id.</summary>
        internal readonly Dictionary<string, string> MissionNames = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Dated marks on the whole save (<c>SAVE_MARK</c> in <c>DISCLOSURE</c>).</summary>
        internal readonly List<StandingMark> SaveMarks = new List<StandingMark>();
        /// <summary>Reserved (design 7.15, step A); null in this format.</summary>
        internal string Signature;
    }
}
