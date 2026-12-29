using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The board at an end of the game (design 7.10). At the last one it has for each player the last standing stamped
    /// before it, by the share number, and can still change when such a file arrives late. At one that the game went on from
    /// it has what the extension names, for good. It is worked out from the files, so everybody who has them sees the
    /// same one.
    /// </summary>
    internal sealed class RaceFinal
    {
        /// <summary>How long after the end a standing from before it may still take to get here without a word about it.</summary>
        internal static readonly TimeSpan ArrivedLateGrace = TimeSpan.FromHours(1);

        /// <summary>Without the players who have no standing that counts there.</summary>
        internal readonly RaceBoard Board;
        /// <summary>What each of <see cref="RaceBoard.Players"/> gained since the end before this one; the first stage is all of <see cref="RaceBoard.Scores"/>.</summary>
        internal readonly RacePoints[] Gained;
        /// <summary>Places in <see cref="RaceBoard.Players"/>: everybody who gained the most, more than one when level; empty when nobody has any.</summary>
        internal readonly List<int> Winners;
        /// <summary>The same by the points of the whole game.</summary>
        internal readonly List<int> Leaders;
        internal readonly DateTime End;
        /// <summary>Which stage it ends; the first is 1.</summary>
        internal readonly int Stage;
        /// <summary>Of the players who count here or at an end before it, those whose standing did not arrive: their points are not known yet.</summary>
        internal readonly SortedSet<string> Missing = new SortedSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// The players without whom it can still change (<see cref="RaceStages.WaitsFor"/>). Empty once everybody has synced, and at an end that the
        /// game went on from: then the winners are declared.
        /// </summary>
        internal readonly List<string> WaitsFor = new List<string>();

        /// <summary>
        /// The winners are declared. At the last end not while a standing that counted at an end before it is still on its way: what its player gained
        /// since is not known then.
        /// </summary>
        internal bool IsSettled => WaitsFor.Count == 0 && (isGoneOnFrom || Missing.Count == 0);
        private bool isGoneOnFrom;

        private RaceFinal(RaceBoard board, DateTime end, int stage, RaceFinal before)
        {
            Board = board;
            End = end;
            Stage = stage;
            Gained = GainedSince(before, board);
            Winners = Most(Gained);
            Leaders = Most(board.Scores);
        }

        /// <summary>
        /// What each player of <paramref name="now"/> gained since that end, a milestone at a time: a place that a rival
        /// took over costs nothing. Who was not there began at 0.
        /// </summary>
        /// <param name="before">Null: since the beginning.</param>
        internal static RacePoints[] GainedSince(RaceFinal before, RaceBoard now)
        {
            var gained = new RacePoints[now.Players.Count];
            for (int player = 0; player < gained.Length; player++)
            {
                int then = before != null ? before.PlaceOf(now.Players[player].PlayerId) : -1;
                for (int row = 0; row < now.Rows.Length; row++)
                {
                    RacePoints had = then < 0 ? default(RacePoints) : before.Board.Rows[row].Cells[then].Points, has = now.Rows[row].Cells[player].Points;
                    if (has.CompareTo(had) > 0)
                        gained[player] += has - had;
                }
            }
            return gained;
        }

        private int PlaceOf(string playerId)
        {
            for (int player = 0; player < Board.Players.Count; player++)
            {
                if (Board.Players[player].PlayerId == playerId)
                    return player;
            }
            return -1;
        }

        /// <summary>The places of everybody who has the most; empty when nobody has any.</summary>
        internal static List<int> Most(RacePoints[] points)
        {
            RacePoints most = default(RacePoints);
            foreach (RacePoints some in points)
            {
                if (some.CompareTo(most) > 0)
                    most = some;
            }
            var having = new List<int>();
            for (int player = 0; player < points.Length; player++)
            {
                if (!most.IsNone && points[player].CompareTo(most) == 0)
                    having.Add(player);
            }
            return having;
        }

        /// <summary>
        /// One for every end that has passed, the first one first. Empty while the first stage runs, without an end, and for
        /// a ladder this build does not have.
        /// </summary>
        internal static List<RaceFinal> ComputeAll(RaceManifest race, RaceStages stages, IReadOnlyList<RacePlayerRecord> players,
            ICollection<string> knownBodies, DateTime now)
        {
            var finals = new List<RaceFinal>();
            RaceFinal before = null;
            foreach (StageRow row in stages.Extensions)
            {
                var missing = new List<string>();
                var counting = new List<RacePlayerRecord>();
                foreach (KeyValuePair<string, CountingShare> counted in row.Counted)
                {
                    RacePlayerRecord player = Of(players, counted.Key);
                    if (player != null && RaceStages.IsHere(player, counted.Value))
                        counting.Add(player.At(player.StandingOf(counted.Value.Seq)));
                    else
                        missing.Add(counted.Key);
                }
                RaceBoard board = RaceBoard.Compute(race, counting, knownBodies);
                if (board == null)
                    return finals;
                var final = new RaceFinal(board, row.From, finals.Count + 1, before) { isGoneOnFrom = true };
                final.Missing.UnionWith(missing);
                if (before != null)
                    final.Missing.UnionWith(before.Missing);
                finals.Add(before = final);
            }
            RaceFinal last = AtLastEnd(race, stages, players, knownBodies, now, before);
            if (last != null)
                finals.Add(last);
            return finals;
        }

        private static RacePlayerRecord Of(IReadOnlyList<RacePlayerRecord> players, string playerId)
        {
            foreach (RacePlayerRecord player in players)
            {
                if (player.PlayerId == playerId)
                    return player;
            }
            return null;
        }

        /// <summary>Null while the last stage runs.</summary>
        private static RaceFinal AtLastEnd(RaceManifest race, RaceStages stages, IReadOnlyList<RacePlayerRecord> players,
            ICollection<string> knownBodies, DateTime now, RaceFinal before)
        {
            DateTime? end = stages.CurrentEnd;
            if (!KeepRule.IsAfterEnd(now, end))
                return null;
            var counting = new List<RacePlayerRecord>();
            foreach (RacePlayerRecord player in players)
            {
                if (player.BeforeEnd != null)
                    counting.Add(player.At(player.BeforeEnd));
            }
            RaceBoard board = RaceBoard.Compute(race, counting, knownBodies);
            if (board == null)
                return null;
            NoteShares(board, end);
            var final = new RaceFinal(board, end.Value, stages.CurrentStage, before);
            final.WaitsFor.AddRange(stages.WaitsFor(players));
            if (before != null)
                final.Missing.UnionWith(before.Missing);
            return final;
        }

        /// <summary>
        /// After the race's end, marks the dates of a board that were first shared after the player's counting
        /// standing, and of the others those that this PC saw late. The first goes by the share numbers: a clock that was
        /// wrong on one evening must not put the mark on a date that counts.
        /// </summary>
        internal static void NoteShares(RaceBoard board, DateTime? end)
        {
            foreach (BoardRow row in board.Rows)
            {
                for (int i = 0; i < row.Cells.Length; i++)
                {
                    RacePlayerRecord player = board.Players[i];
                    foreach (BoardEntry entry in row.Cells[i].Entries)
                    {
                        if (entry.Reached.Since > (player.BeforeEnd?.Seq ?? 0))
                            entry.Marks |= ClaimStatus.AfterTheEnd;
                        else if (player.SeenFrom?.Invoke(entry.Reached.Since) > end + ArrivedLateGrace)
                            entry.Marks |= ClaimStatus.ArrivedLate;
                    }
                }
            }
        }

        /// <summary>The winners, and the number of the standing that counts for each player.</summary>
        internal string Describe()
        {
            var counting = new List<string>();
            foreach (RacePlayerRecord player in Board.Players)
                counting.Add(player.PlayerId + ":" + player.Applied.Seq.ToString(CultureInfo.InvariantCulture));
            string text = "winners=" + Ids(Winners) + " cutoffs=" + string.Join(",", counting);
            if (Stage > 1)
                text = "stage=" + Stage.ToString(CultureInfo.InvariantCulture) + " " + text + " gained="
                    + string.Join(",", Array.ConvertAll(Gained, p => p.ToDisplay())) + " leaders=" + Ids(Leaders);
            return Missing.Count == 0 ? text : text + " missing=" + string.Join(",", Missing);
        }

        private string Ids(List<int> places)
        {
            return places.Count > 0 ? string.Join(",", places.ConvertAll(p => Board.Players[p].PlayerId)) : "none";
        }
    }
}
