using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Who may take which seat of a race, and what is made of it (multiplayer R1-11).</summary>
    public class RaceJoinPlanTests
    {
        internal const string CreatorId = InMemoryRaceFolder.LocalPlayerId;

        internal static RaceJoinRequest Request(string name = "Dan")
        {
            return new RaceJoinRequest { SharedFolderPath = " C:\\Sync\\Race ", DisplayName = name };
        }

        /// <summary>The race <see cref="RaceCreatePlanTests"/> makes, with one mod the joiner lacks; its creator has site 0 and look 2.</summary>
        internal static InMemoryRaceFolder Shared(bool noRetakes = false, bool creator = true,
            Action<RaceCreateRequest> change = null)
        {
            RaceCreateRequest request = RaceCreatePlanTests.Request();
            request.NoRetakes = noRetakes;
            change?.Invoke(request);
            RaceInstall install = RaceCreatePlanTests.Install();
            ConfigNode mod = install.ModList.AddNode("MOD");
            mod.AddValue("id", "Mech");
            mod.AddValue("version", "2.0");
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(request, install, out plan, out reason), reason);
            var shared = new InMemoryRaceFolder().With("race.cfg", System.Text.Encoding.UTF8.GetString(plan.RaceFile));
            return creator ? shared.WithPlayer(Player(CreatorId, "Vera", 2, 0, 0)) : shared;
        }

        private static ConfigNode Player(string id, string name, int look, int slot, int minute)
        {
            return InMemoryRaceFolder.PlayerCfg(id, name, look, slot, "2026-12-22T18:" + (31 + minute) + ":00Z");
        }

        internal static ConfigNode Player(char id, string name, int look, int slot, int minute = 1)
        {
            return Player(InMemoryRaceFolder.PlayerId(id), name, look, slot, minute);
        }

        /// <summary>The game as one made before every part counted (2026-12-30), with these sets ticked.</summary>
        internal static InMemoryRaceFolder WithPartSets(InMemoryRaceFolder shared, params string[] sets)
        {
            string text = System.Text.Encoding.UTF8.GetString(shared.Files["race.cfg"]);
            const string now = "SET = all-parts";
            Assert.Contains(now, text);
            shared.Files["race.cfg"] = System.Text.Encoding.UTF8.GetBytes(text.Replace(now, string.Join("\r\n", sets.Select(s => "SET = " + s))));
            return shared;
        }

        /// <summary>The joiner's PC: no Making History, no Mech, another Parsek, and Kopernicus.</summary>
        internal static RaceInstall Install()
        {
            RaceInstall install = RaceCreatePlanTests.Install();
            install.UtcNow = RaceCreatePlanTests.Now.AddHours(1);
            install.PartSets = new[] { "restock-plus" };
            install.ModList = new ConfigNode("MOD_LIST");
            foreach (string mod in new[] { "Parsek 1.0.4.0", "Kopernicus 1.12" })
            {
                ConfigNode node = install.ModList.AddNode("MOD");
                node.AddValue("id", mod.Split(' ')[0]);
                node.AddValue("version", mod.Split(' ')[1]);
            }
            return install;
        }

        private static string Try(RaceJoinRequest request, InMemoryRaceFolder shared, out RaceJoinPlan plan,
            Action<RaceInstall> change = null, Func<string, bool> taken = null)
        {
            plan = null;
            RaceInstall install = Install();
            change?.Invoke(install);
            RaceJoinView view;
            string reason;
            bool ok = RaceJoinView.TryRead(shared, out view, out reason)
                && RaceJoinPlan.TryBuild(request, view, install, taken ?? (name => false), out plan, out reason);
            Assert.Equal(ok, reason == null);
            Assert.Equal(ok, plan != null);
            Assert.Empty(shared.Writes);
            if (!ok)
                Assert.Contains(reason.Split(' ')[0], RaceSetupReasons.All);
            return reason;
        }

        internal static RaceJoinPlan Plan(RaceJoinRequest request, InMemoryRaceFolder shared)
        {
            RaceJoinPlan plan;
            Assert.Null(Try(request, shared, out plan));
            return plan;
        }

        private static string Refused(RaceJoinRequest request, InMemoryRaceFolder shared, Action<RaceInstall> change = null)
        {
            RaceJoinPlan plan;
            return Try(request, shared, out plan, change);
        }

        // Two created a race in one synced folder at the same moment, and this is the race that stayed.
        [Fact]
        public void TheCreatorOfARaceThatLost_HasNoPartInThisOne()
        {
            string lostId = InMemoryRaceFolder.PlayerId('a');
            ConfigNode lost = InMemoryRaceFolder.PlayerCfg(lostId, "Dan", 0, 1, "2026-12-22T18:30:00Z", InMemoryRaceFolder.RaceId);
            InMemoryRaceFolder shared = Shared().WithPlayer(lost);
            // He joins the race that stayed under the name he has in the lost one.
            RaceJoinPlan plan = Plan(Request("Dan"), shared);
            Assert.Equal(1, plan.Link.SiteSlot);
            Assert.Equal(0, plan.Look);
            shared.Files[plan.SharedPlayerPath] = plan.PlayerFile;
            Assert.True(plan.HasSeat(shared));

            Assert.Equal("player-unknown", Refused(new RaceJoinRequest
            {
                SharedFolderPath = "C:\\Sync\\Race", StartOverPlayerId = lostId,
            }, shared));
            // Nor is he the creator somebody is still waiting for.
            lost.SetValue("siteSlot", "0");
            Assert.StartsWith("players-arriving", Refused(Request(), Shared(creator: false).WithPlayer(lost)));
        }

        [Fact]
        public void TheFirstJoiner()
        {
            InMemoryRaceFolder shared = Shared();
            RaceJoinPlan plan = Plan(Request(" Dan "), shared);
            PlayerManifest player;
            RaceLocal local;
            string reason;
            Assert.True(RaceManifestCodec.TryReadPlayer(RaceCreatePlanTests.Parse(plan.PlayerFile), out player, out reason), reason);
            Assert.True(RaceManifestCodec.TryReadLocal(RaceCreatePlanTests.Parse(plan.LocalFile), out local, out reason), reason);

            Assert.Equal(shared.Files["race.cfg"], plan.RaceFile);
            Assert.True(RaceIds.IsPlayerId(player.PlayerId));
            Assert.NotEqual(CreatorId, player.PlayerId);
            Assert.Equal("Dan", player.DisplayName);
            Assert.Equal(1, player.SiteSlot);
            Assert.Equal(0, player.Look);
            Assert.Equal(RaceCreatePlanTests.Now.AddHours(1), player.JoinedRealTime);
            Assert.Equal("C:\\Sync\\Race", local.SharedFolderPath);
            Assert.Equal("Dan", local.DisplayName);
            Assert.False(local.FirstImportDone.Value);

            RaceManifest race;
            Assert.True(RaceManifestCodec.TryReadRace(RaceCreatePlanTests.Parse(plan.RaceFile), out race, out reason), reason);
            Assert.Equal(race.RaceId, plan.Link.RaceId);
            Assert.Equal(race.RaceId, player.RaceId);
            Assert.Equal(player.PlayerId, plan.Link.PlayerId);
            Assert.Equal(1, plan.Link.SiteSlot);
            Assert.Equal(race.DifficultyDigest, plan.Link.DifficultyDigest);
            Assert.Equal("CAREER", plan.Link.GameMode);
            Assert.Equal("Mun or Bust - Dan", plan.SaveName);
            Assert.Equal(new[] { "players/" + player.PlayerId + "/player.cfg" }, plan.SharedFiles.Select(f => f.Key));
            Assert.False(plan.Late || plan.OnlyUntouchedFirsts || plan.StartsOver);
        }

        [Fact]
        public void DifferencesAreNamed_AndRefuseNothing()
        {
            RaceJoinPlan plan = Plan(Request(), Shared());
            Assert.Equal(new[] { "Mech" }, plan.Mods.Missing);
            Assert.Equal(new[] { "Kopernicus" }, plan.Mods.Extra);
            Assert.Equal(new[] { "Parsek 1.0.3.0 (here 1.0.4.0)" }, plan.Mods.Changed);
            Assert.Empty(plan.MissingPartSets);
            Assert.Equal(new[] { "all-parts" }, plan.Link.PartSets);
            plan = Plan(Request(), WithPartSets(Shared(), "restock-plus", "making-history"));
            Assert.Equal(new[] { "making-history" }, plan.MissingPartSets);
            Assert.Equal(new[] { "making-history", "restock-plus" }, plan.Link.PartSets);
            Assert.Equal("none", RaceJoinPlan.Names(new string[0]));
            string many = RaceJoinPlan.Names(Enumerable.Range(1, 25).Select(i => "m" + i).ToArray());
            Assert.EndsWith(",m20,+5", many);
        }

        [Fact]
        public void EveryoneInTurn_ThenTheRaceIsFull()
        {
            InMemoryRaceFolder shared = Shared().WithPlayer(Player('a', "Ana", 0, 1));
            RaceJoinPlan third = Plan(Request(), shared);
            Assert.Equal(2, third.Link.SiteSlot);
            Assert.Equal(1, third.Look);
            shared.WithPlayer(Player('b', "Bob", 1, 2));
            Assert.Equal(3, Plan(Request(), shared).Link.SiteSlot);
            shared.WithPlayer(Player('c', "Carol", 3, 3));
            Assert.Equal("race-full", Refused(Request(), shared));
        }

        [Fact]
        public void ALateJoiner_IsToldWhatIsLeftToWin()
        {
            string standing = "players/" + CreatorId + "/standings/00001.pstd";
            RaceJoinPlan plan = Plan(Request(), Shared().With(standing, "x"));
            Assert.True(plan.Late);
            Assert.False(plan.OnlyUntouchedFirsts);
            Assert.True(Plan(Request(), Shared(noRetakes: true).With(standing, "x")).OnlyUntouchedFirsts);
            Assert.False(Plan(Request(), Shared(noRetakes: true)).OnlyUntouchedFirsts);
        }

        [Fact]
        public void NamesAndLooks()
        {
            InMemoryRaceFolder shared = Shared();
            Assert.Equal("display-name-empty", Refused(Request(" "), shared));
            Assert.Equal("display-name-characters", Refused(Request("a{b"), shared));
            Assert.Equal("display-name-reserved", Refused(Request("ghost"), shared));
            Assert.Equal("kerbin-changed mod:KSCSwitcher", Refused(Request(), shared, i => i.KerbinDifference = "mod:KSCSwitcher"));
            // A name nobody has flown under yet is offered back; losing it costs nothing.
            Assert.Equal("display-name-taken " + CreatorId + " nothing-shared", Refused(Request(" vera"), shared));
            Assert.Equal("display-name-taken " + CreatorId + " nothing-shared", Refused(Request("<Vera>"), shared));
            shared.With("players/" + CreatorId + "/standings/00001.pstd", "x");
            Assert.Equal("display-name-taken " + CreatorId, Refused(Request("Vera"), shared));

            RaceJoinRequest request = Request();
            request.Look = 2;
            Assert.Equal("look-taken", Refused(request, shared));
            request.Look = 4;
            Assert.Equal("look-invalid", Refused(request, shared));
            request.Look = 3;
            Assert.Equal(3, Plan(request, shared).Look);
        }

        // Two who joined at the same moment and are both at site 1: the later one will move to 2.
        [Fact]
        public void ASiteSomebodyIsAboutToMoveTo_IsNotGivenAway()
        {
            InMemoryRaceFolder shared = Shared().WithPlayer(Player('a', "Ana", 0, 1)).WithPlayer(Player('b', "Bob", 0, 1));
            RaceJoinPlan plan = Plan(Request(), shared);
            Assert.Equal(3, plan.Link.SiteSlot);
            Assert.Equal(3, plan.Look);
        }

        [Theory]
        [InlineData("")]
        [InlineData("raceFormat = 1\r\n")]
        [InlineData(null)]
        public void AFolderThatDoesNotRead_KeepsItsSeat(string record)
        {
            string id = InMemoryRaceFolder.PlayerId('a');
            // null: the folder has come and its record has not.
            InMemoryRaceFolder shared = Shared().With("players/" + id + (record != null ? "/player.cfg" : "/other.txt"), record ?? "x");
            string refused = Refused(Request(), shared);
            Assert.StartsWith("players-arriving " + id + ":", refused);
            RaceJoinRequest anyway = Request();
            anyway.JoinAnyway = true;
            Assert.Equal(1, Plan(anyway, shared).Link.SiteSlot);

            shared.WithPlayer(Player('b', "Bob", 0, 1)).WithPlayer(Player('c', "Carol", 1, 2));
            Assert.Equal("race-full", Refused(anyway, shared));

            RaceJoinRequest startOver = Request(null);
            startOver.StartOverPlayerId = id;
            Assert.StartsWith("player-unreadable " + id + ":", Refused(startOver, shared));
        }

        /// <summary>His join record is written once. Where he plays now, and as whom, is in his newest standing.</summary>
        [Fact]
        public void WhoeverMoved_CountsWhereHeIsNow()
        {
            var race = new RaceFolderBuilder();
            race.Player("Ana").Share("2026-12-22T19:00:00Z");
            RacePlayerBuilder bo = race.Player("Bo", site: 3).Share("2026-12-22T19:00:00Z");
            bo.Look.SiteSlot = 1;
            bo.Look.DisplayName = "Bob";
            bo.Share("2026-12-22T19:10:00Z");
            var shared = new InMemoryRaceFolder();
            foreach (KeyValuePair<string, byte[]> file in race.Files())
                shared.Files[file.Key] = file.Value;
            Func<PlayerManifest> read = () => RacePlayerFolders.Read(shared, InMemoryRaceFolder.RaceId).Players.Single(p => p.PlayerId == bo.Id);
            Assert.Equal(1, read().SiteSlot);
            Assert.Equal("Bob", read().DisplayName);
            Assert.True(read().HasShared);
            Assert.False(read().HasFlown);
            Assert.Equal(2, RaceSlots.FirstFreeSlot(RacePlayerFolders.Read(shared, InMemoryRaceFolder.RaceId).Players));

            bo.Fly(RaceFolderBuilder.Flight("b1", 100, 150)).Share("2026-12-22T19:20:00Z");
            foreach (KeyValuePair<string, byte[]> file in race.Files())
                shared.Files[file.Key] = file.Value;
            Assert.True(read().HasFlown);
            // The newest has not arrived whole: the one before it.
            string newest = RacePaths.SharedStandings(bo.Id) + "/" + RaceFileNames.Standing(3);
            shared.Files[newest] = shared.Files[newest].Take(20).ToArray();
            Assert.Equal(1, read().SiteSlot);
            Assert.False(read().HasFlown);
            // None of them: he is where he joined, and may have flown there.
            foreach (string path in shared.Files.Keys.Where(k => k.StartsWith(RacePaths.SharedStandings(bo.Id))).ToArray())
                shared.Files[path] = new byte[] { 1 };
            Assert.Equal(3, read().SiteSlot);
            Assert.True(read().HasFlown);
        }

        [Fact]
        public void ACreatorWhoseRecordIsNotThereYet_KeepsTheFirstSite()
        {
            RaceJoinRequest anyway = Request();
            anyway.JoinAnyway = true;
            InMemoryRaceFolder shared = Shared(creator: false);
            Assert.Equal("players-arriving", Refused(Request(), shared));
            Assert.Equal(1, Plan(anyway, shared).Link.SiteSlot);
            shared.WithPlayer(Player('a', "Ana", 0, 1)).WithPlayer(Player('b', "Bob", 1, 2));
            Assert.Equal(3, Plan(anyway, shared).Link.SiteSlot);
            shared.WithPlayer(Player('c', "Carol", 3, 3));
            Assert.Equal("race-full", Refused(anyway, shared));
        }

        [Fact]
        public void TheRaceFile()
        {
            Assert.Equal("folder-no-race", Refused(Request(), new InMemoryRaceFolder()));
            Assert.Equal("folder-no-race", Refused(Request(), new InMemoryRaceFolder().WithPlayer(Player('a', "Ana", 0, 1))));
            Assert.Equal("race-unreadable io:IOException", Refused(Request(), new InMemoryRaceFolder { FailWith = "io:IOException" }));
            string whole = System.Text.Encoding.UTF8.GetString(Shared().Files["race.cfg"]);
            Assert.StartsWith("race-unreadable ", Refused(Request(), Shared().With("race.cfg", whole.Substring(0, whole.Length / 2))));
            Assert.Equal("race-format-newer",
                Refused(Request(), Shared().With("race.cfg", whole.Replace("raceFormat = 1", "raceFormat = 2"))));
            Assert.Equal("ladder-unknown",
                Refused(Request(), Shared().With("race.cfg", whole.Replace("standard-1", "standard-9"))));
            Assert.Equal("calendar-unknown",
                Refused(Request(), Shared().With("race.cfg", whole.Replace("calendar = KERBIN", "calendar = MARS"))));
            Assert.Equal("making-history-missing",
                Refused(Request(), Shared().With("race.cfg", whole.Replace("alternateSites = False", "alternateSites = True"))));
            Assert.Equal("save-path-too-long", Refused(Request(), Shared(), i => i.SavesRootLength = 120));
        }

        [Fact]
        public void ThePlanetPacksCalendarOfTheRace_IsTheSeatsToo()
        {
            string whole = System.Text.Encoding.UTF8.GetString(Shared().Files["race.cfg"]);
            InMemoryRaceFolder shared = Shared().With("race.cfg",
                whole.Replace("calendar = KERBIN", "calendar = 60 3600 36000 15768000"));
            Assert.Equal("60 3600 36000 15768000", Plan(Request(), shared).Link.Calendar);
        }

        [Fact]
        public void StartingOver_KeepsTheSeat()
        {
            InMemoryRaceFolder shared = Shared().WithPlayer(Player('a', "Ana", 0, 1)).WithPlayer(Player('b', "Bob", 1, 2))
                .WithPlayer(Player('c', "Carol", 3, 3));
            string id = InMemoryRaceFolder.PlayerId('b');
            var request = new RaceJoinRequest { SharedFolderPath = "C:\\Sync\\Race", StartOverPlayerId = id };
            RaceJoinPlan plan;
            Assert.Null(Try(request, shared, out plan, taken: name => name == "Mun or Bust - Bob" || name == "Mun or Bust - Bob 2"));
            Assert.True(plan.StartsOver);
            Assert.Equal(id, plan.Link.PlayerId);
            Assert.Equal(2, plan.Link.SiteSlot);
            Assert.Equal(1, plan.Look);
            Assert.Equal("Mun or Bust - Bob 3", plan.SaveName);
            Assert.Empty(plan.SharedFiles);
            Assert.Equal(shared.Files["players/" + id + "/player.cfg"], plan.PlayerFile);
            RaceLocal local;
            string reason;
            Assert.True(RaceManifestCodec.TryReadLocal(RaceCreatePlanTests.Parse(plan.LocalFile), out local, out reason), reason);
            Assert.Equal("Bob", local.DisplayName);
            Assert.False(local.FirstImportDone.Value);

            request.StartOverPlayerId = InMemoryRaceFolder.PlayerId('e');
            Assert.Equal("player-unknown", Refused(request, shared));
            // A fifth who never got a seat has none to start over in.
            shared.WithPlayer(Player('e', "Eve", 3, 3, 9));
            Assert.Equal("race-full", Refused(request, shared));
        }

        [Fact]
        public void AFreshSaveName_StaysWithinItsLength()
        {
            string name = RaceNames.BuildFreshSaveName(new string('r', 64), "Vera", 30, n => !n.EndsWith("7"));
            Assert.Equal(30, name.Length);
            Assert.EndsWith(" - Vera 7", name);
            Assert.EndsWith(" 99", RaceNames.BuildFreshSaveName("a", "b", 30, n => true));
        }
    }

    /// <summary>The order of a join's writes, and what happens when the seat goes to somebody else (<see cref="ParsekRaceSetup.Run"/>).</summary>
    [Collection("Sequential")]
    public class RaceJoinRunTests : IDisposable
    {
        private readonly List<string> log = new List<string>();

        public RaceJoinRunTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static string Run(RaceJoinPlan plan, RaceSetupRunTests.FakeSave save, InMemoryRaceFolder shared)
        {
            string reason;
            bool ok = ParsekRaceSetup.Run(plan, save, shared, out reason);
            Assert.Equal(ok, reason == null);
            return reason;
        }

        private static void Arrive(InMemoryRaceFolder shared, char id, int slot, string joined)
        {
            shared.WithPlayer(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId(id), "Player " + id, 3, slot, joined));
        }

        [Fact]
        public void TheSaveIsWholeBeforeTheSeatIsTaken()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared();
            byte[] race = shared.Files["race.cfg"];
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(), shared);
            var save = new RaceSetupRunTests.FakeSave();
            save.BeforeStart = () => Assert.Equal(new[] { plan.SharedPlayerPath }, shared.Writes);
            Assert.Null(Run(plan, save, shared));
            Assert.Equal(new[] { "create", "mark", "start" }, save.Steps);
            Assert.Equal(new[] { "local.cfg", "race.cfg", "own/player.cfg" }, save.Folder.Writes);
            Assert.Equal(race, save.Folder.Files["race.cfg"]);
            Assert.Contains(log, l => l.Contains("[Race]") && l.Contains("Join: raceId=race_") && l.Contains(" slot=1 look=0")
                && l.Contains(" late=false") && l.Contains(" modsMissing=Mech"));
            Assert.DoesNotContain(log, l => l.Contains("Sync"));
        }

        [Fact]
        public void AFailedJoin_LeavesNoSaveAndNoSeat()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared();
            string[] before = shared.Files.Keys.ToArray();
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(), shared);
            shared.FailWriteTo = plan.SharedPlayerPath;
            var save = new RaceSetupRunTests.FakeSave();
            Assert.Equal("folder-not-written io:IOException", Run(plan, save, shared));
            Assert.Equal("discard", save.Steps.Last());
            Assert.Equal(before, shared.Files.Keys);
            Assert.Contains(log, l => l.Contains("Join undone: reason=folder-not-written"));
        }

        [Fact]
        public void TheLaterOfTwoOnOneSite_IsUndone_AndTheEarlierStays()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared();
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(), shared);
            // Both were given site 1; this join is stamped 19:30:05.
            Arrive(shared, 'a', 1, "2026-12-22T19:30:04Z");
            var save = new RaceSetupRunTests.FakeSave();
            Assert.Equal("seat-taken", Run(plan, save, shared));
            Assert.Equal(new[] { "create", "mark", "discard" }, save.Steps);
            Assert.DoesNotContain(plan.SharedPlayerPath, shared.Files.Keys);
            Assert.Equal(2, RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(), Fresh(shared)).Link.SiteSlot);

            shared = RaceJoinPlanTests.Shared();
            Arrive(shared, 'a', 1, "2026-12-22T19:30:06Z");
            Assert.Null(Run(plan, new RaceSetupRunTests.FakeSave(), shared));
        }

        [Fact]
        public void TheFifth_IsUndone()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared();
            Arrive(shared, 'a', 1, "2026-12-22T18:40:00Z");
            Arrive(shared, 'b', 2, "2026-12-22T18:41:00Z");
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(), shared);
            Arrive(shared, 'c', 3, "2026-12-22T19:00:00Z");
            Assert.Equal("seat-taken", Run(plan, new RaceSetupRunTests.FakeSave(), shared));
            Assert.DoesNotContain(plan.SharedPlayerPath, shared.Files.Keys);
        }

        // The creator's clock runs hours fast and he has shared nothing, and somebody else takes the
        // last site at the same moment: five records, two of them at site 3.
        [Theory]
        [InlineData("2026-12-22T19:30:04Z", false, "seat-taken")]
        [InlineData("2026-12-22T19:30:06Z", false, null)]
        [InlineData("2026-12-22T19:30:06Z", true, "seat-taken")]
        public void TheLastSeatTakenTwice_GoesToOne(string joined, bool rivalShared, string expected)
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared(creator: false)
                .WithPlayer(InMemoryRaceFolder.PlayerCfg(RaceJoinPlanTests.CreatorId, "Vera", 2, 0, "2026-12-22T23:00:00Z"));
            Arrive(shared, 'a', 1, "2026-12-22T18:40:00Z");
            shared.WithPlayer(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId('b'), "Bob", 1, 2, "2026-12-22T18:41:00Z"));
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(), shared);
            Assert.Equal(3, plan.Link.SiteSlot);
            Arrive(shared, 'c', 3, joined);
            if (rivalShared)
                shared.With("players/" + InMemoryRaceFolder.PlayerId('c') + "/standings/00001.pstd", "x");
            Assert.Equal(expected, Run(plan, new RaceSetupRunTests.FakeSave(), shared));
            Assert.Equal(expected == null, shared.Files.ContainsKey(plan.SharedPlayerPath));
            if (expected == null)
                return;
            // The second try finds no seat and says that.
            RaceJoinView view;
            RaceJoinPlan again;
            string reason;
            Assert.True(RaceJoinView.TryRead(shared, out view, out reason), reason);
            Assert.False(RaceJoinPlan.TryBuild(RaceJoinPlanTests.Request(), view, RaceJoinPlanTests.Install(), n => false, out again, out reason));
            Assert.Equal("race-full", reason);
        }

        // The same with the creator's record not there: his seat is kept, so there is no free site either.
        [Fact]
        public void TheLastSeatTakenTwice_WhileTheCreatorIsStillArriving()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared(creator: false);
            Arrive(shared, 'a', 1, "2026-12-22T18:40:00Z");
            Arrive(shared, 'b', 2, "2026-12-22T18:41:00Z");
            RaceJoinRequest anyway = RaceJoinPlanTests.Request();
            anyway.JoinAnyway = true;
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(anyway, shared);
            Arrive(shared, 'c', 3, "2026-12-22T19:30:04Z");
            Assert.Equal("seat-taken", Run(plan, new RaceSetupRunTests.FakeSave(), shared));
            Assert.DoesNotContain(plan.SharedPlayerPath, shared.Files.Keys);
        }

        // An earlier join time does not help against somebody who is already flying from the site.
        [Fact]
        public void ASiteSomebodyFliesFrom_IsNotShared_EvenByAnEarlierJoin()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared();
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(), shared);
            Arrive(shared, 'a', 1, "2026-12-22T20:00:00Z");
            shared.With("players/" + InMemoryRaceFolder.PlayerId('a') + "/standings/00001.pstd", "x");
            Assert.Equal("seat-taken", Run(plan, new RaceSetupRunTests.FakeSave(), shared));
        }

        [Fact]
        public void StartingOver_WritesNothingToTheSharedFolder()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared();
            var request = new RaceJoinRequest { SharedFolderPath = "C:\\Sync\\Race", StartOverPlayerId = RaceJoinPlanTests.CreatorId };
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(request, shared);
            var save = new RaceSetupRunTests.FakeSave();
            Assert.Null(Run(plan, save, shared));
            Assert.Empty(shared.Writes);
            Assert.Equal(shared.Files[plan.SharedPlayerPath], save.Folder.Files["own/player.cfg"]);
            Assert.Contains(log, l => l.Contains("StartOver: raceId=") && l.Contains(" slot=0 look=2"));

            save = new RaceSetupRunTests.FakeSave { FailAt = "mark" };
            Assert.Equal("save-not-written why", Run(plan, save, shared));
            Assert.True(shared.Files.ContainsKey(plan.SharedPlayerPath));
        }

        [Fact]
        public void OnlyALostSeat_IsTriedAgain()
        {
            var answers = new Queue<string>(new[] { "seat-taken", null, "never" });
            Assert.Null(ParsekRaceSetup.TryForASeat(answers.Dequeue));
            Assert.Single(answers);
            answers = new Queue<string>(new[] { "seat-taken", "race-full", "never" });
            Assert.Equal("race-full", ParsekRaceSetup.TryForASeat(answers.Dequeue));
            answers = new Queue<string>(new[] { "seat-taken left-behind", "never" });
            Assert.Equal("seat-taken left-behind", ParsekRaceSetup.TryForASeat(answers.Dequeue));
            int asked = 0;
            Assert.Equal("seat-taken", ParsekRaceSetup.TryForASeat(() => { asked++; return "seat-taken"; }));
            Assert.Equal(ParsekRaceSetup.SeatAttempts, asked);
        }

        // The write log is per object, as the real folder's is per attempt.
        private static InMemoryRaceFolder Fresh(InMemoryRaceFolder shared)
        {
            var fresh = new InMemoryRaceFolder();
            foreach (KeyValuePair<string, byte[]> file in shared.Files)
                fresh.Files[file.Key] = file.Value;
            return fresh;
        }
    }

    /// <summary>What is left of a text another player wrote (<see cref="RaceText"/>).</summary>
    public class RaceTextTests
    {
        [Theory]
        [InlineData("<b><i>Ana", "biAna")]
        [InlineData("Anastasia", "Anastasi")]
        [InlineData("Ana Mar B", "Ana Mar")]
        [InlineData("Ana\\nBo", "AnanBo")] // KSP's screen messages make a line break of a typed \n
        [InlineData("Ana <<1>>", "Ana 1")]
        [InlineData(" Ana\tB ", "Ana B")]
        [InlineData("Ana\r\nBob", "Ana Bob")]
        [InlineData("A\u0007n\u202ea", "Ana")]
        [InlineData("<>", "no name")]
        [InlineData(null, "no name")]
        [InlineData(RaceText.NoPlayerName, "no name")]
        public void OneLine(string text, string expected)
        {
            Assert.Equal(expected, RaceText.CleanName(text));
        }

        [Theory]
        [InlineData("<b>Ana\\n", "<b>Ana\\n")]
        [InlineData("<b>Anastasia", "<b>Anast")]
        [InlineData(" A\u0007n\u202ea\r\n<1> ", "Ana <1>")]
        [InlineData("<>", "<>")]
        [InlineData("\u202e", "no name")]
        public void AsTyped(string text, string expected)
        {
            Assert.Equal(expected, RaceText.TypedName(text));
        }

        /// <summary>What <c>Localizer.Format</c> does to each text of KSP's dialogs does nothing to a typed one.</summary>
        [Theory]
        [InlineData("...\\Sync\\new\\team", "...\\\u200bSync\\\u200bnew\\\u200bteam")]
        [InlineData("#autoLOC_190662", "\u200b#autoLOC_190662")]
        [InlineData("Ana #1", "Ana #1")]
        [InlineData("two\nlines", "two\nlines")]
        [InlineData(null, "")]
        public void ForADialog(string text, string expected)
        {
            Assert.Equal(expected, RaceText.ForDialog(text));
            Assert.DoesNotContain("\\n", RaceText.ForDialog(text));
            Assert.DoesNotContain("\\t", RaceText.ForDialog(text));
        }

        [Fact]
        public void LengthAndLines()
        {
            // Half a character, which attribute data cannot carry.
            Assert.Equal("\ud83d\ude80 Ana", RaceText.CleanName("\ud83d\ude80 Ana \ud83d"));
            // The field counts a two-part character as two, and the cut never leaves half of one.
            Assert.Equal("Rakete\ud83d\ude80", RaceText.CleanName("Rakete\ud83d\ude80"));
            Assert.Equal("Raketen", RaceText.CleanName("Raketen\ud83d\ude80"));
            Assert.Equal("ab", RaceText.Clean("ab\ud83d\ude80", 3, 1));
            // An invisible character of two parts (a tag letter, U+E0041), with which a name looks like another player's.
            Assert.Equal("Ana", RaceText.CleanName("An\udb40\udc41a"));
            Assert.Equal("Ana", RaceText.TypedName("Ana\udb40\udc41"));
            Assert.Equal("a\nb c", RaceText.Clean("a\r\nb\nc", 400, 2));
        }
    }

    /// <summary>A player's name is cut to eight characters, the game's and a part's are not.</summary>
    public class RaceNameLengthTests
    {
        [Theory]
        [InlineData("Mun or <b>Bust</b>\\n", "Mun or bBust/bn", "Mun or <b>Bust</b>\\n")]
        [InlineData("<>", "(no name)", "<>")]
        [InlineData(null, "(no name)", "(no name)")]
        public void OtherNames(string text, string clean, string typed)
        {
            Assert.Equal(clean, RaceText.CleanGameName(text));
            Assert.Equal(clean, RaceText.CleanTitle(text));
            Assert.Equal(typed, RaceText.TypedGameName(text));
        }

        [Fact]
        public void TheLimits()
        {
            string longName = new string('a', 65);
            Assert.Equal(8, RaceText.CleanName(longName).Length);
            Assert.Equal(8, RaceText.TypedName(longName).Length);
            Assert.Equal(64, RaceText.CleanGameName(longName).Length);
            Assert.Equal(64, RaceText.TypedGameName(longName).Length);
            Assert.Equal(64, RaceText.CleanTitle(longName).Length);
            Assert.Equal("Your name is too long: 8 characters at most.", RaceSetupText.ForReason("display-name-too-long"));
            Assert.Equal("The name of the game is too long: 64 characters at most.", RaceSetupText.ForReason("race-name-too-long"));
        }

        /// <summary>A full text field takes the first half of a two-part character and not the second.</summary>
        [Theory]
        [InlineData("Raketen", "Raketen")]
        [InlineData("", "")]
        [InlineData(null, null)]
        public void AWholeText_StaysAsTyped(string typed, string stored)
        {
            Assert.Equal(stored, RaceNames.WithoutHalf(typed));
        }

        [Fact]
        public void HalfACharacterAtTheEnd_IsDropped()
        {
            Assert.Equal("Raketen", RaceNames.WithoutHalf("Raketen\ud83d"));
            Assert.Equal("Rakete\ud83d\ude80", RaceNames.WithoutHalf("Rakete\ud83d\ude80"));
        }
    }

    /// <summary>Which plugins differ, by name (<see cref="RaceModDiff"/>).</summary>
    public class RaceModDiffTests
    {
        [Fact]
        public void ARaceFileWithoutAList_AndAModWithoutAVersion()
        {
            var own = new ConfigNode("MOD_LIST");
            own.AddNode("MOD").AddValue("id", "b<i>");
            own.AddNode("MOD").AddValue("id", "a");
            Assert.Equal(new[] { "a", "bi" }, RaceModDiff.Compare(null, own).Extra);
            RaceModDiff same = RaceModDiff.Compare(own, own);
            Assert.Empty(same.Missing.Concat(same.Extra).Concat(same.Changed));
        }
    }
}
