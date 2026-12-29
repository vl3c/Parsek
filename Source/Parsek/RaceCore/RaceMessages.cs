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
        /// <summary>For the screen: at most <see cref="RaceMessages.MostAtOnce"/> in the board's order, or one for each player.</summary>
        internal readonly List<RaceMessage> Messages = new List<RaceMessage>();
        /// <summary>For the log: every first whose holders or date changed.</summary>
        internal readonly List<string> Changes = new List<string>();
        /// <summary>For the log: every milestone that another player reached for the first time.</summary>
        internal readonly List<string> Reached = new List<string>();
        /// <summary>What the player knows once this is said. The very same object when nothing changed.</summary>
        internal RaceTold Told;
    }

    /// <summary>
    /// The messages about what the others did (design 7.8): one when a player reaches a milestone for the first
    /// time, whatever their place in it, and one when a first that is or was this player's goes to or comes from a
    /// rival. A date that does both is told once, as the second. The board shows the rest. After an end only the
    /// board there is worth a message, until the game goes on: then what was reached since is told.
    /// </summary>
    internal static class RaceMessages
    {
        internal const int MostAtOnce = 2;
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        /// <param name="told">Null: the player was never told anything here, so nothing counts as a change.</param>
        /// <param name="away">The changes came while the game was closed.</param>
        /// <param name="final">Null while a stage runs.</param>
        /// <param name="ends">Null for a game without them.</param>
        internal static RaceNews Since(RaceTold told, RaceBoard board, string localPlayerId, GameCalendar calendar, bool away,
            RaceFinal final = null, StageNews ends = null)
        {
            var news = new RaceNews();
            var said = new List<Item>();
            var now = new RaceTold { End = told?.End, GoesOnTo = told?.GoesOnTo, Offered = told?.Offered, Reached = RaceTold.CopyOf(told?.Reached) };
            foreach (KeyValuePair<string, string> won in told?.Won ?? now.Won)
                now.Won[won.Key] = won.Value;
            bool isGoingOn = GoesOn(news, told, now, localPlayerId, ends);
            if (final != null && told != null && told.Reached != null)
            {
                foreach (KeyValuePair<string, RaceToldRow> row in told.Rows)
                    now.Rows[row.Key] = row.Value;
                Finish(news, now, board, final, localPlayerId, ends?.Offered);
                news.Told = now.End == told.End && now.Offered == told.Offered && !isGoingOn ? told : now;
                return news;
            }
            // A note of an older build does not say what the others had reached, so what they have now is no news.
            bool knowsReached = told?.Reached != null, isNoted = knowsReached;
            int me = PlaceOf(board, localPlayerId);
            foreach (BoardRow row in board.Rows)
            {
                string id = row.LadderRow.Id;
                RaceToldRow before = told?.Of(id);
                // A player whose standing cannot be read now has not lost what they held.
                bool waits = before != null && Array.Exists(before.Holders, h => !HasStanding(board, h));
                // Without them nobody's place in the row is right either.
                List<int> came = waits && knowsReached ? new List<int>() : Enumerable.Range(0, row.Cells.Length)
                    .Where(p => p != me && row.Cells[p].PlaceTaken > 0 && now.NoteReached(board.Players[p].PlayerId, id)).ToList();
                isNoted &= came.Count == 0;
                if (waits)
                {
                    now.Rows[id] = before;
                    continue;
                }
                Item change = Change(news, told, now, board, row, me, calendar);
                if (change != null)
                    said.Add(change);
                if (!knowsReached)
                    continue;
                foreach (int player in came)
                {
                    BoardCell cell = row.Cells[player];
                    news.Reached.Add(string.Format(Ic, "First reached: milestone={0} player={1} ut={2} place={3}", id,
                        board.Players[player].PlayerId, cell.Counting.Reached.UT.ToString("R", Ic), cell.PlaceTaken));
                    // Every text about a change names all of the row's holders who are new in it.
                    if (change == null || !row.Holders.Contains(player))
                        said.Add(new Item { By = player, Text = FirstDate(board, row, player, calendar) });
                }
            }
            if (final == null)
                Gather(news, said, board, away);
            else
                Finish(news, now, board, final, localPlayerId, ends?.Offered);
            news.Told = isNoted && news.Changes.Count == 0 && now.End == told.End && now.Offered == told.Offered && !isGoingOn ? told : now;
            return news;
        }

        /// <summary>What a run knows of the ends of the game.</summary>
        internal sealed class StageNews
        {
            internal RaceStages Stages;
            /// <summary><see cref="SyncResult.Finals"/>; empty until this player's own share says what counts for them at the ends that are over.</summary>
            internal List<RaceFinal> Finals = new List<RaceFinal>();
            /// <summary><see cref="RaceStages.OfferTo"/>; null while a stage runs, or when the player chose the same.</summary>
            internal StageOffer Offered;
        }

        /// <summary>
        /// Says that the next stage has started and who won the one before it, and later when a late share gives a finished stage
        /// another winner; each once. True when the player did not know one of them.
        /// </summary>
        private static bool GoesOn(RaceNews news, RaceTold told, RaceTold now, string localPlayerId, StageNews ends)
        {
            if (ends?.Stages == null || ends.Stages.Extensions.Count == 0)
                return false;
            string to = RaceTimestamp.Format(ends.Stages.CurrentEnd.Value);
            bool isStart = now.GoesOnTo != to, isNew = isStart;
            now.GoesOnTo = to;
            List<string> said = new List<string>(), changed = new List<string>();
            foreach (RaceFinal final in ends.Finals)
            {
                // Without a share that counts there the result is not known yet.
                if (final.Stage > ends.Stages.Extensions.Count || final.Missing.Count > 0)
                    continue;
                string at = RaceTimestamp.Format(final.End), won = string.Join(",", final.Winners.ConvertAll(p => final.Board.Players[p].PlayerId)), before;
                bool isKnown = now.Won.TryGetValue(at, out before);
                if (isKnown && before == won)
                    continue;
                isNew = true;
                now.Won[at] = won;
                string stage = "stage " + final.Stage.ToString(Ic);
                bool mine;
                List<string> names = NamesOf(final, localPlayerId, out mine);
                if (isKnown)
                    changed.Add(stage + ": " + (names.Count == 0 ? "nobody wins it now"
                        : RaceText.Listed(names) + (names.Count > 1 ? " are its joint winners now" : mine ? " win it now" : " wins it now")));
                else if (told?.End == null || told.End.At != at || !told.End.IsSettled || string.Join(",", told.End.Winners) != won)
                    said.Add((names.Count == 0 ? "Nobody" : mine ? "Y" + RaceText.Listed(names).Substring(1) : RaceText.Listed(names)) + " won " + stage);
            }
            // Who just joined did not see any of it.
            if (told == null)
                return isNew;
            if (isStart)
                news.Messages.Add("The next stage has started and ends on " + RaceSetupText.LocalTime(ends.Stages.CurrentEnd.Value));
            foreach (string line in said)
                news.Messages.Add(line);
            // One date can move the points of a stage after it too.
            if (changed.Count > 0)
                news.Messages.Add("A late share changed " + string.Join("; ", changed));
            return isNew;
        }

        private static void Finish(RaceNews news, RaceTold now, RaceBoard board, RaceFinal final, string localPlayerId, StageOffer offer)
        {
            RaceToldEnd before = now.End;
            string end = AtTheEnd(now, final, localPlayerId);
            bool isFirst = before == null || before.At != now.End.At;
            if (end != null)
                news.Messages.Add(new RaceMessage(end) { IsResult = isFirst });
            if (offer == null)
                return;
            string from = now.End.At + " " + offer.By + " ", said = from + (offer.To.HasValue ? RaceTimestamp.Format(offer.To.Value) : "");
            // One whose date came too near since is no news.
            if (now.Offered == said || !offer.To.HasValue && now.Offered != null && now.Offered.StartsWith(from, StringComparison.Ordinal))
                return;
            now.Offered = said;
            int by = PlaceOf(board, offer.By);
            RaceMessage wants = InColor(board, by, (by < 0 ? "A rival" : Name(board, by)) + " wants to play another stage"
                + (offer.To.HasValue ? ", until " + RaceSetupText.LocalTime(offer.To.Value) : "") + ". To join in: What next... in the Space Race window");
            wants.IsResult = isFirst;
            news.Messages.Add(wants);
        }

        /// <summary>One thing to tell.</summary>
        private sealed class Item
        {
            /// <summary>Who did it: a place in <see cref="RaceBoard.Players"/>; -1 for this player, or for several together.</summary>
            internal int By = -1;
            /// <summary>It was this player's before.</summary>
            internal bool IsTaken;
            /// <summary>It is this player's alone now.</summary>
            internal bool IsWon;
            internal string Text;
        }

        /// <summary>Notes who holds the row now, and returns what to say of it; null for nothing.</summary>
        private static Item Change(RaceNews news, RaceTold told, RaceTold now, RaceBoard board, BoardRow row, int me, GameCalendar calendar)
        {
            string id = row.LadderRow.Id;
            RaceToldRow before = told?.Of(id);
            RaceToldRow after = row.Holders.Count == 0 ? null : new RaceToldRow
            {
                UT = row.HeldUT, Holders = row.Holders.ConvertAll(p => board.Players[p].PlayerId).ToArray(),
            };
            bool isSame = IsSame(before, after);
            if (after != null)
                now.Rows[id] = isSame ? before : after;
            if (isSame || told == null)
                return null;
            news.Changes.Add(string.Format(Ic, "Holder changed: milestone={0} from={1} to={2} ut={3}", id, Listed(before),
                Listed(after), after != null ? after.UT.ToString("R", Ic) : "none"));
            var item = new Item();
            item.Text = Text(board, row, before, me, calendar, item);
            return item.Text != null ? item : null;
        }

        /// <summary><c>Ana: Mun landing, day 31 (2nd)</c>.</summary>
        private static string FirstDate(RaceBoard board, BoardRow row, int player, GameCalendar calendar)
        {
            string id = row.LadderRow.Id;
            return Name(board, player) + ": " + MilestoneWords.InSentence(id) + ", "
                + RaceText.Day(RaceDate.Of(row.Cells[player].Counting.Reached.UT, calendar)) + " (" + RaceText.PlaceName(row.Cells[player].PlaceTaken) + ")";
        }

        /// <summary>A few are said as they are. Of more, each player's become one with their number.</summary>
        private static void Gather(RaceNews news, List<Item> said, RaceBoard board, bool away)
        {
            if (said.Count <= MostAtOnce)
            {
                foreach (Item item in said)
                    news.Messages.Add(InColor(board, item.By, item.Text));
                return;
            }
            foreach (IGrouping<int, Item> of in said.GroupBy(i => i.By).OrderBy(g => g.Key < 0).ThenBy(g => g.Key))
            {
                int count = of.Count(), taken = of.Count(i => i.IsTaken);
                string number = count.ToString(Ic);
                news.Messages.Add(InColor(board, of.Key, count == 1 ? of.First().Text
                    : of.Key < 0 ? (away ? "While you were away " : "Space Race: ") + number
                        + (of.All(i => i.IsWon) ? " firsts became yours" : " firsts changed hands") + " - see the Space Race window"
                    : Name(board, of.Key) + ": " + number + " milestones" + (away ? " while you were away" : "")
                        + (taken == 0 ? "" : taken == count ? ", all taken from you" : ", " + taken.ToString(Ic) + " taken from you")));
            }
        }

        private static RaceMessage InColor(RaceBoard board, int player, string text)
        {
            return new RaceMessage(text, player < 0 ? -1 : board.Players[player].Look);
        }

        /// <summary>
        /// Once, at the first run after the end that could see the rivals, however late that is. Then when everybody has synced, and when a
        /// share from before the end that came later changes who holds what or has how many points. Null when there is nothing to say.
        /// </summary>
        private static string AtTheEnd(RaceTold now, RaceFinal final, string localPlayerId)
        {
            string at = RaceTimestamp.Format(final.End);
            RaceToldEnd before = now.End != null && now.End.At == at ? now.End : null;
            string[] players = final.Board.Players.Select(p => p.PlayerId).ToArray();
            string[] winners = final.Winners.Select(p => players[p]).ToArray();
            string held = RaceHash.Name64(Encoding.UTF8.GetBytes(final.Board.StateText()));
            bool isSettled = final.IsSettled || before != null && before.IsSettled;
            // A player whose counting standing cannot be read now has not lost what it held. A standing that counted at an end before this one
            // changes who gained the most and not who holds what.
            if (before != null && (before.Held == held && before.IsSettled == isSettled && before.Winners.SequenceEqual(winners)
                || final.Missing.Count > 0 || before.Players.Except(players).Any()))
                return null;
            now.End = new RaceToldEnd { At = at, Winners = winners, Players = players, Held = held, IsSettled = isSettled };
            bool mine;
            List<string> names = NamesOf(final, localPlayerId, out mine);
            string soFar = isSettled ? "" : "so far ", all = soFar + (names.Count == 0 ? final.Stage > 1 ? "nobody gained points" : "nobody has points"
                : RaceText.Listed(names) + (isSettled ? names.Count > 1 ? " are joint winners" : mine ? " win" : " wins" : names.Count > 1 || mine ? " lead" : " leads"));
            if (before == null)
                return (final.Stage > 1 ? "Stage " + final.Stage.ToString(Ic) : "The game") + " has ended: " + all;
            if (isSettled && !before.IsSettled)
                return "Everybody has synced: " + all;
            return "A late share changed the final board" + (before.Winners.SequenceEqual(winners) ? "" : ": " + all + (isSettled && names.Count > 0 ? " now" : ""));
        }

        /// <summary>The winners, this player first and as "you".</summary>
        private static List<string> NamesOf(RaceFinal final, string localPlayerId, out bool mine)
        {
            List<int> others = final.Winners.FindAll(p => final.Board.Players[p].PlayerId != localPlayerId);
            List<string> names = others.ConvertAll(p => Name(final.Board, p));
            mine = others.Count < final.Winners.Count;
            if (mine)
                names.Insert(0, "you");
            return names;
        }

        /// <summary>Null for a change that is not between this player and a rival. Fills in who did it.</summary>
        private static string Text(RaceBoard board, BoardRow row, RaceToldRow before, int me, GameCalendar calendar, Item item)
        {
            var had = new List<int>();
            if (before != null)
                had.AddRange(before.Holders.Select(id => PlaceOf(board, id)));
            bool wasMine = had.Remove(me), isMine = row.Holders.Contains(me);
            List<int> has = row.Holders.FindAll(p => p != me);
            if ((!wasMine && !isMine) || (had.Count == 0 && has.Count == 0) || row.Holders.Count == 0)
                return null;
            string first = MilestoneWords.InSentence(row.LadderRow.Id);
            RaceDate held = RaceDate.Of(row.HeldUT, calendar);
            if (!isMine)
            {
                item.By = has.Count == 1 ? has[0] : -1;
                BoardEntry mine = Rivalling(row, me);
                if (mine == null)
                    return Names(board, has) + (has.Count == 1 ? " now holds " : " now hold ") + first + ": " + RaceText.Day(held);
                item.IsTaken = true;
                RaceDate late = RaceDate.Of(mine.Reached.UT, calendar);
                return Names(board, has) + " took " + first + ": " + Of(held, late) + (has.Count == 1 ? " beats" : " beat")
                    + " your " + Of(late, held);
            }
            List<int> came = has.FindAll(p => !had.Contains(p));
            if (has.Count > 0 && (came.Count > 0 || !wasMine))
            {
                item.By = came.Count == 1 && has.Count == 1 ? came[0] : -1;
                return wasMine && RaceCalendar.SameSecond(before.UT, row.HeldUT)
                    ? Names(board, came) + " matched your " + RaceText.Day(held) + " on " + first + ": you share its points"
                    : "You share " + first + " with " + Names(board, has) + ": " + RaceText.Day(held);
            }
            List<int> gone = had.FindAll(p => !has.Contains(p));
            if (gone.Count == 0)
                return null;
            if (wasMine && row.HeldUT >= Math.Floor(before.UT))
                return Names(board, gone) + (gone.Count == 1 ? " no longer shares " : " no longer share ") + first + " with you";
            item.IsWon = has.Count == 0;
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
