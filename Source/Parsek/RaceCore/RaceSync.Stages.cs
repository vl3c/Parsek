using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // The ends of the game in what this player shares (design 7.10, "Stages"): which own standing counts at the last one, the
    // extensions, that the player chose another stage, and that the player stopped.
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
            foreach (StageRow row in stages.Extensions)
                next.Stages.Add(WithOwn(inputs, row));
            // Another player's came in the meantime, and the game goes on already.
            if (memory.Extension != null && memory.Extension.From != stages.CurrentEnd)
                memory.Extension = null;
            if (memory.Extension != null)
                next.Stages.Add(memory.Extension);
            else if (CountsNow(stages, next.ExportedRealTime, now))
            {
                next.Counts = new StandingCounts { At = stages.CurrentEnd.Value, Share = OwnShareAt(inputs, stages.CurrentEnd) };
                next.Next = OwnChoice(inputs, stages);
            }
        }

        /// <summary>
        /// The first standing that has an extension says what counts for its own player at the end before it: a share from before
        /// the end that went out after the stage started changes the result (owner, 2026-12-28). From then on that holds, whatever a clock says.
        /// </summary>
        private static StageRow WithOwn(SyncInputs inputs, StageRow row)
        {
            Standing latest = inputs.Mirror.Latest;
            if (latest != null && latest.Stages.Exists(r => r.From == row.From))
                return row;
            CountingShare known, share = latest?.Counts != null && latest.Counts.At == row.From ? latest.Counts.Share : OwnShareAt(inputs, row.From);
            row.Counted.TryGetValue(inputs.PlayerId, out known);
            if (share.Seq <= known.Seq)
                return row;
            ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture, "finished stage corrected: end={0} own={1} was={2}",
                RaceTimestamp.Format(row.From), share.Seq, known.Seq));
            return row.With(inputs.PlayerId, share);
        }

        /// <summary>
        /// The player chose another stage after the last end, now or in an earlier visit of the save; null when not, once it has
        /// started, and while the player stops.
        /// </summary>
        internal static StageChoice OwnChoice(SyncInputs inputs, RaceStages stages)
        {
            StageChoice choice = inputs.Memory.ChoiceMade ? inputs.Memory.Choice : inputs.Mirror.Latest?.Next;
            return choice != null && choice.From == stages?.CurrentEnd && !inputs.Memory.Stopping ? choice : null;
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
        /// The player chooses another stage until <paramref name="to"/>, which the next standing says, or takes that back (null). It
        /// starts at once when a rival chose one too. False when that is not possible now, or the end is too near or too far.
        /// </summary>
        internal static bool Choose(SyncInputs inputs, DateTime? to, DateTime now)
        {
            SyncMemory memory = inputs.Memory;
            if (!memory.CanChoose || to.HasValue && !IsStageLength(to.Value, now))
                return false;
            DateTime from = memory.Rivals.Stages.CurrentEnd.Value;
            memory.ChoiceMade = true;
            memory.Choice = to.HasValue ? new StageChoice { From = from, To = to.Value } : null;
            ParsekLog.Info("RaceSync", "stage chosen: from=" + RaceTimestamp.Format(from) + " to=" + (to.HasValue ? RaceTimestamp.Format(to.Value) : "<none>"));
            StartStage(inputs, memory.Rivals.Stages, memory.Board.Players, now);
            return true;
        }

        /// <summary>
        /// Goes on from the end that has passed, for everybody, once this player and a rival chose that: it is in the next
        /// standing. Of their ends the earliest that is still far enough away holds; with none somebody has to choose anew.
        /// </summary>
        private static void StartStage(SyncInputs inputs, RaceStages stages, IReadOnlyList<RacePlayerRecord> players, DateTime now)
        {
            SyncMemory memory = inputs.Memory;
            StageChoice own = OwnChoice(inputs, stages);
            StageOffer offer = own != null && memory.Extension == null ? stages.OfferTo(inputs.PlayerId, players, now) : null;
            if (offer == null)
                return;
            DateTime? to = IsFarEnough(own.To, now) && !(offer.To < own.To) ? own.To : offer.To;
            if (to == null)
                return;
            memory.Extension = stages.Extend(players, to.Value, inputs.PlayerId, now);
            memory.CanChoose = false;
            ParsekLog.Info("RaceSync", "stage set: from=" + RaceTimestamp.Format(memory.Extension.From) + " to=" + RaceTimestamp.Format(to.Value)
                + " with=" + offer.By + " counted=" + string.Join(",", memory.Extension.Counted.Select(c => c.Key + ":" + c.Value.Seq)));
        }

        internal static bool IsFarEnough(DateTime to, DateTime now)
        {
            return to - now >= ShortestStage;
        }

        internal static bool IsStageLength(DateTime to, DateTime now)
        {
            return IsFarEnough(to, now) && to - now <= LongestStage;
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
