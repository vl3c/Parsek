using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A standing that was in effect until one of its files stayed wrong.</summary>
    internal struct WithdrawnStanding
    {
        /// <summary>Of its own bytes: others under the number are judged anew.</summary>
        internal string Proof;
        internal RivalFile File;
    }

    /// <summary>What <see cref="RivalImport"/> knows of one rival for as long as the game stays in the save.</summary>
    internal sealed class RivalState
    {
        internal readonly string PlayerId;
        /// <summary>The rival's folder in the local race directory, relative to it.</summary>
        internal readonly string CacheDir;

        /// <summary>The join record; null while none was read.</summary>
        internal PlayerManifest Record;
        /// <summary>The record's bytes while the cache does not hold them.</summary>
        internal byte[] NewRecord;
        /// <summary>He joined since this player last looked, and that is still to be told.</summary>
        internal bool IsNew;

        /// <summary>The standing in effect; null with none.</summary>
        internal Standing Shared;
        /// <summary>
        /// The highest-numbered standing that is not stamped after the race's end, when <see cref="Shared"/>
        /// is; the final board goes by it (design 7.10).
        /// </summary>
        internal Standing BeforeEnd;
        /// <summary>The highest number of a standing in a race format this build does not read; 0 with none.</summary>
        internal int NewerSeq;
        internal bool CacheRead;
        /// <summary>The numbers of the standings in the cache.</summary>
        internal readonly HashSet<int> Cached = new HashSet<int>();
        /// <summary>The flights' and tree files in the cache. A file gets its name there only with the right bytes.</summary>
        internal readonly HashSet<string> Here = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Those whose bytes were found right in this visit: a disk or another program can have damaged one since it was copied.</summary>
        internal readonly HashSet<string> Proven = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Standings older than <see cref="Shared"/> that are stamped after the end too.</summary>
        internal readonly HashSet<int> AfterEnd = new HashSet<int>();
        /// <summary>The proof of the bytes that were refused, by the standing's number.</summary>
        internal readonly Dictionary<int, string> Refused = new Dictionary<int, string>();
        /// <summary>Standings that are not in effect because of a file they name, until that file proves right.</summary>
        internal readonly Dictionary<int, WithdrawnStanding> Withdrawn = new Dictionary<int, WithdrawnStanding>();

        /// <summary>What the opened tree files prove, by the name of the flight's file.</summary>
        internal readonly Dictionary<string, string> Proofs = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly HashSet<string> OpenedTrees = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Every file <see cref="Shared"/> names, which are the first <see cref="SharedFiles"/>, and then <see cref="BeforeEnd"/>.</summary>
        internal readonly List<RivalFile> Named = new List<RivalFile>();
        internal int SharedFiles;
        /// <summary>What <see cref="Named"/> was made of last.</summary>
        internal Standing NamedBy;
        /// <summary>Of those, the ones still to be asked for in this poll: what is not here, and the tree files, which prove the rest.</summary>
        internal List<RivalFile> Wanted = new List<RivalFile>();
        /// <summary>The flights' files that are here and still to be proven again.</summary>
        internal List<RivalFile> Unproven = new List<RivalFile>();

        /// <summary>
        /// The highest number in the shared folder when its standings were last gone through. A poll that is still
        /// asking says nothing new.
        /// </summary>
        internal int NewestSeq;

        /// <summary>Polls in a row in which something of this rival could not be read for a reason that is not in its files.</summary>
        internal int FailedPolls;

        /// <summary>The standings of the cache that were read beside the two above, by number; null for one that does not read.</summary>
        internal readonly Dictionary<int, Standing> Older = new Dictionary<int, Standing>();
        /// <summary>Which files of the cache are kept, and the standings that this was worked out from.</summary>
        internal KeepRule Kept;
        internal string KeptOf;

        // ----- of one poll

        /// <summary>The first answers that are not in yet.</summary>
        internal int Unanswered;
        internal bool Failed;
        /// <summary>A folder of this rival could not be listed.</summary>
        internal bool Unlisted;
        /// <summary>The standings were gone through, as far as they could be read.</summary>
        internal bool Walked;
        /// <summary>As <see cref="Walked"/>, and what could not be read had its polls. Nothing more is waited for.</summary>
        internal bool Settled;
        /// <summary>The numbers of the standings in the shared folder, ascending.</summary>
        internal List<int> Seqs = new List<int>();
        internal readonly HashSet<string> Listed = new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<int> Tried = new HashSet<int>();
        internal readonly HashSet<string> Asked = new HashSet<string>(StringComparer.Ordinal);

        internal RivalState(string playerId, string cacheDir)
        {
            PlayerId = playerId;
            CacheDir = cacheDir;
        }

        internal int AppliedSeq => Shared?.Seq ?? 0;

        internal void BeginPoll()
        {
            Unanswered = 0;
            Failed = Unlisted = Walked = Settled = false;
            Seqs = new List<int>();
            Listed.Clear();
            Tried.Clear();
            Asked.Clear();
            StopAsking();
        }

        internal void StopAsking()
        {
            Wanted.Clear();
            Unproven.Clear();
        }
    }
}
