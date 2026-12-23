using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What this game found wrong with its own files in the shared folder, and what it put back there, in one visit
    /// of the save. One look proves nothing: a sync program brings files one by one and each a part at a time. And
    /// a file that is wrong again each time it was put back is written by another computer, which does the same.
    /// </summary>
    internal sealed class OwnHeal
    {
        /// <summary>A poll says something new about a file only so long after the last one that did.</summary>
        internal static readonly TimeSpan CountsAfter = TimeSpan.FromSeconds(45);
        /// <summary>How many polls have to find the same before it is taken for true.</summary>
        internal const int PatientPolls = 2;
        /// <summary>A file is put back so often. Wrong once more, two computers write it (design 7.15).</summary>
        internal const int MostPutBack = 2;
        /// <summary>
        /// Wrong again within so many polls of having been put back is an answer to it. The other computer has its own
        /// patience, and its files take their time both ways.
        /// </summary>
        internal const int AnswerPolls = 10;

        private sealed class WrongThere
        {
            /// <summary>The stamp of the file that is there; null: there is none.</summary>
            internal string StampThere;
            internal int FirstPoll, Times;
            internal DateTime CountedAt;
        }

        private sealed class HealCount
        {
            internal int Poll, Times;
        }

        private readonly Dictionary<string, WrongThere> wrong = new Dictionary<string, WrongThere>(StringComparer.Ordinal);
        private readonly Dictionary<string, HealCount> putBack = new Dictionary<string, HealCount>(StringComparer.Ordinal);
        private int poll;
        private DateTime pollAt;

        /// <summary>Two computers write the shared files. Nothing goes there any more until this is another <see cref="OwnHeal"/>.</summary>
        internal bool IsStopped { get; private set; }

        internal void BeginPoll(DateTime now)
        {
            poll++;
            pollAt = now;
        }

        /// <summary>
        /// Forgets which files are gone when one of them came by itself: then the folder is still being filled, and the
        /// others may come too.
        /// </summary>
        internal void NoteThere(ICollection<string> names)
        {
            var gone = new List<string>();
            bool fills = false;
            foreach (KeyValuePair<string, WrongThere> finding in wrong)
            {
                if (finding.Value.StampThere != null)
                    continue;
                gone.Add(finding.Key);
                fills |= names.Contains(finding.Key);
            }
            if (fills)
                gone.ForEach(name => wrong.Remove(name));
        }

        /// <summary>Whether the file with this stamp was found to be wrong before. It need not be read again for that.</summary>
        internal bool IsKnownWrong(string name, string stamp)
        {
            WrongThere finding;
            return wrong.TryGetValue(name, out finding) && finding.StampThere == stamp;
        }

        /// <summary>Notes that the file is wrong or gone, and says whether that has been so for long enough.</summary>
        internal bool IsWrongForGood(string name, string stamp)
        {
            WrongThere finding;
            if (!wrong.TryGetValue(name, out finding) || finding.StampThere != stamp)
                wrong[name] = finding = new WrongThere { StampThere = stamp, FirstPoll = poll };
            // A clock that was set back must not stop the count until it is past the old time again.
            if (finding.Times == 0 || pollAt < finding.CountedAt || pollAt - finding.CountedAt >= CountsAfter)
            {
                finding.Times++;
                finding.CountedAt = pollAt;
            }
            return finding.Times >= PatientPolls;
        }

        internal void NoteRight(string name)
        {
            wrong.Remove(name);
        }

        internal void NotePutBack(string name)
        {
            HealCount done;
            if (!putBack.TryGetValue(name, out done))
                putBack.Add(name, done = new HealCount());
            done.Times = IsAnswer(name, done) ? done.Times + 1 : 1;
            done.Poll = poll;
            wrong.Remove(name);
        }

        private bool IsAnswer(string name, HealCount done)
        {
            WrongThere finding;
            return done.Times > 0 && (wrong.TryGetValue(name, out finding) ? finding.FirstPoll : poll) - done.Poll <= AnswerPolls;
        }

        /// <summary>Whether the file, which is wrong now, was put back as often as it may be, and never stayed.</summary>
        internal bool IsFight(string name)
        {
            HealCount done;
            return putBack.TryGetValue(name, out done) && done.Times >= MostPutBack && IsAnswer(name, done);
        }

        internal void Stop()
        {
            IsStopped = true;
        }
    }
}
