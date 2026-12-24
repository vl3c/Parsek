using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Seats, sites, looks and names (multiplayer R1-09, design 7.3 and 7.4). Every case is asked in
    /// every order the records can arrive in: all PCs must agree.
    /// </summary>
    public class RaceSlotsTests
    {
        private static readonly DateTime Start = new DateTime(2026, 12, 22, 18, 0, 0, DateTimeKind.Utc);

        private static PlayerManifest P(char id, int slot, int look, int minute, string name = null, bool shared = false,
            bool flown = false)
        {
            return new PlayerManifest(InMemoryRaceFolder.PlayerId(id), name ?? "Player " + id, look, slot,
                Start.AddMinutes(minute), hasShared: shared || flown, hasFlown: flown);
        }

        private static string Ids(IEnumerable<PlayerManifest> players)
        {
            return new string(players.Select(p => p.PlayerId[2]).ToArray());
        }

        private static IEnumerable<PlayerManifest[]> Orders(PlayerManifest[] players)
        {
            if (players.Length < 2)
                return new[] { players };
            return players.SelectMany((p, i) => Orders(players.Where((_, k) => k != i).ToArray())
                .Select(rest => new[] { p }.Concat(rest).ToArray()));
        }

        private static RaceClash Clash(PlayerManifest[] players, char id, bool launched = false)
        {
            RaceClash first = null;
            foreach (PlayerManifest[] order in Orders(players))
            {
                RaceClash c = RaceSlots.ResolveClashes(order, InMemoryRaceFolder.PlayerId(id), launched);
                Assert.NotNull(c);
                if (first == null)
                    first = c;
                Assert.Equal(first.SameSiteAs, c.SameSiteAs);
                Assert.Equal(first.LaterAtSite, c.LaterAtSite);
                Assert.Equal(first.MoveToSlot, c.MoveToSlot);
                Assert.Equal(first.Look, c.Look);
                Assert.Equal(first.LookChanged, c.LookChanged);
            }
            return first;
        }

        [Fact]
        public void FourJoinsInOrder_GetSites0123_AndLooks0123()
        {
            var players = new List<PlayerManifest>();
            for (int i = 0; i < 4; i++)
            {
                // The first site is the creator's, whether or not his record is there yet.
                Assert.Equal(Math.Max(i, 1), RaceSlots.FirstFreeSlot(players));
                Assert.Equal(i, RaceSlots.FirstFreeLook(players));
                Assert.Equal(Enumerable.Range(i, 4 - i), RaceSlots.FreeLooks(players));
                players.Add(P((char)('a' + i), i, i, i));
            }
            Assert.Equal(-1, RaceSlots.FirstFreeSlot(players));
            Assert.Equal(-1, RaceSlots.FirstFreeLook(players));
            Assert.Empty(RaceSlots.FreeLooks(players));
        }

        [Fact]
        public void ASiteTakenOutOfOrder_LeavesTheLowerOneFirst()
        {
            var players = new List<PlayerManifest> { P('a', 0, 0, 0), P('b', 2, 1, 1) };
            Assert.Equal(1, RaceSlots.FirstFreeSlot(players));
            players.Add(P('c', 1, 2, 2));
            Assert.Equal(3, RaceSlots.FirstFreeSlot(players));
        }

        [Fact]
        public void Order_IsByJoinTime_ThenById()
        {
            PlayerManifest[] players = { P('a', 0, 0, 5), P('b', 1, 1, 1), P('c', 2, 2, 1), P('d', 3, 3, 0) };
            foreach (PlayerManifest[] order in Orders(players))
                Assert.Equal("dbca", Ids(RaceSlots.OrderPlayers(order)));
        }

        [Fact]
        public void FiveFolders_TheLatestIsIgnored()
        {
            PlayerManifest[] players =
            {
                P('a', 0, 0, 0), P('b', 1, 1, 1), P('c', 2, 2, 2), P('d', 3, 3, 3), P('e', 3, 3, 3),
            };
            foreach (PlayerManifest[] order in Orders(players))
            {
                List<PlayerManifest> ignored;
                Assert.Equal("abcd", Ids(RaceSlots.RacePlayers(order, out ignored)));
                Assert.Equal("e", Ids(ignored));
            }
            List<PlayerManifest> none;
            Assert.Empty(RaceSlots.RacePlayers(new PlayerManifest[0], out none));
            Assert.Empty(none);
        }

        // A record that comes late with an early join time (a slow clock, a stalled sync) is the one left out.
        [Fact]
        public void FiveFolders_WhoeverHasSharedKeepsTheSeat()
        {
            PlayerManifest[] players =
            {
                P('a', 0, 0, 1, shared: true), P('b', 1, 1, 2, shared: true), P('c', 2, 2, 3),
                P('d', 3, 3, 4, shared: true), P('e', 3, 3, 0),
            };
            foreach (PlayerManifest[] order in Orders(players))
            {
                List<PlayerManifest> ignored;
                Assert.Equal("eabd", Ids(RaceSlots.RacePlayers(order, out ignored)));
                Assert.Equal("c", Ids(ignored));
            }
            players[2] = P('c', 2, 2, 3, shared: true);
            foreach (PlayerManifest[] order in Orders(players))
            {
                List<PlayerManifest> ignored;
                Assert.Equal("abcd", Ids(RaceSlots.RacePlayers(order, out ignored)));
                Assert.Equal("e", Ids(ignored));
            }
        }

        // The creator's PC clock runs an hour fast and he has shared nothing; everybody else has.
        [Fact]
        public void TheCreator_IsAlwaysSeated_WhateverHisClockSays()
        {
            PlayerManifest[] players =
            {
                P('a', 0, 0, 60), P('b', 1, 1, 1, shared: true), P('c', 2, 2, 2, shared: true),
                P('d', 3, 3, 3, shared: true), P('e', 3, 3, 4, shared: true),
            };
            foreach (PlayerManifest[] order in Orders(players))
            {
                List<PlayerManifest> ignored;
                Assert.Equal("bcda", Ids(RaceSlots.RacePlayers(order, out ignored)));
                Assert.Equal("e", Ids(ignored));
            }
        }

        // The others are the same with and without his record, so its arrival takes nobody's seat.
        [Fact]
        public void ACreatorNotThereYet_HasHisSeatKept()
        {
            PlayerManifest[] players = { P('b', 1, 1, 1), P('c', 2, 2, 2), P('d', 3, 3, 3), P('e', 3, 3, 4) };
            foreach (PlayerManifest[] order in Orders(players))
            {
                List<PlayerManifest> ignored;
                Assert.Equal("bcd", Ids(RaceSlots.RacePlayers(order, out ignored)));
                Assert.Equal("e", Ids(ignored));
            }
        }

        // Five records of one join time, the creator's id the last, and every way they can have shared.
        [Fact]
        public void EqualClocks_AndEveryArrivalOrder_GiveTheSameSeats()
        {
            for (int code = 0; code < 32; code++)
            {
                PlayerManifest[] players = "abcde".Select((id, i) =>
                    P(id, id == 'e' ? 0 : Math.Min(i + 1, 3), i % 4, 0, shared: ((code >> i) & 1) != 0)).ToArray();
                string left = Ids(players.Where(p => p.SiteSlot != 0).OrderBy(p => p.HasShared ? 0 : 1).Skip(3));
                foreach (PlayerManifest[] order in Orders(players))
                {
                    List<PlayerManifest> ignored, seats = RaceSlots.RacePlayers(order, out ignored);
                    Assert.Equal("abcde".Replace(left, ""), Ids(seats));
                    Assert.Equal(left, Ids(ignored));
                }
            }
        }

        [Fact]
        public void TwoOnOneSite_TheLaterOneMoves_UntilHeHasLaunched()
        {
            PlayerManifest[] players = { P('a', 0, 0, 0), P('b', 1, 1, 1), P('c', 1, 2, 1), P('d', 2, 3, 2) };
            // Site 2 is d's own choice, so c gets 3 although d joined later.
            Assert.Equal(3, Clash(players, 'c').MoveToSlot);
            foreach (char other in "abd")
                Assert.Equal(-1, Clash(players, other).MoveToSlot);

            // Launched and not shared yet: only his own PC knows, and only his own move ends.
            Assert.Equal(-1, Clash(players, 'c', launched: true).MoveToSlot);
            Assert.True(Clash(players, 'c', launched: true).LaterAtSite);
            foreach (char other in "abd")
                Assert.Equal(-1, Clash(players, other).MoveToSlot);

            // He shares his first standing right after joining, before he can know of the other: it holds no site.
            players[2] = P('c', 1, 2, 1, shared: true);
            Assert.Equal(3, Clash(players, 'c').MoveToSlot);

            players[2] = P('c', 1, 2, 1, flown: true);
            Assert.Equal(-1, Clash(players, 'c').MoveToSlot);
            Assert.True(Clash(players, 'c').LaterAtSite);
            // Nor does the earlier one, who has not launched.
            Assert.Equal(-1, Clash(players, 'b').MoveToSlot);
            Assert.Equal(InMemoryRaceFolder.PlayerId('c'), Clash(players, 'b').SameSiteAs);
        }

        [Fact]
        public void ThreeOnOneSite_EndOnThreeSites_AndNobodyGetsTheCreators()
        {
            PlayerManifest[] players = { P('a', 1, 0, 0), P('b', 1, 1, 0), P('c', 1, 2, 0) };
            Assert.Equal(-1, Clash(players, 'a').MoveToSlot);
            Assert.Equal(2, Clash(players, 'b').MoveToSlot);
            Assert.Equal(3, Clash(players, 'c').MoveToSlot);
        }

        // Every way four players can have chosen, each having flown or not: all PCs settle on
        // the same sites, nobody who flew moves, and no mover lands on another player's site.
        [Fact]
        public void EveryChoiceOfSites_Settles()
        {
            for (int code = 0; code < 4 * 4 * 4 * 16; code++)
            {
                PlayerManifest[] players = Enumerable.Range(0, 4).Select(i => P((char)('a' + i),
                    i == 0 ? 0 : (code >> (2 * i - 2)) & 3, i, 0, flown: ((code >> (6 + i)) & 1) != 0)).ToArray();
                List<PlayerManifest> settled = RaceSlots.Settle(players.Reverse());
                Assert.Equal(settled.Select(p => p.SiteSlot), RaceSlots.Settle(players).Select(p => p.SiteSlot));
                for (int i = 0; i < 4; i++)
                {
                    int now = settled[i].SiteSlot;
                    Assert.True(now == players[i].SiteSlot
                        || (!players[i].HasFlown && now != 0 && settled.Count(p => p.SiteSlot == now) == 1), code.ToString());
                    if (!players[i].HasFlown)
                        Assert.DoesNotContain(settled.Take(i), p => p.SiteSlot == now);
                }
            }
        }

        // Two created a race in one synced folder at the same moment; this race.cfg is the one that stayed.
        [Fact]
        public void ACreatorWhoseRaceLost_TakesNoSeatInTheOneThatStayed()
        {
            const string lost = "race_ffffffffffffffffffffffffffffffff";
            InMemoryRaceFolder shared = new InMemoryRaceFolder()
                .WithPlayer(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId('a'), "Ana", 0, 0, "2026-12-22T18:00:00Z", lost))
                .WithPlayer(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId('b'), "Ana", 0, 0, "2026-12-22T18:00:01Z", InMemoryRaceFolder.RaceId))
                .WithPlayer(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId('c'), "Cleo", 1, 1, "2026-12-22T18:05:00Z"));
            RacePlayerFolders folders = RacePlayerFolders.Read(shared, InMemoryRaceFolder.RaceId);
            Assert.Equal(new[] { InMemoryRaceFolder.PlayerId('a') }, folders.OtherRace);
            Assert.Empty(folders.Refused);
            List<PlayerManifest> ignored, seats = RaceSlots.RacePlayers(folders.Players, out ignored);
            Assert.Equal("bc", Ids(seats));
            Assert.Empty(ignored);
            Assert.Equal(2, RaceSlots.FirstFreeSlot(seats));
            RaceClash own = RaceSlots.ResolveClashes(seats, InMemoryRaceFolder.PlayerId('b'), false);
            Assert.Null(own.SameSiteAs);
            Assert.False(own.LookChanged);
            Assert.Null(RaceSlots.WhoHasName(seats, "Ana", InMemoryRaceFolder.PlayerId('b')));
            // Seen from the race that lost, the same records the other way round.
            Assert.Equal("ac", Ids(RaceSlots.OrderPlayers(RacePlayerFolders.Read(shared, lost).Players)));
        }

        [Fact]
        public void TwoOnOneSite_AreReportedToBoth_AndTheLaterOneIsNamed()
        {
            PlayerManifest[] players = { P('a', 1, 0, 0), P('b', 1, 1, 0), P('c', 2, 2, 1) };
            RaceClash a = Clash(players, 'a'), b = Clash(players, 'b'), c = Clash(players, 'c');
            Assert.Equal(InMemoryRaceFolder.PlayerId('b'), a.SameSiteAs);
            Assert.False(a.LaterAtSite);
            Assert.Equal(InMemoryRaceFolder.PlayerId('a'), b.SameSiteAs);
            Assert.True(b.LaterAtSite);
            Assert.Null(c.SameSiteAs);
            Assert.False(c.LaterAtSite);
            Assert.False(a.LookChanged || b.LookChanged || c.LookChanged);
        }

        // The second of two on one site has flown there before the first launched: it is still the later one's part to
        // move, so nobody does, and both know of the other.
        [Fact]
        public void TheEarlierOne_DoesNotMoveForALaterOneWhoHasFlown()
        {
            PlayerManifest[] players = { P('a', 0, 0, 0), P('b', 1, 1, 0), P('c', 1, 2, 0, flown: true) };
            foreach (char id in "bc")
            {
                Assert.Equal(-1, Clash(players, id).MoveToSlot);
                Assert.NotNull(Clash(players, id).SameSiteAs);
            }
            // A third one on the site goes round both.
            players = players.Concat(new[] { P('d', 1, 3, 0) }).ToArray();
            Assert.Equal(2, Clash(players, 'd').MoveToSlot);
        }

        [Fact]
        public void ASiteFromANewerStanding_IsTheOneInTheRecordTheCallerPasses()
        {
            PlayerManifest joinRecord = P('b', 1, 1, 1);
            var now = new PlayerManifest(joinRecord.PlayerId, joinRecord.DisplayName, joinRecord.Look, 3,
                joinRecord.JoinedRealTime);
            Assert.NotNull(Clash(new[] { P('a', 1, 0, 0), joinRecord }, 'a').SameSiteAs);
            Assert.Null(Clash(new[] { P('a', 1, 0, 0), now }, 'a').SameSiteAs);
        }

        [Fact]
        public void TwoOnOneLook_TheLaterOneGetsTheFirstFreeOne()
        {
            PlayerManifest[] players = { P('a', 0, 0, 0), P('b', 1, 0, 1), P('c', 2, 1, 2) };
            Assert.Equal(0, Clash(players, 'a').Look);
            Assert.False(Clash(players, 'a').LookChanged);
            // Look 1 is c's own choice, so b gets 2 although c joined later.
            Assert.Equal(2, Clash(players, 'b').Look);
            Assert.True(Clash(players, 'b').LookChanged);
            Assert.Equal(1, Clash(players, 'c').Look);
            Assert.False(Clash(players, 'c').LookChanged);
        }

        [Fact]
        public void EveryChoiceOfLooks_EndsWithOneLookEach()
        {
            for (int code = 0; code < 256; code++)
            {
                PlayerManifest[] players = Enumerable.Range(0, 4)
                    .Select(i => P((char)('a' + i), i, (code >> (2 * i)) & 3, 0)).ToArray();
                int[] looks = players.Select(p => RaceSlots.ResolveClashes(players.Reverse(), p.PlayerId, false).Look).ToArray();
                Assert.Equal(4, looks.Distinct().Count());
                Assert.Equal(players[0].Look, looks[0]);
            }
        }

        [Fact]
        public void APlayerWithoutASeat_HasNoClash()
        {
            Assert.Null(RaceSlots.ResolveClashes(new[] { P('a', 0, 0, 0) }, InMemoryRaceFolder.PlayerId('e'), false));
        }

        /// <summary>
        /// Two players named before the limit was eight, alike in the first eight: nobody takes the name again,
        /// and the two keep their own seats and looks, because a player is his id.
        /// </summary>
        [Fact]
        public void TwoWithTheSameCutName_StayTwoPlayers()
        {
            var shared = new InMemoryRaceFolder()
                .WithPlayer(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId('a'), "Alexandra", 0, 0, "2026-12-22T18:00:00Z"))
                .WithPlayer(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId('b'), "Alexandru", 1, 1, "2026-12-22T18:05:00Z"));
            List<PlayerManifest> players = RacePlayerFolders.Read(shared, InMemoryRaceFolder.RaceId).Players, ignored;
            List<PlayerManifest> seats = RaceSlots.RacePlayers(players, out ignored);
            Assert.Equal(new[] { "Alexandr", "Alexandr" }, seats.Select(p => p.DisplayName));
            Assert.Equal(new[] { 0, 1 }, seats.Select(p => p.Look));
            Assert.Empty(ignored);
            Assert.NotNull(RaceSlots.WhoHasName(players, "Alexandr", null));
            Assert.Same(seats[1], RaceSlots.WhoHasName(seats, "Alexandr", seats[0].PlayerId));
            Assert.Empty(shared.Writes);
        }

        [Theory]
        [InlineData("Vera", true)]
        [InlineData("  vERA ", true)]
        [InlineData("<b>Vera", false)]
        [InlineData("<Vera>", true)]
        [InlineData("Ve\u200bra", true)]
        [InlineData("Ver", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Names(string wanted, bool taken)
        {
            RaceCodecCells.InGerman(() =>
            {
                var players = new List<PlayerManifest> { P('a', 0, 0, 0, "Vera"), P('b', 1, 1, 1, "Bob") };
                Assert.Equal(taken ? players[0] : null, RaceSlots.WhoHasName(players, wanted, InMemoryRaceFolder.PlayerId('b')));
                Assert.Null(RaceSlots.WhoHasName(players, wanted, InMemoryRaceFolder.PlayerId('a')));
            });
        }
    }
}
