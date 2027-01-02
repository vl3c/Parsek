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
        /// <summary>What of them came in the stage that is shown (design 7.10); in the first one all.</summary>
        internal RacePoints Gained;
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

    /// <summary>A stage of the game that is over (design 7.10).</summary>
    internal sealed class RaceStageView
    {
        /// <summary>The first is 1.</summary>
        internal int Stage;
        /// <summary>UTC.</summary>
        internal DateTime End;
        /// <summary>Those who gained the most in it, which <see cref="RacePlayerBlock.Gained"/> is; empty when nobody gained any.</summary>
        internal List<RacePlayerBlock> Winners;
        /// <summary>The other players, the most gained first.</summary>
        internal List<RacePlayerBlock> Others;
        /// <summary>The names of the players whose standing for it did not arrive; null for one without a name here.</summary>
        internal List<string> Missing;
        /// <summary>The result is final: nobody is waited for (<see cref="RaceFinal.WaitsFor"/>).</summary>
        internal bool IsSettled;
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
        /// <summary>The end that is still to come, or the last one that has passed. UTC; null for a race without an end.</summary>
        internal DateTime? End;
        /// <summary>Who won the stage that ended at <see cref="End"/>; null while it runs.</summary>
        internal List<RacePlayerBlock> Winners;
        /// <summary>The stages that are over, the first one first.</summary>
        internal readonly List<RaceStageView> Stages = new List<RaceStageView>();
        /// <summary>Those with the most points of the whole game, at the last end while no stage runs; empty when nobody has any.</summary>
        internal List<RacePlayerBlock> Leaders = new List<RacePlayerBlock>();
        /// <summary>The stage whose board at its end is shown; 0 for the current one.</summary>
        internal int ShownStage;
        /// <summary>What is shown is the board at an end.</summary>
        internal bool IsFinal => ShownStage > 0;
        /// <summary>The players are ranked by <see cref="RacePlayerBlock.Gained"/>: a stage after the first one is shown.</summary>
        internal bool RanksByGained;
        /// <summary>The titles of the installed parts that keep a flight from scoring (<see cref="UncountedParts"/>).</summary>
        internal IReadOnlyList<string> UncountedInstalled = new string[0];
        /// <summary>The numbers of the same players, in the same order; null before the first ones. Of now, also in the board of an end.</summary>
        internal StatBoard Stats;
    }

    internal static class RaceBoardPresentation
    {
        /// <param name="race">The race of <paramref name="board"/>.</param>
        /// <param name="isShown">Whether the local player sees a rival's flights, by player id.</param>
        /// <param name="finals"><see cref="RaceFinal.ComputeAll"/>; null for none.</param>
        /// <param name="currentEnd"><see cref="RaceStages.CurrentEnd"/>.</param>
        /// <param name="stage"><see cref="SpaceRaceView.ShownStage"/>; null for the last one while none runs, else the current one.</param>
        /// <param name="stats">Of the same standings; null for none.</param>
        internal static SpaceRaceView Build(RaceBoard board, RaceManifest race, string ownPlayerId, Func<string, bool> isShown,
            IReadOnlyList<RaceFinal> finals = null, DateTime? currentEnd = null, int? stage = null, StatBoard stats = null)
        {
            finals = finals ?? new RaceFinal[0];
            RaceFinal last = finals.Count > 0 ? finals[finals.Count - 1] : null;
            var view = new SpaceRaceView { End = currentEnd ?? race.EndRealTime, NoRetakes = race.NoRetakes };
            bool isOver = last != null && last.End == view.End;
            view.ShownStage = Math.Min(finals.Count, stage ?? (isOver ? finals.Count : 0));
            RaceBoard now = board;
            RaceFinal final = view.IsFinal ? finals[view.ShownStage - 1] : null;
            if (final != null)
                board = final.Board;
            RacePoints[] gained = final != null ? final.Gained : RaceFinal.GainedSince(isOver ? finals.Count > 1 ? finals[finals.Count - 2] : null : last, board);
            view.RanksByGained = final != null ? final.Stage > 1 : finals.Count > (isOver ? 1 : 0);
            RaceCalendar.TryRead(race.Calendar, out view.Calendar);
            IReadOnlyList<SiteRow> sites = SiteTable.Get(race.SiteTableId);
            for (int player = 0; player < board.Players.Count; player++)
                view.Players.Add(BlockOf(board, gained, player, sites, race, view.Calendar, ownPlayerId, isShown));
            foreach (RaceFinal ended in finals)
            {
                List<RacePlayerBlock> all = Enumerable.Range(0, ended.Board.Players.Count)
                    .Select(p => BlockOf(ended.Board, ended.Gained, p, sites, race, view.Calendar, ownPlayerId, isShown)).ToList();
                view.Stages.Add(new RaceStageView
                {
                    Stage = ended.Stage, End = ended.End, Winners = ended.Winners.ConvertAll(p => all[p]), IsSettled = ended.IsSettled,
                    Others = all.Where((b, p) => !ended.Winners.Contains(p)).OrderByDescending(b => b.Gained)
                        .ThenBy(b => b.DisplayName, StringComparer.Ordinal).ToList(),
                    Missing = ended.Missing.Select(id => now.Players.FirstOrDefault(p => p.PlayerId == id)?.DisplayName).ToList(),
                });
                if (ended == last && isOver)
                    view.Leaders = ended.Leaders.ConvertAll(p => all[p]);
            }
            // Of an end's board a player can be missing who joined later.
            if (stats != null && stats.PlayerIds.SequenceEqual(view.Players.Select(p => p.PlayerId)))
                view.Stats = stats;
            view.Winners = isOver ? view.Stages[finals.Count - 1].Winners : null;
            if (!isOver)
                view.Leaders = RaceFinal.Most(now.Scores).ConvertAll(p => BlockOf(now, now.Scores, p, sites, race, view.Calendar, ownPlayerId, isShown));
            var flights = new Dictionary<string, StandingRecording>[board.Players.Count];
            for (int player = 0; player < flights.Length; player++)
            {
                flights[player] = new Dictionary<string, StandingRecording>(StringComparer.Ordinal);
                foreach (StandingRecording rec in board.Players[player].Applied?.Recordings ?? new List<StandingRecording>())
                {
                    flights[player][rec.Id] = rec;
                    if (RaceTimeline.IsLaunch(rec))
                        view.Launches.Add(new RaceLaunchView
                            { Player = player, Flight = rec, When = RaceDate.Of(rec.StartUT, view.Calendar), ShipName = ShipOf(board.Players[player], rec.Id) });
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

        /// <summary>The name of the ship of a shared flight, not made safe to show; null when nothing says it.</summary>
        internal static string ShipOf(RacePlayerRecord player, string recordingId)
        {
            string name;
            return player.Applied != null && recordingId != null && player.Applied.VesselNames.TryGetValue(recordingId, out name) && !string.IsNullOrEmpty(name) ? name : null;
        }

        private static RacePlayerBlock BlockOf(RaceBoard board, RacePoints[] gained, int player, IReadOnlyList<SiteRow> sites,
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
                Gained = gained[player],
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
