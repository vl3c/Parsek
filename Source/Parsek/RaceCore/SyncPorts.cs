using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>The PC's clock, which dates what is shared (design 6.5).</summary>
    internal interface IRaceClock
    {
        DateTime UtcNow { get; }
    }

    /// <summary>What <see cref="RaceSync"/> reaches the world through (design 15.3).</summary>
    internal sealed class SyncPorts
    {
        /// <summary>The save's own race directory.</summary>
        internal IRaceFolder Local;
        internal IRaceClock Clock;
        internal IPublicStateSource Own;
        /// <summary>To the shared folder; null while the player has named none that can be used.</summary>
        internal IRaceTransport Transport;
    }

    /// <summary>
    /// What the exchange of one save remembers for as long as the game stays in it, across its scenes.
    /// All of it can be found again without it: it saves work, and it dates a change by when it was
    /// first seen and not by when it could be shared.
    /// </summary>
    internal sealed class SyncMemory
    {
        internal readonly OwnMirrorIndex Files = new OwnMirrorIndex();
        /// <summary><see cref="Files"/> holds what <c>own/index.cfg</c> says.</summary>
        internal bool FilesRead;
        /// <summary>Files that <c>own/index.cfg</c> does not name yet.</summary>
        internal int UnsavedFiles;
        /// <summary>When each difference to the newest own standing was first seen, by the PC's clock.</summary>
        internal Dictionary<string, DateTime> FirstSeenUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        /// <summary>What the shared folder holds of this player. Null: the next run asks it, which every tick does once.</summary>
        internal SharedOwnFiles Shared;
        /// <summary>What was warned of in this visit of the save, each once.</summary>
        internal readonly HashSet<string> Warned = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The state of the copy to the shared folder as it was last logged.</summary>
        internal string LoggedShare;
        /// <summary>The files of missions that cannot be read whose bytes were found to be right.</summary>
        internal readonly HashSet<string> Verified = new HashSet<string>(StringComparer.Ordinal);
        internal readonly RivalImport Rivals = new RivalImport();
    }

    /// <summary>What one session of the exchange starts from.</summary>
    internal sealed class SyncInputs
    {
        internal string PlayerId;
        internal string RaceId;
        /// <summary>
        /// A standing that only takes flights back is not written: an older save was loaded, and a look at
        /// it costs nothing (design 7.5). R3E-17 replaces this with what tells the look from playing on.
        /// </summary>
        internal bool HoldWithdrawal;
        /// <summary>The race's own format (its <c>race.cfg</c>), which it keeps for life; 0 when that file did not read.</summary>
        internal int RaceFormat;
        internal StandingLook Look;
        /// <summary>
        /// The digest of the last standing this PC wrote. Asked only when the own mirror holds no
        /// standing: with one, the newest says for itself what was shared.
        /// </summary>
        internal string LastStandingDigest;
        /// <summary>False: this game joined and does not know yet what its rivals shared. Null for a race's creator.</summary>
        internal bool? FirstImportDone;
        /// <summary>Null: the race has no end date.</summary>
        internal DateTime? EndRealTime;
        /// <summary>The scan of the own mirror; <see cref="RaceSync.Run"/> keeps it true to what it writes.</summary>
        internal OwnMirrorState Mirror;
        internal SyncMemory Memory;
    }

    internal enum SyncOutcome
    {
        /// <summary>Nothing is shared now; <see cref="SyncResult.Reason"/> says why.</summary>
        NotShared,
        /// <summary>The shared folder was asked what it holds. Run again when the transport has answered.</summary>
        Asking,
        /// <summary>Some flights have no shared files yet. The caller derives them and runs again.</summary>
        Deriving,
        /// <summary>The newest own standing says it all.</summary>
        Unchanged,
        /// <summary>A standing was written.</summary>
        Exported,
    }

    /// <summary>Where this player's standings are on their way to the shared folder.</summary>
    internal enum ShareState
    {
        /// <summary>No shared folder is named.</summary>
        NoFolder,
        /// <summary>It is named and not there. Everything goes out when it is back.</summary>
        Offline,
        /// <summary>Something waits, and <see cref="SyncResult.ShareReason"/> says for what.</summary>
        Held,
        /// <summary><see cref="SyncResult.ShareLeft"/> standings are on their way.</summary>
        Sending,
        UpToDate,
    }

    /// <summary>What one run of the exchange did.</summary>
    internal sealed class SyncResult
    {
        internal SyncOutcome Outcome;
        internal string Reason;
        /// <summary>What this player shares now; null when nothing could be read.</summary>
        internal PublicState PublicState;
        /// <summary>Of the standing in effect; null unless the state is shared.</summary>
        internal string Digest;
        internal ShareState Share;
        internal string ShareReason;
        internal int ShareLeft;
        /// <summary>
        /// One per rival with a seat, as the import has them now; none while the shared folder is not to be
        /// read. Their names are as the files have them: whoever shows one cleans it (<see cref="RaceText"/>).
        /// </summary>
        internal readonly List<RivalStandingVerdict> Verdicts = new List<RivalStandingVerdict>();
        /// <summary>Of the rivals' files: how many are here, and how many there are with those still to come ("receiving n of m").</summary>
        internal int FilesDone;
        internal int FilesTotal;
        /// <summary>The look this player gets from the next load on, because an earlier joiner has the chosen one; -1 when it stays.</summary>
        internal int NewLook = -1;
        /// <summary>The race's screen messages, for one poster to say.</summary>
        internal readonly List<string> Messages = new List<string>();
    }
}
