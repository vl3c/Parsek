using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// Players and their standings written by hand, for the rules of the board. "Day d" is an hour into
    /// that day of the Kerbin calendar, as in the truth table of the plan (r4-r6-board-and-rules, section 6).
    /// </summary>
    internal sealed class BoardFixture
    {
        internal const string Ana = "ana", Bogdan = "bogdan", Carol = "carol", Dan = "dan";

        private readonly Dictionary<string, Standing> standings = new Dictionary<string, Standing>();
        private int flights;

        /// <summary>Null: the bodies are not known.</summary>
        internal string[] Bodies;
        internal string Ladder = RaceFormat.LadderStandard1;
        internal bool TestGame;

        internal static double Day(int day)
        {
            return (day - 1) * 21600 + 3600;
        }

        internal Standing Of(string player)
        {
            Standing standing;
            if (!standings.TryGetValue(player, out standing))
            {
                standings[player] = standing = new Standing
                {
                    PlayerId = player, Seq = 1, FormatClass = RaceFormatClass.Current,
                    Look = new StandingLook { DisplayName = char.ToUpperInvariant(player[0]) + player.Substring(1) },
                };
            }
            return standing;
        }

        /// <summary>A date with a flight of its own that shows it.</summary>
        internal BoardFixture Reached(string player, string milestone, double ut)
        {
            string id = "r" + ++flights;
            return Flew(player, id, "t" + id, ut - 100, ut + 100).Claims(player, milestone, ut, id);
        }

        internal BoardFixture Flew(string player, string recording, string tree, double startUT, double endUT)
        {
            Of(player).Recordings.Add(new StandingRecording { Id = recording, TreeId = tree, StartUT = startUT, EndUT = endUT });
            return this;
        }

        /// <summary>The player's flight flown last was flown with a tool.</summary>
        internal BoardFixture With(string player, ToolKind tool, double ut)
        {
            Of(player).Recordings.Last().Tools.Add(new StandingMark { MarkKind = tool.ToString(), UT = ut });
            return this;
        }

        internal BoardFixture Claims(string player, string milestone, double ut, string recording)
        {
            Of(player).Milestones.Add(new StandingMilestone { MilestoneId = milestone, UT = ut, RecordingId = recording, Since = 1 });
            return this;
        }

        internal RaceBoard Board(string local = Ana)
        {
            IEnumerable<RivalStandingVerdict> rivals = standings.Where(s => s.Key != local)
                .Select(s => new RivalStandingVerdict { PlayerId = s.Key, Shared = s.Value });
            return RaceBoard.Compute(new RaceManifest { LadderId = Ladder, TestGame = TestGame }, RacePlayerRecords.Build(rivals, local, Of(local).Look, Of(local)), Bodies);
        }

        /// <summary>The held rows: <c>Mun/Landing: Ana @32400 3.00</c>, the points being each holder's.</summary>
        internal static string Held(RaceBoard board)
        {
            return string.Join("; ", board.Rows.Where(r => r.Holders.Count > 0).Select(r => r.LadderRow.Id + ": "
                + string.Join("+", r.Holders.Select(p => board.Players[p].DisplayName)) + " @" + r.HeldUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + " " + r.Share.ToDisplay()));
        }

        internal static BoardRow Row(RaceBoard board, string milestone)
        {
            return Array.Find(board.Rows, r => r.LadderRow.Id == milestone);
        }

        internal static BoardCell Cell(RaceBoard board, string milestone, string player)
        {
            return Row(board, milestone).Cells[board.Players.ToList().FindIndex(p => p.PlayerId == player)];
        }
    }
}
