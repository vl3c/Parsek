using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek
{
    /// <summary>What is new on a board since the player last heard of it.</summary>
    internal sealed class RaceNews
    {
        /// <summary>For the screen, in the board's order: at most <see cref="RaceMessages.MostAtOnce"/>, or one for them all.</summary>
        internal readonly List<string> Messages = new List<string>();
        /// <summary>For the log: every first whose holders or date changed.</summary>
        internal readonly List<string> Changes = new List<string>();
        /// <summary>What the player knows once this is said. The very same object when nothing changed.</summary>
        internal RaceTold Told;
    }

    /// <summary>
    /// The messages when a first changes hands (design 7.13). Only a first that is or was this
    /// player's, and is or was a rival's, is worth one; the board shows the rest. After the race's end
    /// only the final board is.
    /// </summary>
    internal static class RaceMessages
    {
        internal const int MostAtOnce = 2;
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        /// <param name="told">Null: the player was never told anything here, so nothing counts as a change.</param>
        /// <param name="away">The changes came while the game was closed.</param>
        /// <param name="final">Null while the race goes on.</param>
        internal static RaceNews Since(RaceTold told, RaceBoard board, string localPlayerId, GameCalendar calendar, bool away,
            RaceFinal final = null)
        {
            var news = new RaceNews();
            var now = new RaceTold { End = told?.End };
            int me = PlaceOf(board, localPlayerId);
            foreach (BoardRow row in board.Rows)
            {
                string id = row.LadderRow.Id;
                RaceToldRow before = told?.Of(id);
                // A player whose standing cannot be read now has not lost what they held.
                if (before != null && Array.Exists(before.Holders, h => !HasStanding(board, h)))
                {
                    now.Rows[id] = before;
                    continue;
                }
                RaceToldRow after = row.Holders.Count == 0 ? null : new RaceToldRow
                {
                    UT = row.HeldUT, Holders = row.Holders.ConvertAll(p => board.Players[p].PlayerId).ToArray(),
                };
                if (IsSame(before, after))
                {
                    if (before != null)
                        now.Rows[id] = before;
                    continue;
                }
                if (after != null)
                    now.Rows[id] = after;
                if (told == null)
                    continue;
                news.Changes.Add(string.Format(Ic, "Holder changed: milestone={0} from={1} to={2} ut={3}", id, Listed(before),
                    Listed(after), after != null ? after.UT.ToString("R", Ic) : "none"));
                string text = Text(board, row, before, me, calendar);
                if (text != null)
                    news.Messages.Add(text);
            }
            if (final != null)
            {
                news.Messages.Clear();
                string end = AtTheEnd(now, final, localPlayerId);
                if (end != null)
                    news.Messages.Add(end);
            }
            news.Told = told != null && news.Changes.Count == 0 && now.End == told.End ? told : now;
            if (news.Messages.Count > MostAtOnce)
            {
                string all = news.Messages.Count.ToString(Ic) + " firsts changed hands - see the Space Race window";
                news.Messages.Clear();
                news.Messages.Add((away ? "While you were away " : "Space Race: ") + all);
            }
            return news;
        }

        /// <summary>
        /// Once, at the first run after the end that could see the rivals, however late that is. Then only when a
        /// share from before the end that came later changes who holds what or has how many points. Null when there is nothing to say.
        /// </summary>
        private static string AtTheEnd(RaceTold now, RaceFinal final, string localPlayerId)
        {
            RaceToldEnd before = now.End;
            string[] players = final.Board.Players.Select(p => p.PlayerId).ToArray();
            string[] winners = final.Winners.Select(p => players[p]).ToArray();
            string held = RaceHash.Name64(Encoding.UTF8.GetBytes(final.Board.StateText()));
            // A player whose counting standing cannot be read now has not lost what it held.
            if (before != null && (before.Held == held || before.Players.Except(players).Any()))
                return null;
            now.End = new RaceToldEnd { Winners = winners, Players = players, Held = held };
            bool mine = winners.Contains(localPlayerId);
            var names = new List<string>();
            if (mine)
                names.Add("you");
            names.AddRange(final.Winners.Where(p => players[p] != localPlayerId).Select(p => Name(final.Board, p)));
            string all = names.Count == 0 ? "nobody has points" : RaceText.Listed(names);
            if (before == null)
                return "The race is over: " + all + (names.Count == 0 ? "" : names.Count > 1 ? " are joint winners" : mine ? " win" : " wins");
            return "A late share changed the final board" + (before.Winners.SequenceEqual(winners) ? ""
                : ": " + all + (names.Count == 0 ? "" : names.Count > 1 ? " are joint winners now" : mine ? " win now" : " wins now"));
        }

        /// <summary>Null for a change that is not between this player and a rival.</summary>
        private static string Text(RaceBoard board, BoardRow row, RaceToldRow before, int me, GameCalendar calendar)
        {
            var had = new List<int>();
            if (before != null)
                had.AddRange(before.Holders.Select(id => PlaceOf(board, id)));
            bool wasMine = had.Remove(me), isMine = row.Holders.Contains(me);
            List<int> has = row.Holders.FindAll(p => p != me);
            if ((!wasMine && !isMine) || (had.Count == 0 && has.Count == 0) || row.Holders.Count == 0)
                return null;
            string first = NameOf(row.LadderRow.Id);
            RaceDate held = RaceDate.Of(row.HeldUT, calendar);
            if (!isMine)
            {
                BoardEntry mine = Rivalling(row, me);
                if (mine == null)
                    return Names(board, has) + (has.Count == 1 ? " now holds " : " now hold ") + first + ": " + RaceText.Day(held);
                RaceDate late = RaceDate.Of(mine.Reached.UT, calendar);
                return Names(board, has) + " took " + first + ": " + Of(held, late) + (has.Count == 1 ? " beats" : " beat")
                    + " your " + Of(late, held);
            }
            List<int> came = has.FindAll(p => !had.Contains(p));
            if (has.Count > 0 && (came.Count > 0 || !wasMine))
            {
                return wasMine && RaceCalendar.SameSecond(before.UT, row.HeldUT)
                    ? Names(board, came) + " matched your " + RaceText.Day(held) + " on " + first + ": you share its points"
                    : "You share " + first + " with " + Names(board, has) + ": " + RaceText.Day(held);
            }
            List<int> gone = had.FindAll(p => !has.Contains(p));
            if (gone.Count == 0)
                return null;
            if (wasMine && row.HeldUT >= Math.Floor(before.UT))
                return Names(board, gone) + (gone.Count == 1 ? " no longer shares " : " no longer share ") + first + " with you";
            // The earliest of those who held it is the one to beat.
            int beaten = gone.OrderBy(p => Rivalling(row, p)?.Reached.UT ?? double.PositiveInfinity).First();
            BoardEntry theirs = Rivalling(row, beaten);
            if (theirs == null)
                return first + " is yours now: " + RaceText.Day(held);
            RaceDate later = RaceDate.Of(theirs.Reached.UT, calendar);
            return first + " is yours: " + Of(held, later) + " beats " + Name(board, beaten) + "'s " + Of(later, held);
        }

        /// <summary>The date that competes for the first; null when "no retakes" keeps it out, since it can be the earlier one then.</summary>
        private static BoardEntry Rivalling(BoardRow row, int player)
        {
            BoardEntry counting = row.Cells[player].Counting;
            return counting != null && counting.CanBeFirst ? counting : null;
        }

        /// <summary>A date in a sentence with another one; both have the time of day when it takes that to tell them apart.</summary>
        private static string Of(RaceDate date, RaceDate other)
        {
            return date.Day == other.Day ? RaceText.DayAndTime(date) : RaceText.Day(date);
        }

        /// <summary>A first as a thing one holds: <c>Mun Landing</c>.</summary>
        internal static string NameOf(string milestoneId)
        {
            string body = RaceLadder.BodyOf(milestoneId);
            if (body == null)
                return milestoneId == "ReachedSpace" ? "First to Space" : milestoneId;
            string step = milestoneId.Substring(body.Length + 1);
            return body + " " + (step == "SurfaceEVA" ? "Surface Walk" : step == "ReturnFromOrbit" ? "Orbit Return"
                : step == "ReturnFromSurface" ? "Surface Return" : step);
        }

        private static bool IsSame(RaceToldRow before, RaceToldRow after)
        {
            return before == null || after == null ? before == after
                : RaceCalendar.SameSecond(before.UT, after.UT) && before.Holders.SequenceEqual(after.Holders);
        }

        private static int PlaceOf(RaceBoard board, string playerId)
        {
            for (int player = 0; player < board.Players.Count; player++)
            {
                if (board.Players[player].PlayerId == playerId)
                    return player;
            }
            return -1;
        }

        private static bool HasStanding(RaceBoard board, string playerId)
        {
            int player = PlaceOf(board, playerId);
            return player >= 0 && board.Players[player].Applied != null;
        }

        private static string Name(RaceBoard board, int player)
        {
            return RaceText.CleanName(board.Players[player].DisplayName);
        }

        private static string Names(RaceBoard board, List<int> players)
        {
            return RaceText.Listed(players.ConvertAll(p => Name(board, p)));
        }

        private static string Listed(RaceToldRow row)
        {
            return row != null ? string.Join(",", row.Holders) : "none";
        }
    }
}
