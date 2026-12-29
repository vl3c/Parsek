using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A player's standing by its number and the SHA-256 of its file. Number 0: the player has none.</summary>
    internal struct CountingShare
    {
        internal int Seq;
        /// <summary>Null for number 0.</summary>
        internal string Proof;
    }

    /// <summary>What a player's standing says of the last end that has passed (<c>COUNTS</c>, design 7.10).</summary>
    internal sealed class StandingCounts
    {
        internal DateTime At;
        /// <summary>The player's own standing that counts there.</summary>
        internal CountingShare Share;
    }

    /// <summary>A player chose another stage (<c>NEXT</c>, design 7.10): after this end, and until that one.</summary>
    internal sealed class StageChoice
    {
        internal DateTime From, To;
    }

    /// <summary>What a rival's choice of another stage offers this player.</summary>
    internal sealed class StageOffer
    {
        /// <summary>The rival's player id.</summary>
        internal string By;
        /// <summary>The end that the rival chose; null when it is too near by now, so this player has to choose one.</summary>
        internal DateTime? To;
    }

    /// <summary>One extension of the game (<c>STAGE</c>, design 7.10): it goes on from an end that has passed to a new one.</summary>
    internal sealed class StageRow
    {
        internal DateTime From, To, MadeAt;
        /// <summary>The player whose choice started it, being the second.</summary>
        internal string By;
        /// <summary>By player id: what counts at <see cref="From"/>. Who is not in it is not in that result.</summary>
        internal readonly SortedDictionary<string, CountingShare> Counted = new SortedDictionary<string, CountingShare>(StringComparer.Ordinal);

        /// <summary>The same with another standing of one player counting; number 0 for none.</summary>
        internal StageRow With(string playerId, CountingShare share)
        {
            var row = new StageRow { From = From, To = To, MadeAt = MadeAt, By = By };
            foreach (KeyValuePair<string, CountingShare> counted in Counted)
                row.Counted.Add(counted.Key, counted.Value);
            row.Counted.Remove(playerId);
            if (share.Seq > 0)
                row.Counted.Add(playerId, share);
            return row;
        }
    }

    /// <summary>
    /// The ends of a game (design 7.10, "Stages"): the one in its file, and one for every extension in the players'
    /// newest standings, made into one line. The same standings give the same line on every PC, in whatever order
    /// they came.
    /// </summary>
    internal sealed class RaceStages
    {
        /// <summary>A new end is at least so far ahead when it is set (owner, 2026-12-28).</summary>
        internal static readonly TimeSpan ShortestStage = TimeSpan.FromDays(7);
        /// <summary>And at most so far.</summary>
        internal static readonly TimeSpan LongestStage = TimeSpan.FromDays(184);

        /// <summary>
        /// The most extensions of a game, and the most players that count at one end. Every player copies the line into the next
        /// standing, so without a limit one made-up file grows in everybody's, until none of them can share.
        /// </summary>
        internal const int MostExtensions = 100, MostCounted = 16;

        /// <summary>The first end; null for a game without one, which has no stages.</summary>
        internal readonly DateTime? FirstEnd;
        /// <summary>The extensions that hold, each going on from the end of the one before it.</summary>
        internal readonly IReadOnlyList<StageRow> Extensions;
        /// <summary>
        /// The newest standing of every player who is waited for lists <see cref="CurrentEnd"/>, so nobody can still
        /// come with an earlier one.
        /// </summary>
        internal readonly bool IsKnownToAll;

        private RaceStages(DateTime? firstEnd, List<StageRow> extensions, bool isKnownToAll)
        {
            FirstEnd = firstEnd;
            Extensions = extensions;
            IsKnownToAll = isKnownToAll;
        }

        /// <summary>The last end of the line, passed or not. Whoever asks for the end of a game asks here.</summary>
        internal DateTime? CurrentEnd => Extensions.Count > 0 ? Extensions[Extensions.Count - 1].To : FirstEnd;

        /// <summary>Of the stage that <see cref="CurrentEnd"/> ends; the first is 1.</summary>
        internal int CurrentStage => Extensions.Count + 1;

        /// <param name="newest">Each player's newest standing, this PC's own too; null for one without any.</param>
        internal static RaceStages Of(DateTime? firstEnd, IEnumerable<Standing> newest)
        {
            var standings = new List<Standing>(newest);
            standings.RemoveAll(s => s == null);
            var from = new Dictionary<DateTime, List<StageRow>>();
            foreach (Standing standing in standings)
            {
                foreach (StageRow row in standing.Stages)
                {
                    List<StageRow> rows;
                    if (!from.TryGetValue(row.From, out rows))
                        from[row.From] = rows = new List<StageRow>();
                    rows.Add(row);
                }
            }
            var line = new List<StageRow>();
            List<StageRow> next;
            // Every extension ends after it begins, so the line does too.
            for (DateTime? end = firstEnd; line.Count < MostExtensions && end.HasValue && from.TryGetValue(end.Value, out next); end = line[line.Count - 1].To)
                line.Add(Join(next, Holding(next, from), standings));
            bool isKnown = line.Count == 0 || standings.TrueForAll(s => s.Stopped || s.Stages.Exists(r => r.To == line[line.Count - 1].To));
            return new RaceStages(firstEnd, line, isKnown);
        }

        /// <summary>Of several new ends set at one end: one that was gone on from before one that was not, then the earlier.</summary>
        private static DateTime Holding(List<StageRow> rows, Dictionary<DateTime, List<StageRow>> from)
        {
            StageRow best = null;
            foreach (StageRow row in rows)
            {
                bool isUsed = from.ContainsKey(row.To), isBestUsed = best != null && from.ContainsKey(best.To);
                if (best == null || (isUsed == isBestUsed ? row.To < best.To : isUsed))
                    best = row;
            }
            return best.To;
        }

        /// <summary>
        /// One row of all that go on from one end. What counts there for a player is what their own says; while they have none,
        /// what the others found.
        /// </summary>
        private static StageRow Join(List<StageRow> rows, DateTime to, List<Standing> standings)
        {
            StageRow maker = null;
            foreach (StageRow row in rows)
            {
                int order = maker == null ? -1 : string.CompareOrdinal(row.By, maker.By);
                if (row.To == to && (order < 0 || order == 0 && row.MadeAt < maker.MadeAt))
                    maker = row;
            }
            var joined = new StageRow { From = maker.From, To = to, By = maker.By, MadeAt = maker.MadeAt };
            foreach (StageRow row in rows)
            {
                foreach (KeyValuePair<string, CountingShare> counted in row.Counted)
                {
                    CountingShare known;
                    if (!joined.Counted.TryGetValue(counted.Key, out known) || counted.Value.Seq < known.Seq
                        || counted.Value.Seq == known.Seq && string.CompareOrdinal(counted.Value.Proof, known.Proof) < 0)
                        joined.Counted[counted.Key] = counted.Value;
                }
            }
            foreach (Standing standing in standings)
            {
                CountingShare share;
                StageRow own = standing.Stages.Find(r => r.From == joined.From);
                if (own == null)
                    continue;
                own.Counted.TryGetValue(standing.PlayerId, out share);
                joined = joined.With(standing.PlayerId, share);
            }
            if (joined.Counted.Count > MostCounted)
            {
                // Those who share come first; who never did can be made up.
                var ids = new List<string>(joined.Counted.Keys);
                var sharing = new HashSet<string>(standings.ConvertAll(s => s.PlayerId), StringComparer.Ordinal);
                List<string> kept = ids.FindAll(sharing.Contains);
                kept.AddRange(ids.FindAll(id => !sharing.Contains(id)));
                foreach (string id in kept.GetRange(MostCounted, kept.Count - MostCounted))
                    joined.Counted.Remove(id);
            }
            return joined;
        }

        /// <summary>The numbers of a player's standings that count at the ends that were gone on from.</summary>
        internal List<int> CountedOf(string playerId)
        {
            var seqs = new List<int>();
            foreach (StageRow row in Extensions)
            {
                CountingShare share;
                if (row.Counted.TryGetValue(playerId, out share))
                    seqs.Add(share.Seq);
            }
            return seqs;
        }

        /// <summary>
        /// Every standing of a player with a higher number than this is kept (design 6.3): an earlier end can still be
        /// heard of, and any of them can be the last before it. Null when none can.
        /// </summary>
        internal int? KeptAfter(string playerId)
        {
            if (IsKnownToAll)
                return null;
            CountingShare share;
            return Extensions[Extensions.Count - 1].Counted.TryGetValue(playerId, out share) ? share.Seq : 0;
        }

        /// <summary>
        /// The players without whom the result at <see cref="CurrentEnd"/> can still change, by id: those who have not synced since. At a
        /// later end only of those who chose its stage or synced while it ran, or one who left long ago would be waited for at every end.
        /// Who said that they stopped is one only when they named what counts for them, and it is not here yet; who never shared
        /// anything is not.
        /// </summary>
        internal List<string> WaitsFor(IEnumerable<RacePlayerRecord> players)
        {
            var missing = new List<string>();
            foreach (RacePlayerRecord player in players)
            {
                StandingCounts counts = CountsOf(player);
                bool wasHere = Extensions.Count == 0 || player.Applied != null && (player.Applied.Stages.Exists(r => r.From == Extensions[Extensions.Count - 1].From)
                    || player.Applied.Next?.From == Extensions[Extensions.Count - 1].From);
                if (player.HasNewerShare || player.Applied != null && (counts != null ? !IsHere(player, counts.Share) : !player.Applied.Stopped && wasHere))
                    missing.Add(player.PlayerId);
            }
            return missing;
        }

        /// <summary>The player's newest standing says what counts at <see cref="CurrentEnd"/>; so does one who never shared anything.</summary>
        internal bool HasSaid(RacePlayerRecord player)
        {
            return player.Applied == null || CountsOf(player) != null;
        }

        /// <summary>What the player's newest standing says of <see cref="CurrentEnd"/>; null when nothing.</summary>
        private StandingCounts CountsOf(RacePlayerRecord player)
        {
            StandingCounts counts = player.Applied?.Counts;
            return counts != null && counts.At == CurrentEnd ? counts : null;
        }

        /// <summary>Whether the very standing is here.</summary>
        internal static bool IsHere(RacePlayerRecord player, CountingShare share)
        {
            return share.Seq == 0 || player.ProofOf?.Invoke(share.Seq) == share.Proof && player.StandingOf(share.Seq) != null;
        }

        /// <summary>
        /// What the rivals' choices of another stage offer: the earliest end of theirs that is still far enough away. Null when none
        /// of them chose one.
        /// </summary>
        internal StageOffer OfferTo(string playerId, IEnumerable<RacePlayerRecord> players, DateTime now)
        {
            StageOffer best = null;
            foreach (RacePlayerRecord player in players)
            {
                StageChoice choice = player.PlayerId == playerId || player.Applied == null || player.Applied.Stopped ? null : player.Applied.Next;
                if (choice == null || choice.From != CurrentEnd)
                    continue;
                DateTime? to = IsFarEnough(choice.To, now) ? choice.To : (DateTime?)null;
                if (best == null || to.HasValue && !(best.To <= to))
                    best = new StageOffer { By = player.PlayerId, To = to };
            }
            return best;
        }

        /// <summary>
        /// The extension from <see cref="CurrentEnd"/> that a player makes now. Of who has not synced since, what is here counts.
        /// </summary>
        internal StageRow Extend(IEnumerable<RacePlayerRecord> players, DateTime to, string by, DateTime now)
        {
            // Whole seconds, as the file has them.
            var row = new StageRow { From = CurrentEnd.Value, To = to, By = by, MadeAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)) };
            foreach (RacePlayerRecord player in players)
            {
                CountingShare share = CountsOf(player)?.Share ?? new CountingShare { Seq = player.BeforeEnd?.Seq ?? 0 };
                if (share.Seq > 0)
                    row.Counted[player.PlayerId] = new CountingShare { Seq = share.Seq, Proof = share.Proof ?? player.ProofOf(share.Seq) };
            }
            return row;
        }

        internal static bool IsFarEnough(DateTime to, DateTime now)
        {
            return to - now >= ShortestStage;
        }

        internal static bool IsStageLength(DateTime to, DateTime now)
        {
            return IsFarEnough(to, now) && to - now <= LongestStage;
        }
    }
}
