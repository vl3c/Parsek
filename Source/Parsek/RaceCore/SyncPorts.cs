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
        /// <summary>
        /// As the last run worked it out: a flight runs no exchange and shows this one. Null before the
        /// first run, and when the race's rules are not known.
        /// </summary>
        internal RaceBoard Board;
    }

    /// <summary>What one session of the exchange starts from.</summary>
    internal sealed class SyncInputs
    {
        internal string PlayerId;
        /// <summary>The race's own format (its <c>race.cfg</c>), which it keeps for life; 0 when that file did not read.</summary>
        internal int RaceFormat;
        /// <summary>The race's own file, which has its rules; null when it did not read. Without it there is no board.</summary>
        internal RaceManifest Race;
        /// <summary>The names of the bodies of the running game; null when they could not be read.</summary>
        internal ICollection<string> KnownBodies;
        internal StandingLook Look;
        internal StandingGame Game;
        /// <summary>
        /// The digest of the last standing this PC wrote. Asked only when the own mirror holds no
        /// standing: with one, the newest says for itself what was shared.
        /// </summary>
        internal string LastStandingDigest;
        /// <summary>The scan of the own mirror; <see cref="RaceSync.Run"/> keeps it true to what it writes.</summary>
        internal OwnMirrorState Mirror;
        internal SyncMemory Memory;
    }

    internal enum SyncOutcome
    {
        /// <summary>Nothing is shared now; <see cref="SyncResult.Reason"/> says why.</summary>
        NotShared,
        /// <summary>Some flights have no shared files yet. The caller derives them and runs again.</summary>
        Deriving,
        /// <summary>The newest own standing says it all.</summary>
        Unchanged,
        /// <summary>A standing was written.</summary>
        Exported,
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
        /// <summary>One per rival. Empty until the import (R3E-18) fills it.</summary>
        internal readonly List<RivalStandingVerdict> Verdicts = new List<RivalStandingVerdict>();
        /// <summary>Null when the race's file did not read or names a ladder of a newer build.</summary>
        internal RaceBoard Board;
        /// <summary>The race's screen messages, for one poster to say.</summary>
        internal readonly List<string> Messages = new List<string>();
    }
}
