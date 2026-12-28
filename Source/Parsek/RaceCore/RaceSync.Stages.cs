using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // The ends of the game in what this player shares (design 7.10, "Stages"): which own standing counts at the last one, the
    // extensions, and that the player stopped.
    internal static partial class RaceSync
    {
        /// <summary>The note of the first standing after an end that has nothing else new in it.</summary>
        internal const string NoteAfterEnd = "after-the-end";

        /// <summary>A new end is at least so far ahead when it is set (owner, 2026-12-28).</summary>
        internal static readonly TimeSpan ShortestStage = TimeSpan.FromDays(7);
        /// <summary>And at most so far.</summary>
        internal static readonly TimeSpan LongestStage = TimeSpan.FromDays(184);

        /// <summary>The end that counts now, by what was read of the standings; null when there is none.</summary>
        private static DateTime? EndOf(SyncInputs inputs)
        {
            return RaceEndNotices.CurrentEnd(inputs.Race, inputs.Memory.Rivals.Stages);
        }

        private static void AddStages(SyncPorts ports, SyncInputs inputs, Standing next, DateTime now)
        {
            SyncMemory memory = inputs.Memory;
            RaceStages stages = memory.Rivals.StagesNow(ports, PlayerOf(inputs));
            next.Stopped = memory.Stopping;
            next.Stages.AddRange(stages.Extensions);
            // Another player's came in the meantime, and the game goes on already.
            if (memory.Extension != null && memory.Extension.From != stages.CurrentEnd)
                memory.Extension = null;
            if (memory.Extension != null)
                next.Stages.Add(memory.Extension);
            else if (CountsNow(stages, next.ExportedRealTime, now))
                next.Counts = new StandingCounts { At = stages.CurrentEnd.Value, Share = OwnShareAt(inputs, stages.CurrentEnd) };
        }

        /// <summary>
        /// Whether a standing with this stamp says what counts at the end. One from before the end counts there itself,
        /// and a clock that reads a time before the end promises nothing.
        /// </summary>
        private static bool CountsNow(RaceStages stages, DateTime stamp, DateTime now)
        {
            return KeepRule.IsAfterEnd(now, stages.CurrentEnd) && KeepRule.IsAfterEnd(stamp, stages.CurrentEnd);
        }

        /// <summary>
        /// The own standing that counts at <paramref name="end"/>, also when it is still on its way to the shared folder. Not
        /// one that was passed over: a later one is out, and this one will never be.
        /// </summary>
        private static CountingShare OwnShareAt(SyncInputs inputs, DateTime? end)
        {
            var goes = new HashSet<int>(NotOutYet(inputs));
            int seq = KeepRule.LastBeforeEnd(inputs.Mirror.Stamps.Where(s => goes.Contains(s.Key) || IsShared(inputs, s.Key)), end);
            return new CountingShare { Seq = seq, Proof = seq != 0 ? inputs.Mirror.Standings[seq] : null };
        }

        internal static bool IsShared(SyncInputs inputs, int seq)
        {
            string name = RaceFileNames.Standing(seq);
            return inputs.Memory.Files.IsCopiedOut(name) || inputs.Memory.Shared != null && inputs.Memory.Shared.Names.Contains(name);
        }

        /// <summary>
        /// The standing just written is stamped before an end that has passed, because what is new in it was seen before.
        /// Another one has to say that it counts.
        /// </summary>
        private static bool NeedsAnother(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            Standing latest = inputs.Mirror.Latest;
            DateTime? end = EndOf(inputs);
            return result.Outcome == SyncOutcome.Exported && latest.Counts == null && !KeepRule.IsAfterEnd(latest.ExportedRealTime, end)
                && KeepRule.IsAfterEnd(ports.Clock.UtcNow, end);
        }

        /// <summary>
        /// Goes on from the end that has passed, for everybody: it is in the next standing. False when that is not possible, or
        /// <paramref name="to"/> is too near or too far.
        /// </summary>
        internal static bool Extend(SyncInputs inputs, DateTime to, DateTime now)
        {
            SyncMemory memory = inputs.Memory;
            if (!memory.CanExtend || !IsStageLength(to, now))
                return false;
            memory.Extension = memory.Rivals.Stages.Extend(memory.Board.Players, to, inputs.PlayerId, now);
            memory.CanExtend = false;
            ParsekLog.Info("RaceSync", "stage set: from=" + RaceTimestamp.Format(memory.Extension.From) + " to=" + RaceTimestamp.Format(to)
                + " counted=" + string.Join(",", memory.Extension.Counted.Select(c => c.Key + ":" + c.Value.Seq)));
            return true;
        }

        internal static bool IsStageLength(DateTime to, DateTime now)
        {
            return to - now >= ShortestStage && to - now <= LongestStage;
        }

        /// <summary>Changes the numbers in what a standing says of ends, as <see cref="Renumber"/> gave its player's others new ones.</summary>
        private static void RenumberStages(Standing standing, Dictionary<int, int> numbers, Dictionary<int, string> proofs)
        {
            int to;
            if (standing.Counts != null && numbers.TryGetValue(standing.Counts.Share.Seq, out to))
                standing.Counts.Share = new CountingShare { Seq = to, Proof = proofs[to] };
            foreach (StageRow row in standing.Stages)
            {
                CountingShare share;
                if (row.Counted.TryGetValue(standing.PlayerId, out share) && numbers.TryGetValue(share.Seq, out to))
                    row.Counted[standing.PlayerId] = new CountingShare { Seq = to, Proof = proofs[to] };
            }
        }
    }
}
