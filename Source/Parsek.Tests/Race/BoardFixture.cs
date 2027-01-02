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
        private readonly Dictionary<string, Dictionary<string, int>> seen = new Dictionary<string, Dictionary<string, int>>();
        private readonly HashSet<string> missing = new HashSet<string>();
        private int flights;

        /// <summary>Null: the bodies are not known.</summary>
        internal string[] Bodies;
        internal string Ladder = RaceFormat.LadderStandard1;
        internal bool TestGame;
        internal bool NoRetakes;
        /// <summary>Null for a game with KSP's own planets.</summary>
        internal string ContentTable;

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

        /// <summary><see cref="Reached"/>, first shared in the player's standing of this number.</summary>
        internal BoardFixture ReachedSince(string player, string milestone, double ut, int since)
        {
            Reached(player, milestone, ut);
            List<StandingMilestone> dates = Of(player).Milestones;
            StandingMilestone date = dates[dates.Count - 1];
            date.Since = since;
            dates[dates.Count - 1] = date;
            Of(player).Seq = Math.Max(Of(player).Seq, since);
            return this;
        }

        /// <summary>The player's standing of this number was written with the rival's of that one known.</summary>
        internal BoardFixture Saw(string player, int seq, string rival, int rivalSeq)
        {
            Dictionary<string, int> known;
            if (!seen.TryGetValue(player + seq, out known))
                seen[player + seq] = known = new Dictionary<string, int>();
            known[rival] = rivalSeq;
            return this;
        }

        /// <summary>The player's standing of this number is not here.</summary>
        internal BoardFixture Lost(string player, int seq)
        {
            missing.Add(player + seq);
            return this;
        }

        private Standing Kept(string player, int seq)
        {
            if (missing.Contains(player + seq))
                return null;
            return WithSeen(player, new Standing { PlayerId = player, Seq = seq, FormatClass = RaceFormatClass.Current });
        }

        private Standing WithSeen(string player, Standing standing)
        {
            Dictionary<string, int> known;
            standing.Seen.Clear();
            if (seen.TryGetValue(player + standing.Seq, out known))
            {
                foreach (KeyValuePair<string, int> rival in known)
                    standing.Seen[rival.Key] = rival.Value;
            }
            return standing;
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

        /// <summary>The player's date added last is a docking in orbit.</summary>
        internal BoardFixture InOrbit(string player)
        {
            List<StandingMilestone> dates = Of(player).Milestones;
            StandingMilestone date = dates[dates.Count - 1];
            date.InOrbit = true;
            dates[dates.Count - 1] = date;
            return this;
        }

        internal BoardFixture Claims(string player, string milestone, double ut, string recording)
        {
            Of(player).Milestones.Add(new StandingMilestone { MilestoneId = milestone, UT = ut, RecordingId = recording, Since = 1 });
            return this;
        }

        /// <summary>A row of the player's own numbers; without a flight a total.</summary>
        internal BoardFixture Has(string player, string id, double value, double ut = double.NaN, string recording = null, int rule = 1)
        {
            Of(player).Stats.Add(new StandingStat { Id = id, RuleNumber = rule, Value = value, UT = ut, RecordingId = recording });
            return this;
        }

        internal RaceBoard Board(string local = Ana)
        {
            return RaceBoard.Compute(Race(), Records(local), Bodies);
        }

        /// <param name="table">Null for the entries of this build.</param>
        internal StatBoard Stats(string local = Ana, IReadOnlyList<StatEntry> table = null)
        {
            return StatBoard.Compute(Race(), Records(local), table);
        }

        internal RaceManifest Race()
        {
            return new RaceManifest { LadderId = Ladder, TestGame = TestGame, NoRetakes = NoRetakes, ContentTableId = ContentTable };
        }

        /// <summary>The players as the PC of this one reads them.</summary>
        internal List<RacePlayerRecord> Records(string local = Ana)
        {
            IEnumerable<RivalStandingVerdict> rivals = standings.Where(s => s.Key != local)
                .Select(s => new RivalStandingVerdict { PlayerId = s.Key, Shared = WithSeen(s.Key, s.Value), Kept = seq => Kept(s.Key, seq) });
            return RacePlayerRecords.Build(rivals, local, Of(local).Look, WithSeen(local, Of(local)), null, seq => Kept(local, seq));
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
