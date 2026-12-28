using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// "Same files, same board" (multiplayer T-31, design 7.8): a race is drawn from a number, its files reach
    /// the players' PCs in another order each, some PCs look at them while they arrive and one only at the end, and
    /// then every PC has the board that the standings themselves give. Who holds what may not depend on what a PC saw
    /// when, on its calendar setting or on the bodies of its game.
    ///
    /// <para>A task that adds a rule of the board adds what the rule reads to <see cref="DrawRace"/>.</para>
    /// </summary>
    [Collection("Sequential")]
    public class SameFilesSameBoardPropertyTests : IDisposable
    {
        private const int RacesPerCase = 20;
        private static readonly DateTime Evening = RaceFolderBuilder.Utc("2026-12-22T18:00:00Z");
        private static readonly string[] Names = { "Ana", "Bo", "Cy", "Dee" };
        private static readonly string[] Firsts = { "Kerbin/Orbit", "Mun/Flyby", "Mun/Orbit", "Mun/Landing", "Minmus/Landing", "Duna/Orbit" };
        private static readonly string[][] Installed = { null, new[] { "Sun", "Kerbin", "Mun", "Minmus", "Duna" }, new[] { "Sun", "Kerbin", "Mun" } };

        /// <summary>A share: the files that are new in it, in the order the game writes them.</summary>
        private sealed class Share
        {
            internal int Player;
            internal readonly List<KeyValuePair<string, byte[]>> Files = new List<KeyValuePair<string, byte[]>>();
        }

        private readonly bool? calendarBefore = ParsekTimeFormat.KerbinTimeOverrideForTesting;
        private SimSchedule schedule;
        private FakeSyncedStore store;
        private RaceFolderBuilder race;
        private readonly List<RaceSimMachine> machines = new List<RaceSimMachine>();
        private readonly List<string> trace = new List<string>();
        /// <summary>By the PC and the rival: the first standing of the rival that the PC had in effect.</summary>
        private readonly Dictionary<string, Standing> seenFirst = new Dictionary<string, Standing>(StringComparer.Ordinal);

        public SameFilesSameBoardPropertyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => { };
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = calendarBefore;
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            SettledSceneNotices.Clear();
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(9)]
        [InlineData(10)]
        public void EveryPc_HasTheBoardOfTheFiles(int part)
        {
            int marked = 0, contested = 0, shared = 0, ended = 0;
            for (int seed = (part - 1) * RacesPerCase + 1; seed <= part * RacesPerCase; seed++)
            {
                RaceBoard board = Play(seed);
                string expected = BoardOf(board, FinalOfTheFiles());
                foreach (RaceSimMachine m in machines)
                {
                    string has = BoardOf(m.Result.Board, m.Result.Final);
                    if (has != expected)
                        Assert.Fail(Describe(seed, m, expected, has));
                }
                marked += board.Players.Count > 2 && MarksOf(board) > 0 ? 1 : 0;
                contested += board.Rows.Any(r => r.Cells.Count(c => c.Counting != null) > 1) ? 1 : 0;
                shared += board.Rows.Any(r => r.Holders.Count > 1) ? 1 : 0;
                ended += FinalOfTheFiles() != null ? 1 : 0;
            }
            string counts = string.Format(CultureInfo.InvariantCulture, "marked={0} contested={1} shared={2} ended={3}", marked, contested, shared, ended);
            Assert.True(marked >= 5 && contested >= 8 && shared >= 2 && ended >= 4, "the races prove too little: " + counts);
        }

        /// <summary>A board that keeps the first standing it saw of a player is another one on some PC.</summary>
        [Fact]
        public void ABoardThatGoesByTheOrderOfArrival_IsFound()
        {
            for (int seed = 1; seed <= RacesPerCase; seed++)
            {
                Play(seed);
                string[] boards = machines.Select(m => BoardOf(RaceBoard.Compute(race.Manifest, m.Result.Board.Players.Select(p =>
                    new RacePlayerRecord
                    {
                        PlayerId = p.PlayerId, DisplayName = p.DisplayName, Look = p.Look, SiteSlot = p.SiteSlot, Kept = p.Kept,
                        Applied = seenFirst.TryGetValue(m.Name + p.PlayerId, out Standing first) ? first : p.Applied,
                    }).ToList(), null), null)).ToArray();
                if (boards.Distinct().Count() > 1)
                    return;
            }
            Assert.Fail("no race showed it");
        }

        // ------------------------------------------------------------------ one race

        private int Draw(int bound)
        {
            return schedule.Next(SimDrawPurpose.Act, bound);
        }

        private bool OneIn(int n)
        {
            return Draw(n) == 0;
        }

        /// <summary>Plays the race of a number, and returns the board that its files give.</summary>
        private RaceBoard Play(int seed)
        {
            schedule = SimSchedule.FromSeed(seed);
            store = new FakeSyncedStore(schedule);
            machines.Clear();
            trace.Clear();
            seenFirst.Clear();
            List<Share> shares = DrawRace();
            DateTime now = Evening.AddDays(2);
            for (int i = 0; i < race.Players.Count; i++)
            {
                store.AddMachine(Names[i], new FakeSyncPolicy
                {
                    MaxDelayTicks = Draw(3) * 4, ReorderPerMille = Draw(3) * 300, PartialPerMille = Draw(3) * 200, PlaceholderPerMille = Draw(2) * 150,
                });
                machines.Add(new RaceSimMachine(store, Names[i], race.Players[i].Id, now)
                {
                    Joined = true, Race = race.Manifest, KnownBodies = Installed[Draw(Installed.Length)],
                });
            }
            store.Write(Names[0], RaceManifestCodec.RaceFileName, race.Files()[RaceManifestCodec.RaceFileName]);
            // One PC looks at nothing before all is there, as a new one does.
            RaceSimMachine late = OneIn(2) ? machines[Draw(machines.Count)] : null;
            while (shares.Count > 0)
            {
                // Of one player they go out in their order.
                int player = Draw(race.Players.Count), next = shares.FindIndex(s => s.Player == player);
                if (next >= 0)
                {
                    Send(shares[next]);
                    shares.RemoveAt(next);
                }
                store.Advance(1 + Draw(4));
                if (OneIn(2))
                    Look(machines[Draw(machines.Count)], late);
            }
            foreach (RacePlayerBuilder player in race.Players)
                DeleteOldFiles(player);
            RaceBoard board = RaceBoard.Compute(race.Manifest, RecordsOfTheFiles(), null);
            ComeToRest(BoardOf(board, FinalOfTheFiles()));
            return board;
        }

        /// <summary>
        /// Two to four players with a few flights each, whose dates lie close together. Dates of one second, dates that
        /// no flight proves, flights with a cheat, clocks that go back, an end, the house rule.
        /// </summary>
        private List<Share> DrawRace()
        {
            race = new RaceFolderBuilder();
            race.Manifest.NoRetakes = OneIn(2);
            race.Manifest.TestGame = OneIn(4);
            if (OneIn(2))
                race.Manifest.EndRealTime = Evening.AddMinutes(30 * (1 + Draw(8)));
            var shares = new List<Share>();
            for (int i = 0, players = 2 + Draw(3); i < players; i++)
            {
                RacePlayerBuilder player = race.Player(Names[i]);
                var known = new HashSet<string>(StringComparer.Ordinal);
                DateTime clock = Evening.AddMinutes(Draw(90));
                for (int n = 1, count = 1 + Draw(4); n <= count; n++)
                {
                    string flight = Names[i].ToLowerInvariant() + n.ToString(CultureInfo.InvariantCulture);
                    double start = 1000 + 10 * Draw(8);
                    player.Fly(RaceFolderBuilder.Flight(flight, start, start + 20));
                    foreach (string first in Firsts.Where(f => OneIn(2)))
                        player.Reaches(first, OneIn(8) ? start + 500 : start + Draw(3) * 10, flight);
                    if (n == 3 && OneIn(3))
                        player.TakeBack(Names[i].ToLowerInvariant() + "1");
                    clock = clock.AddMinutes(OneIn(5) ? -20 : 10 + Draw(60));
                    player.Share(RaceTimestamp.Format(clock));
                    SayWhatWasSeen(player, i);
                    if (n == count && OneIn(3))
                    {
                        string kind = OneIn(2) ? FlightTools.TestTooling : "cheat";
                        player.Says(s => s.Recordings[0].Tools.Add(new StandingMark { MarkKind = kind, Detail = "infinite-fuel", UT = start }));
                    }
                    var share = new Share { Player = i };
                    // The standing goes out after the files that it names.
                    share.Files.AddRange(player.Files().Where(f => known.Add(f.Key)).OrderBy(f => f.Key.StartsWith("standings/", StringComparison.Ordinal) ? 1 : 0));
                    shares.Add(share);
                }
            }
            return shares;
        }

        /// <summary>A receipt for some of the players before this one: any of their standings, as this player's game had it.</summary>
        private void SayWhatWasSeen(RacePlayerBuilder player, int players)
        {
            for (int i = 0; i < players; i++)
            {
                RacePlayerBuilder rival = race.Players[i];
                int seq = Draw(rival.Newest.Seq + 1);
                if (seq == 0)
                    continue;
                string proof = RaceHash.Proof256(rival.Files()["standings/" + RaceFileNames.Standing(seq)]);
                player.Says(s =>
                {
                    s.Seen[rival.Id] = seq;
                    s.SeenProofs[rival.Id] = proof;
                });
            }
        }

        private void Send(Share share)
        {
            RaceSimMachine m = machines[share.Player];
            m.LeaveScene();
            foreach (KeyValuePair<string, byte[]> file in share.Files)
            {
                m.Files.Files["own/" + file.Key] = file.Value;
                store.Write(m.Name, RacePaths.SharedPlayer(m.PlayerId) + "/" + file.Key, file.Value);
            }
            trace.Add(m.Name + " shares " + share.Files.Last().Key);
        }

        /// <summary>The player's own game clears the shared folder days later (design 6.3).</summary>
        private void DeleteOldFiles(RacePlayerBuilder player)
        {
            Dictionary<int, Standing> standings = StandingsOf(player);
            KeepRule kept = RaceFinals.Keep(standings.Keys, LastBeforeEnd(standings), seq => standings[seq]);
            string name = Names[race.Players.IndexOf(player)];
            foreach (string path in player.Files().Keys)
            {
                string file = path.Substring(path.LastIndexOf('/') + 1);
                if (file != RaceManifestCodec.PlayerFileName && !kept.Names.Contains(file))
                    store.Delete(name, RacePaths.SharedPlayer(player.Id) + "/" + path);
            }
        }

        private void Look(RaceSimMachine m, RaceSimMachine late)
        {
            // What a game shares before its player's first share here would have the number of that one.
            if (m == late || !m.Files.Files.Keys.Any(f => f.StartsWith("own/standings/", StringComparison.Ordinal)))
                return;
            m.LeaveScene();
            // What the player of this PC reads dates in.
            ParsekTimeFormat.KerbinTimeOverrideForTesting = machines.IndexOf(m) % 2 == 0;
            m.EnterScene();
            for (int frame = 0; m.Frame(); frame++)
                Assert.True(frame < 5000, "it does not end");
            foreach (RacePlayerRecord p in m.Result.Board.Players.Where(p => p.Applied != null && !seenFirst.ContainsKey(m.Name + p.PlayerId)))
                seenFirst[m.Name + p.PlayerId] = p.Applied;
            trace.Add(m.Name + " looks: " + string.Join(" ", m.Result.Board.Players.Select(p => p.DisplayName + ":" + (p.Applied?.Seq ?? 0).ToString(CultureInfo.InvariantCulture))));
        }

        /// <summary>
        /// Until every PC has the board, or for so many looks that nothing can be on its way: a file kept online is
        /// opened in the fourth, and a rival's join record, his standing and the older ones come after each other.
        /// </summary>
        private void ComeToRest(string expected)
        {
            store.RunUntilQuiet();
            for (int round = 0; round < 16; round++)
            {
                machines.ForEach(m => Look(m, null));
                store.RunUntilQuiet();
                if (machines.All(m => BoardOf(m.Result.Board, m.Result.Final) == expected))
                    return;
            }
        }

        // ------------------------------------------------------------------ the board of the files

        internal static Dictionary<int, Standing> StandingsOf(RacePlayerBuilder player)
        {
            var standings = new Dictionary<int, Standing>();
            foreach (KeyValuePair<string, byte[]> file in player.Files().Where(f => f.Key.StartsWith("standings/", StringComparison.Ordinal)))
            {
                Assert.True(StandingCodec.TryRead(file.Value, out Standing standing, out string reason), reason);
                standings[standing.Seq] = standing;
            }
            return standings;
        }

        private int LastBeforeEnd(Dictionary<int, Standing> standings)
        {
            return KeepRule.LastBeforeEnd(standings.Select(s => new KeyValuePair<int, DateTime>(s.Key, s.Value.ExportedRealTime)), race.Manifest.EndRealTime);
        }

        private List<RacePlayerRecord> RecordsOfTheFiles()
        {
            return race.Players.Select(player =>
            {
                Dictionary<int, Standing> standings = StandingsOf(player);
                Func<int, Standing> of = seq => standings.TryGetValue(seq, out Standing standing) ? standing : null;
                Standing newest = of(standings.Keys.Max());
                return new RacePlayerRecord
                {
                    PlayerId = player.Id, DisplayName = newest.Look.DisplayName, Look = newest.Look.Look, SiteSlot = newest.Look.SiteSlot,
                    Applied = newest, BeforeEnd = of(LastBeforeEnd(standings)), Kept = of,
                };
            }).OrderBy(p => p.PlayerId, StringComparer.Ordinal).ToList();
        }

        private RaceFinal FinalOfTheFiles()
        {
            return RaceFinals.Only(race.Manifest, RecordsOfTheFiles(), null, Evening.AddDays(2));
        }

        private static int MarksOf(RaceBoard board)
        {
            return board.Rows.Sum(r => r.Cells.Sum(c => c.Entries.Count(e => e.Marks != 0)));
        }

        /// <summary>
        /// All that a board says. Not whether this PC's game has the body, nor when a share got to this PC: the date
        /// counts all the same.
        /// </summary>
        internal static string BoardOf(RaceBoard board, RaceFinal final)
        {
            var text = new StringBuilder();
            Write(text, board, final != null);
            if (final != null)
            {
                text.Append("FINAL ").Append(final.Describe()).Append('\n');
                Write(text, final.Board, false);
            }
            return text.ToString();
        }

        private static void Write(StringBuilder text, RaceBoard board, bool isOver)
        {
            if (isOver)
                RaceFinal.NoteShares(board, null);
            for (int i = 0; i < board.Players.Count; i++)
            {
                RacePlayerRecord p = board.Players[i];
                text.AppendFormat(CultureInfo.InvariantCulture, "{0} {1} look={2} site={3} seq={4} before={5} points={6} held={7}\n", p.PlayerId, p.DisplayName, p.Look,
                    p.SiteSlot, p.Applied?.Seq, p.BeforeEnd?.Seq, board.Scores[i].ToDisplay(), board.HeldCounts[i]);
            }
            foreach (BoardRow row in board.Rows.Where(r => r.Cells.Any(c => c.Entries.Count > 0)))
            {
                text.AppendFormat(CultureInfo.InvariantCulture, "{0} holders={1} at={2:R} share={3}\n", row.LadderRow.Id, string.Join(",", row.Holders), row.HeldUT, row.Share.ToDisplay());
                for (int i = 0; i < row.Cells.Length; i++)
                {
                    foreach (BoardEntry e in row.Cells[i].Entries)
                        text.AppendFormat(CultureInfo.InvariantCulture, "  {0}: {1} {2:R} since={3} marks={4} {5} {6} {7}{8}\n", i, e.Reached.MilestoneId, e.Reached.UT, e.Reached.Since,
                            e.Marks & ~(ClaimStatus.CannotWatchHere | ClaimStatus.ArrivedLate), e.Unproved, e.Tool?.MarkKind, e.SeenFirst?.Reached.Since, e == row.Cells[i].Counting ? " counts" : "");
                }
            }
        }

        private string Describe(int seed, RaceSimMachine m, string expected, string actual)
        {
            string[] should = expected.Split('\n'), does = actual.Split('\n');
            int at = Enumerable.Range(0, Math.Max(should.Length, does.Length)).First(i => i >= should.Length || i >= does.Length || should[i] != does[i]);
            return string.Join("\n", should.Except(does).Select(l => "< " + l).Concat(does.Except(should).Select(l => "> " + l))) + "\n" + string.Format(CultureInfo.InvariantCulture, "race {0}, the PC of {1}, line {2}:\n  the files give: {3}\n  it has:         {4}\nwhat happened:\n  {5}", seed, m.Name,
                at, at < should.Length ? should[at] : "nothing", at < does.Length ? does[at] : "nothing", string.Join("\n  ", trace.Skip(trace.Count - 60)));
        }
    }
}
