using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>One player as the Space Race window's header shows them.</summary>
    internal sealed class RacePlayerBlock
    {
        internal string PlayerId;
        /// <summary>As the player wrote it, not made safe to show (<see cref="RaceText.CleanName"/>).</summary>
        internal string DisplayName;
        /// <summary>-1 when nothing says it.</summary>
        internal int Look;
        internal RacePoints Points;
        internal int Held;
        /// <summary>How far the player's own game is; unknown before the first share.</summary>
        internal RaceDate Frontier;
        /// <summary><see cref="Frontier"/> as the standing has it; 0 before the first share.</summary>
        internal double FrontierUT;
        /// <summary>A share holds a flight. Without one its frontier is the first second of the game.</summary>
        internal bool HasFlown => FrontierUT > 0;
        /// <summary>UTC by the player's own clock; null before the first share.</summary>
        internal DateTime? SharedAt;
        /// <summary>0 is the stock space center; -1 when nothing says it.</summary>
        internal int SiteSlot = -1;
        internal double SiteHeightMeters;
        internal bool IsLocal;
        /// <summary>The local player sees this rival's flights.</summary>
        internal bool FlightsShown;
        internal RaceDisclosure Disclosure = new RaceDisclosure();
        /// <summary>The day of <see cref="RaceDisclosure.SaveMark"/>; unknown with none.</summary>
        internal RaceDate SaveMarkDay;
        internal RacePlayerNotes Notes = new RacePlayerNotes();
        /// <summary>The name of <see cref="RacePlayerNotes.DisagreesOnPlayer"/>; null when it is the local player, or nobody of the board.</summary>
        internal string DisagreesOnName;
        internal bool DisagreesOnLocal;
    }

    /// <summary>One date of one player.</summary>
    internal sealed class RaceDateView
    {
        /// <summary>A place in <see cref="SpaceRaceView.Players"/>.</summary>
        internal int Player;
        internal BoardRow Row;
        internal BoardEntry Entry;
        internal RaceDate When;
        /// <summary>This is the date that holds the first.</summary>
        internal bool Holds;
        /// <summary>1 to 4 on the date that counts for its player; 0 on the others.</summary>
        internal int PlaceTaken;
        internal RacePoints Points;
        /// <summary>The shared flight the date names; null when the player lists none by that id.</summary>
        internal StandingRecording Flight;
        /// <summary>The day it starts; unknown without <see cref="Flight"/>.</summary>
        internal RaceDate FlightDay;
        /// <summary>The name of <see cref="Flight"/>'s ship, not made safe to show; null when nothing says it.</summary>
        internal string ShipName;
        /// <summary>It stands in the row's cell; false for the player's other dates there.</summary>
        internal bool IsInCell;
        /// <summary><see cref="RaceCellView.Others"/> of its row.</summary>
        internal List<RaceDate> Others;
    }

    /// <summary>One shared flight that begins at a launch.</summary>
    internal sealed class RaceLaunchView
    {
        /// <summary>A place in <see cref="SpaceRaceView.Players"/>.</summary>
        internal int Player;
        internal StandingRecording Flight;
        internal RaceDate When;
        /// <summary>As <see cref="RaceDateView.ShipName"/>.</summary>
        internal string ShipName;
    }

    /// <summary>What one player has in one row.</summary>
    internal sealed class RaceCellView
    {
        /// <summary>The date that counts, else the earliest; null when the player has none.</summary>
        internal RaceDateView Date;
        /// <summary>Another player's date in the row is on the same day, so the day alone does not say who was first.</summary>
        internal bool ShowTimeOfDay;
        /// <summary>The player's other dates, earliest first.</summary>
        internal readonly List<RaceDate> Others = new List<RaceDate>();
    }

    /// <summary>One line of the milestone table: a body's heading, or a first under it.</summary>
    internal sealed class RaceLineView
    {
        /// <summary>The body it is listed under; a first of no body goes with the home world's.</summary>
        internal string World;
        /// <summary>Null for the heading.</summary>
        internal BoardRow Row;
        /// <summary>One per player; null for the heading.</summary>
        internal RaceCellView[] Cells;
    }

    /// <summary>
    /// Everything the Space Race window draws (design 7.13), as numbers and codes: the words are
    /// <c>SpaceRaceText</c>'s.
    /// </summary>
    internal sealed class SpaceRaceView
    {
        internal GameCalendar Calendar;
        internal readonly List<RacePlayerBlock> Players = new List<RacePlayerBlock>();
        /// <summary>In ladder order, which lists a body's firsts together.</summary>
        internal readonly List<RaceLineView> Lines = new List<RaceLineView>();
        /// <summary>Every date of every player, earliest first.</summary>
        internal readonly List<RaceDateView> Dates = new List<RaceDateView>();
        /// <summary>Every launch of every player that has a date, earliest first.</summary>
        internal readonly List<RaceLaunchView> Launches = new List<RaceLaunchView>();
        /// <summary>A date set after a rival's was known comes behind it.</summary>
        internal bool NoRetakes;
        /// <summary>The firsts nobody holds.</summary>
        internal int OpenFirsts;
        /// <summary>UTC; null for a race without an end.</summary>
        internal DateTime? End;
        /// <summary>The players with the most points on the final board; null while there is none.</summary>
        internal List<RacePlayerBlock> Winners;
        /// <summary>What is shown is the final board.</summary>
        internal bool IsFinal;
        /// <summary>The titles of the installed parts that keep a flight from scoring (<see cref="UncountedParts"/>).</summary>
        internal IReadOnlyList<string> UncountedInstalled = new string[0];
    }

    internal static class RaceBoardPresentation
    {
        /// <param name="race">The race of <paramref name="board"/>.</param>
        /// <param name="isShown">Whether the local player sees a rival's flights, by player id.</param>
        /// <param name="final">Null while the race goes on.</param>
        /// <param name="showFinal">Show it in the place of <paramref name="board"/>, when there is one.</param>
        internal static SpaceRaceView Build(RaceBoard board, RaceManifest race, string ownPlayerId, Func<string, bool> isShown,
            RaceFinal final = null, bool showFinal = false)
        {
            var view = new SpaceRaceView { End = race.EndRealTime, IsFinal = final != null && showFinal, NoRetakes = race.NoRetakes };
            if (view.IsFinal)
                board = final.Board;
            RaceCalendar.TryRead(race.Calendar, out view.Calendar);
            IReadOnlyList<SiteRow> sites = SiteTable.Get(race.SiteTableId);
            for (int player = 0; player < board.Players.Count; player++)
                view.Players.Add(BlockOf(board, player, sites, race, view.Calendar, ownPlayerId, isShown));
            view.Winners = final?.Winners.ConvertAll(p => BlockOf(final.Board, p, sites, race, view.Calendar, ownPlayerId, isShown));
            var flights = new Dictionary<string, StandingRecording>[board.Players.Count];
            for (int player = 0; player < flights.Length; player++)
            {
                flights[player] = new Dictionary<string, StandingRecording>(StringComparer.Ordinal);
                foreach (StandingRecording rec in board.Players[player].Applied?.Recordings ?? new List<StandingRecording>())
                {
                    flights[player][rec.Id] = rec;
                    RaceDate start = RaceDate.Of(rec.StartUT, view.Calendar);
                    if (rec.LaunchSite != null && start.IsKnown)
                        view.Launches.Add(new RaceLaunchView { Player = player, Flight = rec, When = start, ShipName = ShipOf(board.Players[player], rec.Id) });
                }
            }
            SortByStart(view.Launches);
            // Every ladder begins at the home world.
            string world = Array.ConvertAll(board.Rows, r => RaceLadder.BodyOf(r.LadderRow.Id)).FirstOrDefault(b => b != null);
            foreach (BoardRow row in board.Rows)
            {
                world = RaceLadder.BodyOf(row.LadderRow.Id) ?? world;
                if (view.Lines.Count == 0 || view.Lines[view.Lines.Count - 1].World != world)
                    view.Lines.Add(new RaceLineView { World = world });
                view.Lines.Add(new RaceLineView { World = world, Row = row, Cells = CellsOf(row, view, board.Players, flights) });
                if (row.Holders.Count == 0)
                    view.OpenFirsts++;
            }
            SortByDate(view.Dates);
            return view;
        }

        private static string ShipOf(RacePlayerRecord player, string recordingId)
        {
            string name;
            return player.Applied != null && player.Applied.VesselNames.TryGetValue(recordingId, out name) && !string.IsNullOrEmpty(name) ? name : null;
        }

        private static RacePlayerBlock BlockOf(RaceBoard board, int player, IReadOnlyList<SiteRow> sites,
            RaceManifest race, GameCalendar calendar, string ownPlayerId, Func<string, bool> isShown)
        {
            RacePlayerRecord record = board.Players[player];
            bool local = record.PlayerId == ownPlayerId;
            var block = new RacePlayerBlock
            {
                PlayerId = record.PlayerId,
                DisplayName = record.DisplayName,
                Look = record.Look,
                Points = board.Scores[player],
                Held = board.HeldCounts[player],
                IsLocal = local,
                FlightsShown = local || isShown(record.PlayerId),
                Disclosure = RaceDisclosure.Of(record.Applied, race),
                Notes = RacePlayerNotes.Of(record),
            };
            if (block.Disclosure.SaveMark != null)
                block.SaveMarkDay = RaceDate.Of(block.Disclosure.SaveMark.Value.UT, calendar);
            block.DisagreesOnLocal = block.Notes.DisagreesOnPlayer == ownPlayerId;
            block.DisagreesOnName = block.DisagreesOnLocal ? null
                : board.Players.FirstOrDefault(p => p.PlayerId == block.Notes.DisagreesOnPlayer)?.DisplayName;
            if (record.Applied != null)
            {
                block.FrontierUT = record.Applied.FrontierUT;
                block.Frontier = RaceDate.Of(record.Applied.FrontierUT, calendar);
                block.SharedAt = record.Applied.ExportedRealTime;
            }
            if (sites != null && record.SiteSlot >= 0 && record.SiteSlot < sites.Count)
            {
                block.SiteSlot = record.SiteSlot;
                block.SiteHeightMeters = sites[record.SiteSlot].GroundHeightMeters;
            }
            return block;
        }

        private static RaceCellView[] CellsOf(BoardRow row, SpaceRaceView view, IReadOnlyList<RacePlayerRecord> players,
            Dictionary<string, StandingRecording>[] flights)
        {
            var cells = new RaceCellView[row.Cells.Length];
            for (int player = 0; player < row.Cells.Length; player++)
            {
                BoardCell cell = row.Cells[player];
                RaceCellView cellView = cells[player] = new RaceCellView();
                foreach (BoardEntry entry in cell.Entries)
                {
                    var date = new RaceDateView
                    {
                        Player = player,
                        Row = row,
                        IsInCell = entry == (cell.Counting ?? cell.Entries[0]),
                        Others = cellView.Others,
                        Entry = entry,
                        When = RaceDate.Of(entry.Reached.UT, view.Calendar),
                        Holds = entry == cell.Counting && row.Holders.Contains(player),
                        PlaceTaken = entry == cell.Counting ? cell.PlaceTaken : 0,
                        Points = entry == cell.Counting ? cell.Points : default(RacePoints),
                    };
                    if (entry.Reached.RecordingId != null && flights[player].TryGetValue(entry.Reached.RecordingId, out date.Flight))
                    {
                        date.FlightDay = RaceDate.Of(date.Flight.StartUT, view.Calendar);
                        date.ShipName = ShipOf(players[player], date.Flight.Id);
                    }
                    view.Dates.Add(date);
                    if (date.IsInCell)
                        cellView.Date = date;
                    else
                        cellView.Others.Add(date.When);
                }
            }
            foreach (RaceCellView cell in cells)
                cell.ShowTimeOfDay = cell.Date != null && cell.Date.When.IsKnown && Array.Exists(cells,
                    other => other != cell && other.Date != null && other.Date.When.Day == cell.Date.When.Day);
            return cells;
        }

        /// <summary>One order on every PC, as <see cref="SortByDate"/>.</summary>
        private static void SortByStart(List<RaceLaunchView> launches)
        {
            launches.Sort((a, b) =>
            {
                int order = a.Flight.StartUT.CompareTo(b.Flight.StartUT);
                if (order == 0)
                    order = a.Player.CompareTo(b.Player);
                return order != 0 ? order : string.CompareOrdinal(a.Flight.Id, b.Flight.Id);
            });
        }

        /// <summary>One order on every PC: by the date, then in the players' order, then in the ladder's.</summary>
        private static void SortByDate(List<RaceDateView> dates)
        {
            var place = new Dictionary<RaceDateView, int>();
            for (int i = 0; i < dates.Count; i++)
                place[dates[i]] = i;
            dates.Sort((a, b) =>
            {
                int order = a.Entry.Reached.UT.CompareTo(b.Entry.Reached.UT);
                if (order == 0)
                    order = a.Player.CompareTo(b.Player);
                return order != 0 ? order : place[a].CompareTo(place[b]);
            });
        }
    }
}
