using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The board at the race's end (design 7.10): for each player the last standing stamped before it, by the
    /// share number. It is worked out from the files, so everybody who has them sees the same one, and it
    /// can still change when such a file arrives late.
    /// </summary>
    internal sealed class RaceFinal
    {
        /// <summary>How long after the end a standing from before it may still take to get here without a word about it.</summary>
        internal static readonly TimeSpan ArrivedLateGrace = TimeSpan.FromHours(1);

        /// <summary>Without the players who have no standing from before the end.</summary>
        internal readonly RaceBoard Board;
        /// <summary>Places in <see cref="RaceBoard.Players"/>: everybody with the most points, more than one when level; empty when nobody has any.</summary>
        internal readonly List<int> Winners = new List<int>();

        private RaceFinal(RaceBoard board)
        {
            Board = board;
            RacePoints most = default(RacePoints);
            foreach (RacePoints score in board.Scores)
            {
                if (score.CompareTo(most) > 0)
                    most = score;
            }
            for (int player = 0; player < board.Scores.Length; player++)
            {
                if (most.CompareTo(default(RacePoints)) > 0 && board.Scores[player].CompareTo(most) == 0)
                    Winners.Add(player);
            }
        }

        /// <summary>Null while the race goes on, when it has no end, and for a ladder this build does not have.</summary>
        internal static RaceFinal Compute(RaceManifest race, IReadOnlyList<RacePlayerRecord> players, ICollection<string> knownBodies, DateTime now)
        {
            if (!KeepRule.IsAfterEnd(now, race.EndRealTime))
                return null;
            var counting = new List<RacePlayerRecord>();
            foreach (RacePlayerRecord player in players)
            {
                if (player.BeforeEnd != null)
                    counting.Add(player.AtTheEnd());
            }
            RaceBoard board = RaceBoard.Compute(race, counting, knownBodies);
            if (board == null)
                return null;
            NoteShares(board, race.EndRealTime);
            return new RaceFinal(board);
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
            return "winners=" + (Winners.Count > 0 ? string.Join(",", Winners.ConvertAll(p => Board.Players[p].PlayerId)) : "none")
                + " cutoffs=" + string.Join(",", counting);
        }
    }
}
