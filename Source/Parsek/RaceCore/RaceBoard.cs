using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek
{
    /// <summary>What is known against a date, or beside it (design 7.8).</summary>
    [Flags]
    internal enum ClaimStatus
    {
        None = 0,
        /// <summary>Not a date a game has. Scores nothing.</summary>
        BadDate = 1,
        /// <summary>No shared flight shows it; <see cref="BoardEntry.Unproved"/> says why. Scores nothing.</summary>
        Unverified = 2,
        /// <summary>A newer Parsek wrote it, so it counts as stated.</summary>
        NotCheckedHere = 4,
        /// <summary>It was reached at a body this game does not have. It counts, but cannot be watched.</summary>
        CannotWatchHere = 8,
        /// <summary>Flown with a cheat, debug or test tool; <see cref="BoardEntry.Tool"/> says which. Scores nothing.</summary>
        ToolMarked = 16,
        /// <summary>No retakes: the player's game had seen <see cref="BoardEntry.SeenFirst"/> when it was first shared. It counts, behind the first.</summary>
        SeenFirst = 32,
        /// <summary>No retakes: the standing it was first shared in is not here, so nobody can tell whether it is a retake. It counts.</summary>
        HistoryIncomplete = 64,
        /// <summary>The race is over, and it was first shared after the player's standing that counts there.</summary>
        AfterTheEnd = 128,
        /// <summary>
        /// The race is over, and the date was shared before the end but came to this PC only after it
        /// (<see cref="RaceFinal.ArrivedLateGrace"/>). It counts, and another PC may have seen it in time.
        /// </summary>
        ArrivedLate = 256,
        /// <summary>Parts that do not count were on the flight's way by then; <see cref="BoardEntry.Uncounted"/> says which. Scores nothing.</summary>
        UncountedParts = 512,
        /// <summary>It is not before a mark on the whole save, <see cref="BoardEntry.SaveMark"/>. Scores nothing.</summary>
        AfterSaveMark = 1024,
        /// <summary>Nothing shared says that it was reached in orbit, where alone the row counts. Scores nothing.</summary>
        NotInOrbit = 2048,
    }

    /// <summary>One date of one player.</summary>
    internal sealed class BoardEntry
    {
        /// <summary>A date with any of these is shown and scores nothing.</summary>
        private const ClaimStatus NotScoring = ClaimStatus.BadDate | ClaimStatus.Unverified | ClaimStatus.ToolMarked
            | ClaimStatus.UncountedParts | ClaimStatus.AfterSaveMark | ClaimStatus.NotInOrbit;

        internal readonly StandingMilestone Reached;
        internal ClaimStatus Marks;
        /// <summary>One of <see cref="FlightCover"/>'s reasons; null unless <see cref="ClaimStatus.Unverified"/>.</summary>
        internal string Unproved;
        /// <summary>
        /// The tool that had been used on its mission by then; null with none. Without
        /// <see cref="ClaimStatus.ToolMarked"/> it is the test tools in a test game, where they may score.
        /// </summary>
        internal StandingMark? Tool;
        /// <summary>The rival's date that blocks this one; null unless <see cref="ClaimStatus.SeenFirst"/>.</summary>
        internal BoardEntry SeenFirst;
        /// <summary>Whose it is: a place in <see cref="RaceBoard.Players"/>.</summary>
        internal int SeenFirstOf;
        /// <summary>The marks of the parts on its flight's way, later ones too; null unless <see cref="ClaimStatus.UncountedParts"/>.</summary>
        internal IReadOnlyList<StandingMark> Uncounted;
        /// <summary>The save's first mark; null unless <see cref="ClaimStatus.AfterSaveMark"/>.</summary>
        internal StandingMark? SaveMark;

        internal BoardEntry(StandingMilestone claim)
        {
            Reached = claim;
        }

        internal bool Scores => (Marks & NotScoring) == 0;

        /// <summary>It scores, and no house rule keeps it from being the first.</summary>
        internal bool CanBeFirst => Scores && (Marks & ClaimStatus.SeenFirst) == 0;

        /// <summary>No retakes: every rival with a scoring date the player's game had seen; its place is behind all of theirs.</summary>
        internal readonly HashSet<int> Behind = new HashSet<int>();
    }

    /// <summary>What one player has in one row.</summary>
    internal sealed class BoardCell
    {
        /// <summary>Earliest first; empty when the player has not reached it.</summary>
        internal readonly List<BoardEntry> Entries = new List<BoardEntry>();
        /// <summary>The entry that decides the place; null with none that scores.</summary>
        internal BoardEntry Counting;
        /// <summary>1 for the first to reach it, 2 for the next; the very same second gives the same place. 0 without a place.</summary>
        internal int PlaceTaken;
        /// <summary>What the player gets for the row.</summary>
        internal RacePoints Points;
    }

    /// <summary>One milestone of the ladder.</summary>
    internal sealed class BoardRow
    {
        internal readonly LadderMilestone LadderRow;
        /// <summary>One per player, in the order of <see cref="RaceBoard.Players"/>.</summary>
        internal readonly BoardCell[] Cells;
        /// <summary>Places in <see cref="RaceBoard.Players"/>. More than one when they reached it in the same second.</summary>
        internal readonly List<int> Holders = new List<int>();
        /// <summary>The earliest date that counts. Meaningless without a holder.</summary>
        internal double HeldUT;
        /// <summary>What each holder gets; the later places' points are on their cells.</summary>
        internal RacePoints Share;

        internal BoardRow(LadderMilestone ladderRow, int players)
        {
            LadderRow = ladderRow;
            Cells = new BoardCell[players];
        }
    }

    /// <summary>
    /// Who holds which first, and the points (design 7.8). It is worked out anew from the standings
    /// every time, by the same rules and in the same order on every PC, so the same files give everybody
    /// the same board.
    /// </summary>
    internal sealed class RaceBoard
    {
        internal readonly string LadderId;
        internal readonly IReadOnlyList<RacePlayerRecord> Players;
        internal readonly BoardRow[] Rows;
        /// <summary>One per player.</summary>
        internal readonly RacePoints[] Scores;
        /// <summary>One per player: the firsts held, shared ones too.</summary>
        internal readonly int[] HeldCounts;
        /// <summary>One per player: the dates left out because the debug menu made them.</summary>
        internal readonly int[] DebugDrops;

        private RaceBoard(string ladderId, IReadOnlyList<RacePlayerRecord> players, int rows)
        {
            LadderId = ladderId;
            Players = players;
            Rows = new BoardRow[rows];
            Scores = new RacePoints[players.Count];
            HeldCounts = new int[players.Count];
            DebugDrops = new int[players.Count];
        }

        /// <param name="race">The race's own rules.</param>
        /// <param name="players">In the order of <see cref="RacePlayerRecords.Build"/>.</param>
        /// <param name="knownBodies">Of the running game; null when they could not be read.</param>
        /// <returns>Null for a ladder this build does not have.</returns>
        internal static RaceBoard Compute(RaceManifest race, IReadOnlyList<RacePlayerRecord> players, ICollection<string> knownBodies)
        {
            RaceLadder ladder;
            if (!RaceLadder.TryGet(race, out ladder))
                return null;
            var board = new RaceBoard(race.LadderId, players, ladder.Rows.Count);
            for (int row = 0; row < board.Rows.Length; row++)
                board.Rows[row] = new BoardRow(ladder.Rows[row], players.Count);
            for (int player = 0; player < players.Count; player++)
            {
                List<BoardEntry> entries = board.Enter(player, ladder);
                CheckClaims(players[player], entries, race.TestGame);
                board.NoteBodies(player, knownBodies);
                RaceSets.Enter(board.Rows, player, ladder);
            }
            if (race.NoRetakes)
                NoRetakes.Apply(players, board.Rows);
            foreach (BoardRow row in board.Rows)
                board.Award(row);
            return board;
        }

        /// <summary>How many dates have the mark.</summary>
        /// <param name="player">A place in <see cref="Players"/>, or -1 for all.</param>
        internal int CountOf(ClaimStatus mark, int player = -1)
        {
            int count = 0;
            foreach (BoardRow row in Rows)
            {
                for (int i = 0; i < row.Cells.Length; i++)
                {
                    if (player < 0 || i == player)
                        count += row.Cells[i].Entries.FindAll(e => (e.Marks & mark) != 0).Count;
                }
            }
            return count;
        }

        /// <summary>Everything that decides who is where: two boards with one text have the same firsts and the same scores.</summary>
        internal string StateText()
        {
            return HoldersText() + " " + string.Join(" ", Scores.Select(s => s.ToDisplay()));
        }

        /// <summary>The held rows, each with its holders and its second.</summary>
        internal string HoldersText()
        {
            var text = new StringBuilder();
            foreach (BoardRow row in Rows)
            {
                if (row.Holders.Count > 0)
                    text.Append(row.LadderRow.Id).Append('=').Append(string.Join(",", row.Holders.ConvertAll(p => Players[p].PlayerId)))
                        .Append('@').Append(Math.Floor(row.HeldUT).ToString("R", CultureInfo.InvariantCulture)).Append(' ');
            }
            return text.ToString();
        }

        /// <summary>Puts a player's dates into the rows, and returns them all.</summary>
        private List<BoardEntry> Enter(int player, RaceLadder ladder)
        {
            var all = new List<BoardEntry>();
            Standing standing = Players[player].Applied;
            List<StandingMilestone>[] reached = standing != null ? LadderFilter.Apply(standing.Milestones, ladder) : null;
            // Not one of them is a date the player reached, so it is not shown, holds nothing and blocks nothing (7.12).
            Func<StandingMilestone, bool> isFromDebugMenu = FromDebugMenu(standing?.DebugCompletions);
            for (int row = 0; row < Rows.Length; row++)
            {
                BoardCell cell = Rows[row].Cells[player] = new BoardCell();
                if (reached != null)
                    DebugDrops[player] += reached[row].RemoveAll(claim => isFromDebugMenu(claim));
                if (reached != null)
                {
                    bool onlyInOrbit = Rows[row].LadderRow.OnlyInOrbit;
                    cell.Entries.AddRange(reached[row].ConvertAll(claim => new BoardEntry(claim)
                        { Marks = onlyInOrbit && !claim.InOrbit ? ClaimStatus.NotInOrbit : ClaimStatus.None }));
                }
                all.AddRange(cell.Entries);
            }
            return all;
        }

        /// <summary>Which dates a player's debug menu made.</summary>
        /// <param name="completions">Null for none.</param>
        internal static Func<StandingMilestone, bool> FromDebugMenu(IReadOnlyCollection<StandingDebugCompletion> completions)
        {
            var made = new HashSet<string>(StringComparer.Ordinal);
            foreach (StandingDebugCompletion completion in completions ?? new StandingDebugCompletion[0])
                made.Add(SecondOf(completion.MilestoneId, completion.UT));
            return claim => made.Count > 0 && made.Contains(SecondOf(claim.MilestoneId, claim.UT));
        }

        private static string SecondOf(string milestoneId, double ut) => Math.Floor(ut).ToString("R", CultureInfo.InvariantCulture) + " " + milestoneId;

        /// <summary>Marks what is known against each date: those of the milestones, and those of the records (<see cref="StatBoard"/>).</summary>
        /// <param name="player">Of whose standing in effect the dates are.</param>
        internal static void CheckClaims(RacePlayerRecord player, List<BoardEntry> entries, bool testGame)
        {
            if (entries.Count == 0)
                return;
            FlightCover cover = player.CheckedHere ? new FlightCover(player.Applied.Recordings, player.Applied.Leftovers) : null;
            // Of a newer Parsek's too: a use it wrote down counts as it is stated, like its dates.
            var tools = new FlightTools(player.Applied.Recordings);
            Dictionary<string, FlightParts> parts = PartsOfFlights(player.Applied.Recordings);
            StandingMark? saveMark = First(player.Applied.SaveMarks);
            foreach (BoardEntry entry in entries)
            {
                if (!RaceCalendar.IsValidDate(entry.Reached.UT))
                    entry.Marks |= ClaimStatus.BadDate;
                if (cover == null)
                    entry.Marks |= ClaimStatus.NotCheckedHere;
                else if ((entry.Unproved = cover.WhyNotProved(entry.Reached)) != null)
                    entry.Marks |= ClaimStatus.Unverified;
                entry.Tool = tools.UsedBy(entry.Reached);
                if (entry.Tool != null && !(testGame && entry.Tool.Value.MarkKind == FlightTools.TestTooling))
                    entry.Marks |= ClaimStatus.ToolMarked;
                FlightParts flight;
                if (entry.Reached.RecordingId != null && parts.TryGetValue(entry.Reached.RecordingId, out flight) && flight.FromUT <= entry.Reached.UT)
                {
                    entry.Marks |= ClaimStatus.UncountedParts;
                    entry.Uncounted = flight.Marks;
                }
                if (saveMark?.UT <= entry.Reached.UT)
                {
                    entry.Marks |= ClaimStatus.AfterSaveMark;
                    entry.SaveMark = saveMark;
                }
            }
        }

        /// <summary>The parts on a flight's way that do not count, and the date of the first.</summary>
        private struct FlightParts
        {
            internal IReadOnlyList<StandingMark> Marks;
            internal double FromUT;
        }

        // Both come from another PC and there may be thousands of each, so no date goes through the parts.
        private static Dictionary<string, FlightParts> PartsOfFlights(List<StandingRecording> recordings)
        {
            var parts = new Dictionary<string, FlightParts>(StringComparer.Ordinal);
            foreach (StandingRecording rec in recordings)
            {
                StandingMark? first = First(rec.Uncounted);
                if (first != null)
                    parts[rec.Id] = new FlightParts { Marks = rec.Uncounted, FromUT = first.Value.UT };
            }
            return parts;
        }

        /// <summary>The mark with the least date; null with none.</summary>
        internal static StandingMark? First(IReadOnlyList<StandingMark> marks)
        {
            StandingMark? first = null;
            foreach (StandingMark mark in marks)
            {
                if (first == null || mark.UT < first.Value.UT)
                    first = mark;
            }
            return first;
        }

        private void NoteBodies(int player, ICollection<string> knownBodies)
        {
            if (knownBodies == null)
                return;
            foreach (BoardRow row in Rows)
            {
                string body = RaceLadder.BodyOf(row.LadderRow.Id);
                if (body == null || knownBodies.Contains(body))
                    continue;
                foreach (BoardEntry entry in row.Cells[player].Entries)
                    entry.Marks |= ClaimStatus.CannotWatchHere;
            }
        }

        /// <summary>
        /// The firsts go to the earliest date that may be the first. Everybody else follows by game date, and
        /// under "no retakes" behind every rival whose date their game had seen. Players level in the very same second share the points of the
        /// places they take up. When nobody may be the first, the first stays open and the places begin at the 2nd.
        /// </summary>
        private void Award(BoardRow row)
        {
            row.HeldUT = double.PositiveInfinity;
            foreach (BoardCell cell in row.Cells)
            {
                cell.Counting = cell.Entries.Find(e => e.CanBeFirst);
                if (cell.Counting != null)
                    row.HeldUT = Math.Min(row.HeldUT, cell.Counting.Reached.UT);
            }
            var later = new List<BoardEntry>[row.Cells.Length];
            for (int player = 0; player < row.Cells.Length; player++)
            {
                BoardCell cell = row.Cells[player];
                if (cell.Counting != null && RaceCalendar.SameSecond(cell.Counting.Reached.UT, row.HeldUT))
                {
                    row.Holders.Add(player);
                    continue;
                }
                cell.Counting = null;
                List<BoardEntry> scoring = cell.Entries.FindAll(e => e.Scores);
                if (scoring.Count > 0)
                    later[player] = scoring;
            }
            if (row.Holders.Count > 0)
                row.Share = Place(row, row.Holders, 1);
            foreach (int player in row.Holders)
                HeldCounts[player]++;
            for (int next = Math.Max(1, row.Holders.Count) + 1; later.Any(e => e != null);)
            {
                List<int> level = NextOf(row, later);
                Place(row, level, next);
                next += level.Count;
                foreach (int player in level)
                    later[player] = null;
            }
        }

        /// <summary>
        /// The players who come next: the earliest date that is behind nobody still waiting. A date is behind only what was
        /// shared before it, so there always is one; files that say otherwise were made by hand and go by game date alone.
        /// </summary>
        private static List<int> NextOf(BoardRow row, List<BoardEntry>[] waiting)
        {
            List<int> players = Enumerable.Range(0, waiting.Length).Where(p => waiting[p] != null).ToList();
            foreach (int player in players)
                row.Cells[player].Counting = waiting[player].Find(e => !players.Exists(e.Behind.Contains));
            List<int> free = players.FindAll(p => row.Cells[p].Counting != null);
            if (free.Count == 0)
            {
                free = players;
                foreach (int player in players)
                    row.Cells[player].Counting = waiting[player][0];
            }
            double earliest = free.Min(p => row.Cells[p].Counting.Reached.UT);
            return free.FindAll(p => RaceCalendar.SameSecond(row.Cells[p].Counting.Reached.UT, earliest));
        }

        /// <summary>Gives players who are level their place, and returns what each of them gets.</summary>
        private RacePoints Place(BoardRow row, List<int> level, int place)
        {
            var together = default(RacePoints);
            for (int i = 0; i < level.Count; i++)
                together += RacePoints.OfPlace(row.LadderRow.Points, place + i);
            RacePoints each = together.Share(level.Count);
            foreach (int player in level)
            {
                row.Cells[player].PlaceTaken = place;
                row.Cells[player].Points = each;
                Scores[player] += each;
            }
            return each;
        }
    }
}
