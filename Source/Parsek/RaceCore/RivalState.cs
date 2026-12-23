using System;
using System.Collections.Generic;

namespace Parsek
{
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
        /// <summary>
        /// Those whose bytes were found right in this visit, and by which proof: a disk or another program can have damaged one
        /// since it was copied.
        /// </summary>
        internal readonly Dictionary<string, string> Proven = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Standings older than <see cref="Shared"/> that are stamped after the end too.</summary>
        internal readonly HashSet<int> AfterEnd = new HashSet<int>();
        /// <summary>What was seen and refused of him, on this PC and in every visit. Null until the cache was read.</summary>
        internal WitnessLog Witness;
        /// <summary>What <c>witness.cfg</c> says; null when there is none, or not all of it was read.</summary>
        internal string WitnessText;
        /// <summary>It is there and could not be read now, so nobody knows what was refused before.</summary>
        internal bool IsWitnessUnread;
        /// <summary>Standings that came into effect since the receipts of the others were last looked at.</summary>
        internal readonly HashSet<int> Fresh = new HashSet<int>();
        /// <summary>Standings whose shared file was found as it should be in this visit.</summary>
        internal readonly HashSet<int> Right = new HashSet<int>();
        /// <summary>Refused standings that had their turn to be looked at again; it begins anew when all that the walk comes by had.</summary>
        internal readonly HashSet<int> HadTurn = new HashSet<int>();
        /// <summary>What <see cref="Shared"/> says of others, and this PC knows otherwise.</summary>
        internal readonly List<string> Disagreements = new List<string>();

        /// <summary>What the opened tree files prove, by the name of the flight's file.</summary>
        internal readonly Dictionary<string, string> Proofs = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>The tree files that were opened, and by which proof each was right then.</summary>
        internal readonly Dictionary<string, string> OpenedTrees = new Dictionary<string, string>(StringComparer.Ordinal);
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
        /// <summary>One of them is there and still could not be.</summary>
        internal bool ListFailed;
        /// <summary>The rival has standings, and the file that says whose they are is not here yet.</summary>
        internal bool IsWithoutRecord;
        /// <summary>The standings were gone through, as far as they could be read.</summary>
        internal bool Walked;
        /// <summary>As <see cref="Walked"/>, and what could not be read had its polls. Nothing more is waited for.</summary>
        internal bool Settled;
        /// <summary>The numbers of the standings in the shared folder, ascending.</summary>
        internal List<int> Seqs = new List<int>();
        internal readonly HashSet<string> Listed = new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<int> Tried = new HashSet<int>();
        internal readonly HashSet<string> Asked = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The player has a folder.</summary>
        internal bool IsThere;
        /// <summary>How many refused standings were looked at again.</summary>
        internal int Turns;
        /// <summary>The standings of the cache whose shared file was read again.</summary>
        internal readonly HashSet<int> Checked = new HashSet<int>();
        internal bool IsChecking;

        internal RivalState(string playerId, string cacheDir)
        {
            PlayerId = playerId;
            CacheDir = cacheDir;
        }

        internal int AppliedSeq => Shared?.Seq ?? 0;

        internal void BeginPoll()
        {
            Unanswered = 0;
            Failed = Unlisted = ListFailed = IsWithoutRecord = Walked = Settled = IsThere = IsChecking = false;
            Turns = 0;
            Checked.Clear();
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
