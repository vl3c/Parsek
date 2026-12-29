using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which of a player's shared files are kept (design 6.3, "What is kept"): the last standings, the last one
    /// before the race's end, those that count at the ends before it, and the ones in which a date of these (of the
    /// last standings only the newest) first appeared. The files of flights and missions only for the newest few and the last before the end:
    /// an older standing is there for its dates, which open no flight.
    /// </summary>
    internal sealed class KeepRule
    {
        internal const int StandingsKept = 20;
        internal const int StandingsWithFiles = 3;

        /// <summary>The names of the files that are kept. One of them need not be there.</summary>
        internal readonly HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal);

        private KeepRule()
        {
        }

        /// <summary>
        /// Whether a time comes after the race's end: the end itself does. Of a standing the clock of whoever
        /// wrote it says so.
        /// </summary>
        internal static bool IsAfterEnd(DateTime stamp, DateTime? end)
        {
            return end.HasValue && stamp >= end.Value;
        }

        /// <summary>
        /// The standing that counts at the end: of those stamped before it the one with the highest number,
        /// since stamps need not rise with the numbers. 0 while the race has no end or none is.
        /// </summary>
        internal static int LastBeforeEnd(IEnumerable<KeyValuePair<int, DateTime>> stamps, DateTime? end)
        {
            int last = 0;
            foreach (KeyValuePair<int, DateTime> stamp in stamps)
            {
                if (end.HasValue && !IsAfterEnd(stamp.Value, end))
                    last = Math.Max(last, stamp.Key);
            }
            return last;
        }

        /// <param name="seqs">The number of every standing there.</param>
        /// <param name="lastBeforeEnd"><see cref="LastBeforeEnd"/>.</param>
        /// <param name="counted">Those that count at an end the game went on from (<see cref="RaceStages.CountedOf"/>).</param>
        /// <param name="keptAfter"><see cref="RaceStages.KeptAfter"/>.</param>
        /// <param name="read">A standing by its number; null when it cannot be read.</param>
        /// <returns>Null when one that decides cannot be read: then nothing is known to be of no use.</returns>
        internal static KeepRule For(IEnumerable<int> seqs, int lastBeforeEnd, ICollection<int> counted, int? keptAfter, Func<int, Standing> read)
        {
            var rule = new KeepRule();
            var newestFirst = new SortedSet<int>(seqs, Comparer<int>.Create((a, b) => b.CompareTo(a)));
            int place = 0;
            foreach (int seq in newestFirst)
            {
                bool isCounted = counted.Contains(seq);
                if (place < StandingsKept || seq == lastBeforeEnd || isCounted || seq > keptAfter)
                    rule.Names.Add(RaceFileNames.Standing(seq));
                bool hasFiles = place < StandingsWithFiles || seq == lastBeforeEnd;
                if (hasFiles || isCounted)
                {
                    Standing standing = read(seq);
                    if (standing == null)
                        return null;
                    if (hasFiles)
                        rule.AddFiles(standing);
                    if (place == 0 || seq == lastBeforeEnd || isCounted)
                        standing.Milestones.ForEach(m => rule.Names.Add(RaceFileNames.Standing(m.Since)));
                }
                place++;
            }
            return rule;
        }

        private void AddFiles(Standing standing)
        {
            foreach (StandingRecording rec in standing.Recordings)
            {
                AddFile(rec.Id, rec.Prec, RaceFileNames.TrajectorySuffix);
                AddFile(rec.Id, rec.Ghost, RaceFileNames.GhostSuffix);
            }
            foreach (StandingTree tree in standing.Trees)
                AddFile(tree.Id, tree.Hash, RaceFileNames.TreeSuffix);
        }

        private void AddFile(string id, string hash, string suffix)
        {
            if (hash != null)
                Names.Add(RaceFileNames.Payload(id, hash, suffix));
        }

        /// <summary>The name that a copy has once it is whole.</summary>
        internal static string WholeName(string name)
        {
            return name.EndsWith(RaceFileNames.PartSuffix, StringComparison.Ordinal) ? name.Substring(0, name.Length - RaceFileNames.PartSuffix.Length) : name;
        }

        /// <summary>
        /// Whether a name in a player's folder is a file of the exchange, or a copy of one that was cut off and that
        /// nobody goes on with. Anything else there is not Parsek's to delete.
        /// </summary>
        internal static bool IsOurs(string name, out RaceFileKind kind)
        {
            RaceFileName file;
            bool isOurs = RaceFileNames.TryParse(WholeName(name), out file, out _);
            kind = file.FileKind;
            return isOurs;
        }
    }
}
